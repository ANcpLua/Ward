using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ward.Rules;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Shared;

/// <summary>
///     Generates conditions from the fragment that WD8302 understands (docs/rules/WD8302.md),
///     places them on the way to a positional read or a division, and compares the rule's verdict with a
///     brute-force search for a bad state that the condition, read in three-valued logic, does not rule out.
///     The subjects are <c>int</c>, <c>long</c> and <c>decimal</c> values.
/// </summary>
[TestClass]
public sealed class PartialUseGuardsTests(TestContext testContext)
{
    private const int Seed = 20261130;
    private const int CasesPerKind = 200;

    // Literals and offsets lie in -LiteralLimit..LiteralLimit; decimal literals are multiples of a quarter.
    private const int LiteralLimit = 3;

    // The search covers -Box..Box for the index and the divisor, and 0..Box for the size.
    private const int Box = 150;

    // Decimal divisors are searched on multiples of an eighth, finer than every decimal literal.
    private const decimal DecimalStep = 0.125m;

    private const long Unsigned32 = 1L << 32;

    private enum Kind
    {
        IntIndex,
        LongIndex,
        IntDivisor,
        LongDivisor,
        DecimalDivisor
    }

    [TestMethod]
    public async Task GeneratedConditionsAgreeWithBruteForceSearch()
    {
        var random = new Random(Seed);
        var cases = Enum.GetValues<Kind>()
            .SelectMany(kind => Enumerable.Range(0, CasesPerKind).Select(index => Case.Create(random, kind, $"{kind}{index}")))
            .ToList();

        // The representative values of a case lie within -bound..bound; the box is at least ten times wider.
        foreach (var @case in cases)
            Assert.IsGreaterThanOrEqualTo(10 * @case.RepresentativeBound, Box, @case.Name);

        var compilation = TestCompilation.Create(Source(cases));
        var diagnostics = await compilation.WithAnalyzer(new WD8302PartialMemberAnalyzer())
            .GetAnalyzerDiagnosticsAsync(testContext.CancellationToken);
        var reported = diagnostics.Where(diagnostic => diagnostic.Id == "WD8302").Select(MethodName).ToHashSet();

        var mismatches = cases.AsParallel().Where(@case => @case.Expected() != reported.Contains(@case.Name))
            .OrderBy(@case => @case.Name, StringComparer.Ordinal)
            .Select(@case => $"{@case.Name}: expected {(@case.Expected() ? "a report" : "silence")}, "
                             + $"WD8302 {(reported.Contains(@case.Name) ? "reports" : "is silent")}: {@case.Code}")
            .ToList();
        Assert.IsEmpty(mismatches, string.Join(Environment.NewLine, mismatches.Take(20)));

        foreach (var kind in Enum.GetValues<Kind>())
        {
            var ofKind = cases.Where(@case => @case.Kind == kind).ToList();
            var guarded = ofKind.Count(@case => !reported.Contains(@case.Name));
            Assert.IsGreaterThanOrEqualTo(ofKind.Count / 5, guarded, $"too few generated {kind} guards hold");
            Assert.IsGreaterThanOrEqualTo(ofKind.Count / 5, ofKind.Count - guarded, $"too few generated {kind} guards fail");
        }
    }

    [TestMethod]
    public async Task GeneratedDecimalClampConditionsAgreeWithBruteForceSearch()
    {
        var random = new Random(Seed + 1);
        var cases = Enumerable.Range(0, 300)
            .Select(index => Case.CreateDecimalClamp(random, $"DecimalClamp{index}"))
            .ToList();

        foreach (var @case in cases)
            Assert.IsGreaterThanOrEqualTo(10 * @case.RepresentativeBound, Box, @case.Name);

        var compilation = TestCompilation.Create(Source(cases));
        var diagnostics = await compilation.WithAnalyzer(new WD8302PartialMemberAnalyzer())
            .GetAnalyzerDiagnosticsAsync(testContext.CancellationToken);
        var reported = diagnostics.Where(diagnostic => diagnostic.Id == "WD8302").Select(MethodName).ToHashSet();

        var mismatches = cases.AsParallel().Where(@case => @case.Expected() != reported.Contains(@case.Name))
            .OrderBy(@case => @case.Name, StringComparer.Ordinal)
            .Select(@case => $"{@case.Name}: expected {(@case.Expected() ? "a report" : "silence")}, "
                             + $"WD8302 {(reported.Contains(@case.Name) ? "reports" : "is silent")}: {@case.Code}")
            .ToList();
        Assert.IsEmpty(mismatches, string.Join(Environment.NewLine, mismatches.Take(20)));

        var guarded = cases.Count(@case => !reported.Contains(@case.Name));
        Assert.IsGreaterThanOrEqualTo(cases.Count / 5, guarded, "too few generated DecimalClamp guards hold");
        Assert.IsGreaterThanOrEqualTo(cases.Count / 5, cases.Count - guarded, "too few generated DecimalClamp guards fail");
    }

    /// <summary>
    ///     The reading of <c>(uint)a &lt; (uint)b</c> in docs/rules/WD8302.md agrees with the casts at the edges of the
    ///     <c>int</c> and <c>long</c> ranges: same sign and <c>a &lt; b</c>, or <c>a &gt;= 0 &gt; b</c>.
    /// </summary>
    [TestMethod]
    public void UnsignedReadingMatchesTheCastsAtTheRangeEdges()
    {
        int[] ints = [int.MinValue, int.MinValue + 1, -2, -1, 0, 1, 2, int.MaxValue - 1, int.MaxValue];
        foreach (var a in ints)
        foreach (var b in ints)
        {
            Assert.AreEqual((uint)a < (uint)b, Reading(a, b, false), $"{a} < {b}");
            Assert.AreEqual((uint)a <= (uint)b, Reading(a, b, true), $"{a} <= {b}");
            Assert.AreEqual((uint)a == (uint)b, a == b, $"{a} == {b}");
        }

        long[] longs = [long.MinValue, long.MinValue + 1, -2, -1, 0, 1, 2, long.MaxValue - 1, long.MaxValue];
        foreach (var a in longs)
        foreach (var b in longs)
        {
            Assert.AreEqual((ulong)a < (ulong)b, Reading(a, b, false), $"{a} < {b}");
            Assert.AreEqual((ulong)a <= (ulong)b, Reading(a, b, true), $"{a} <= {b}");
            Assert.AreEqual((ulong)a == (ulong)b, a == b, $"{a} == {b}");
        }

        static bool Reading(long a, long b, bool orEqual)
        {
            var ordered = orEqual ? a <= b : a < b;
            return (a >= 0 && b >= 0 || a < 0 && b < 0) && ordered || a >= 0 && b < 0;
        }
    }

    /// <summary>
    ///     A switch with 5000 labels: every division is decided on a thread with a small stack, so no part of the
    ///     guard analysis may recurse as deep as the switch is long. Up to 1024 atoms decide; beyond, the rule
    ///     gives up and reports.
    /// </summary>
    [TestMethod]
    public void LongSwitchIsDecidedWithLittleStackAndTime()
    {
        const int labels = 5000;
        var source = new StringBuilder();
        source.AppendLine("[Ward.FunctionalCore]");
        source.AppendLine("public static class Long");
        source.AppendLine("{");
        source.AppendLine("    public static int Many(int amount, int parts)");
        source.AppendLine("    {");
        source.AppendLine("        switch (parts)");
        source.AppendLine("        {");
        source.AppendLine("            case 0: return 0;");
        for (var label = 1; label < labels; label++)
            source.AppendLine(CultureInfo.InvariantCulture, $"            case {label}: return amount / parts + {label};");
        source.AppendLine("            default: return amount / parts;");
        source.AppendLine("        }");
        source.AppendLine("    }");
        source.AppendLine("}");

        var compilation = TestCompilation.Create(source.ToString());
        var method = compilation.GetMethodDeclaration("Many");
        var body = compilation.GetSemanticModel(method.SyntaxTree).GetOperation(method, testContext.CancellationToken);
        Assert.IsNotNull(body);
        var divisions = body.DescendantsAndSelf().OfType<IBinaryOperation>()
            .Where(static operation => operation.OperatorKind == BinaryOperatorKind.Divide).ToList();
        Assert.HasCount(labels, divisions);

        var verdicts = new bool[divisions.Count];
        Exception? failure = null;
        var watch = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            try
            {
                for (var index = 0; index < divisions.Count; index++)
                    verdicts[index] = PartialUseGuards.GuardsDivisor(divisions[index], divisions[index].RightOperand);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, 384 * 1024);
        thread.Start();
        thread.Join();
        watch.Stop();

        Assert.IsNull(failure, failure?.ToString());
        // 7 s alone on a MacBook Air, 39 s beside other builds at a load near 60 (both 2026-12-15). An analysis whose
        // cost per label grew with the switch once more would need hours, so two minutes still tell the two apart.
        Assert.IsLessThan(TimeSpan.FromMinutes(2), watch.Elapsed, "the guard analysis took too long");

        // Section k reads its own label and the k labels before it: k + 1 atoms.
        for (var index = 0; index < labels - 1; index++)
            Assert.AreEqual(index + 2 <= 1024, verdicts[index], $"case {index + 1}");

        Assert.IsFalse(verdicts[^1], "default");
    }

    /// <summary>
    ///     Measures the sequence-search upper bound on real string and span calls over generated text and non-empty
    ///     needles (both cases, characters with special case mapping, surrogates, soft hyphen): every ordinal match
    ///     lies at or below <c>n - L</c>, while culture searches match above <c>n - L</c> for a soft hyphen.
    /// </summary>
    [TestMethod]
    public void OrdinalSequenceSearchBoundHoldsOverGeneratedTextAndNeedles()
    {
        string[] pieces =
        [
            "a", "A", "b", "B", "k", "K", "s", "S",
            "i", "I", "\u0130", "\u0131",
            "\u00DF", "\u1E9E",
            "\u212A",
            "\u03C3", "\u03C2", "\u03A3",
            "\u01C4", "\u01C5", "\u01C6",
            "\uFB00",
            "e", "\u0301", "\u00E9",
            "\U00010400", "\U00010428",
            "\uD801", "\uDC00",
            "\u00AD"
        ];

        var random = new Random(20261203);
        var texts = new HashSet<string>(
        [
            "", "ab", "a\u00ADb", "ss", "SS", "\u00DF", "\u00DF\u00DF", "ff", "\uFB00",
            "\U00010400\U00010428", "\uD801\uDC00", "iI\u0130\u0131", "k\u212A",
            "\u03C3\u03C2\u03A3", "e\u0301\u00E9", "://", "a://b"
        ], StringComparer.Ordinal);
        foreach (var piece in pieces)
            texts.Add(piece);

        var textBuilder = new StringBuilder();
        while (texts.Count < 2000)
        {
            textBuilder.Clear();
            var count = random.Next(1, 8);
            for (var index = 0; index < count; index++)
                textBuilder.Append(pieces[random.Next(pieces.Length)]);

            texts.Add(textBuilder.ToString());
        }

        var needles = new HashSet<string>(
        [
            "ab", "aB", "a\u00ADb", "ss", "SS", "\u00DFs", "\u00DF\u00DF", "ff", "\uFB00a",
            "i\u0130", "I\u0131", "k\u212A", "\u03C3\u03C2", "\u03A3\u03C2", "e\u0301",
            "\U00010400a", "\U00010428A", "\uD801\uDC00", "\u00AD\u00AD", "://"
        ], StringComparer.Ordinal);
        foreach (var piece in pieces)
            needles.Add(piece);

        while (needles.Count < 120)
        {
            textBuilder.Clear();
            var count = random.Next(2, 5);
            for (var index = 0; index < count; index++)
                textBuilder.Append(pieces[random.Next(pieces.Length)]);

            needles.Add(textBuilder.ToString());
        }

        var needleList = needles.ToList();
        var calls = 0;
        var matches = 0;

        foreach (var text in texts)
        {
            var textSpan = text.AsSpan();
            var buffer = text.ToCharArray();
            foreach (var needle in needleList)
            {
                var needleSpan = needle.AsSpan();
                var max = text.Length - needle.Length;

                Check(text.IndexOf(needle, StringComparison.Ordinal), max, "string.IndexOf(Ordinal)", text, needle);
                Check(text.IndexOf(needle, StringComparison.OrdinalIgnoreCase), max, "string.IndexOf(OrdinalIgnoreCase)", text, needle);
                Check(text.LastIndexOf(needle, StringComparison.Ordinal), max, "string.LastIndexOf(Ordinal)", text, needle);
                Check(text.LastIndexOf(needle, StringComparison.OrdinalIgnoreCase), max, "string.LastIndexOf(OrdinalIgnoreCase)", text, needle);
                Check(textSpan.IndexOf(needleSpan), max, "ReadOnlySpan.IndexOf", text, needle);
                Check(textSpan.LastIndexOf(needleSpan), max, "ReadOnlySpan.LastIndexOf", text, needle);
                Check(textSpan.IndexOf(needleSpan, StringComparison.Ordinal), max, "ReadOnlySpan.IndexOf(Ordinal)", text, needle);
                Check(textSpan.IndexOf(needleSpan, StringComparison.OrdinalIgnoreCase), max, "ReadOnlySpan.IndexOf(OrdinalIgnoreCase)", text, needle);
                Check(buffer.AsSpan().IndexOf(needleSpan), max, "Span.IndexOf", text, needle);
                Check(buffer.AsSpan().LastIndexOf(needleSpan), max, "Span.LastIndexOf", text, needle);
            }
        }

        Assert.AreEqual(2_400_000, calls);
        Assert.IsGreaterThan(50_000, matches);
        testContext.WriteLine($"OrdinalSequenceSearchBound: calls={calls}, matches={matches}");

        // Counterexamples: culture searches ignore the soft hyphen and match above n - L (-1 for "ab" and "a\u00ADb").
        const string haystack = "ab";
        const string softHyphenNeedle = "a\u00ADb";
        var softHyphenBound = haystack.Length - softHyphenNeedle.Length;
        Assert.AreEqual(-1, softHyphenBound);

        // RS0030 bans StringComparison.InvariantCulture(IgnoreCase) as an Ordinal written by mistake (ANcpLua.NET.Sdk
        // 6.2). CompareInfo.IndexOf names no banned member, but SearchOf does not model it, so it would not test the same.
#pragma warning disable RS0030 // the culture comparison is the subject: these string and span searches break n - L
        Assert.IsGreaterThan(softHyphenBound, haystack.IndexOf(softHyphenNeedle, StringComparison.InvariantCulture));
        Assert.IsGreaterThan(softHyphenBound, haystack.IndexOf(softHyphenNeedle, StringComparison.InvariantCultureIgnoreCase));
        Assert.IsGreaterThan(softHyphenBound, haystack.LastIndexOf(softHyphenNeedle, StringComparison.InvariantCulture));
        Assert.IsGreaterThan(softHyphenBound, haystack.AsSpan().IndexOf(softHyphenNeedle.AsSpan(), StringComparison.InvariantCulture));
#pragma warning restore RS0030

        var savedCulture = CultureInfo.CurrentCulture;
        try
        {
            string[] cultures = ["de-DE", "en-US", "tr-TR"];
            foreach (var name in cultures)
            {
                var culture = CultureInfo.GetCultureInfo(name);
                CultureInfo.CurrentCulture = culture;
                Assert.IsGreaterThan(softHyphenBound, haystack.IndexOf(softHyphenNeedle, StringComparison.CurrentCulture), name);
                Assert.IsGreaterThan(softHyphenBound, haystack.IndexOf(softHyphenNeedle, StringComparison.CurrentCultureIgnoreCase), name);
                Assert.IsGreaterThan(softHyphenBound, haystack.LastIndexOf(softHyphenNeedle, StringComparison.CurrentCulture), name);
                Assert.IsGreaterThan(softHyphenBound, haystack.AsSpan().IndexOf(softHyphenNeedle.AsSpan(), StringComparison.CurrentCulture), name);
                Assert.IsGreaterThan(softHyphenBound, culture.CompareInfo.IndexOf(haystack, softHyphenNeedle, CompareOptions.None), name);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = savedCulture;
        }

        // An empty needle matches at n even under ordinal comparison.
        Assert.AreEqual(haystack.Length, haystack.LastIndexOf("", StringComparison.Ordinal));
        Assert.AreEqual(haystack.Length, haystack.AsSpan().LastIndexOf(ReadOnlySpan<char>.Empty));

        void Check(int position, int max, string form, string text, string needle)
        {
            calls++;
            Assert.IsGreaterThanOrEqualTo(-1, position, $"{form} below -1");
            if (position < 0)
                return;

            matches++;
            Assert.IsLessThanOrEqualTo(max, position,
                $"{form} matched at {position} > {max} (text len {text.Length}, needle len {needle.Length})");
        }
    }

    /// <summary>
    ///     Measures what docs/rules/WD8302.md states under "Positional writes": a write through an array, a span or
    ///     the positional setter of a System collection throws for an index out of range, the element as a
    ///     <c>ref</c> or <c>out</c> argument before the call runs, and leaves the size as it was in range. A list that
    ///     is read-only behind its static type throws in range as well (docs/BOUNDARIES.md).
    /// </summary>
    [TestMethod]
    public void PositionalWriteThrowsOutOfRangeAndKeepsTheSize()
    {
        var calls = 0;
        var array = new int[1];
        Positional<IndexOutOfRangeException>(index => array[index] = 1, () => array.Length);
        Positional<IndexOutOfRangeException>(index => array[index] += 1, () => array.Length);
        Positional<IndexOutOfRangeException>(index => array[index]++, () => array.Length);
        Positional<IndexOutOfRangeException>(index => array[index]--, () => array.Length);
        Positional<IndexOutOfRangeException>(index => array[^(index + 1)] = 1, () => array.Length);
        Positional<IndexOutOfRangeException>(index => (array[index], _) = (1, 2), () => array.Length);
        Positional<IndexOutOfRangeException>(index => Set(out array[index]), () => array.Length);
        Positional<IndexOutOfRangeException>(index => Bump(ref array[index]), () => array.Length);
        Assert.AreEqual(2, calls, "The called method runs for the element in range alone.");
        int[] none = [];
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => _ = int.TryParse("7", CultureInfo.InvariantCulture, out none[0]));

        var matrix = new int[1, 1];
        Positional<IndexOutOfRangeException>(index => matrix[index, 0] = 1, () => matrix.Length);
        Assert.AreEqual(1, matrix[0, 0]);
        Positional<IndexOutOfRangeException>(index =>
        {
            Span<int> span = [0];
            span[index] = 1;
        }, () => 1);

        var arrayBuilder = ImmutableArray.CreateBuilder<int>();
        arrayBuilder.Add(0);
        Positional<IndexOutOfRangeException>(index => arrayBuilder[index] = 1, () => arrayBuilder.Count);

        var list = new List<int> { 0 };
        Positional<ArgumentOutOfRangeException>(index => list[index] = 1, () => list.Count);
        IList<int> overList = new List<int> { 0 };
        Positional<ArgumentOutOfRangeException>(index => overList[index] = 1, () => overList.Count);
        IList<int> overArray = new int[1];
        Positional<ArgumentOutOfRangeException>(index => overArray[index] = 1, () => overArray.Count);
        IList untyped = new ArrayList { 0 };
        Positional<ArgumentOutOfRangeException>(index => untyped[index] = 1, () => untyped.Count);
        var arrayList = new ArrayList { 0 };
        Positional<ArgumentOutOfRangeException>(index => arrayList[index] = 1, () => arrayList.Count);
        var bits = new BitArray(1);
        Positional<ArgumentOutOfRangeException>(index => bits[index] = true, () => bits.Length);
        var listBuilder = ImmutableList.CreateBuilder<int>();
        listBuilder.Add(0);
        Positional<ArgumentOutOfRangeException>(index => listBuilder[index] = 1, () => listBuilder.Count);
        var collection = new Collection<int> { 0 };
        Positional<ArgumentOutOfRangeException>(index => collection[index] = 1, () => collection.Count);
        var observable = new ObservableCollection<int> { 0 };
        Positional<ArgumentOutOfRangeException>(index => observable[index] = 1, () => observable.Count);
        var keyed = new ByFirstLetter { "a" };
        Positional<ArgumentOutOfRangeException>(index => keyed[index] = "b", () => keyed.Count);
        var strings = new StringCollection { "a" };
        Positional<ArgumentOutOfRangeException>(index => strings[index] = "b", () => strings.Count);
        var ordered = new OrderedDictionary { { "key", 0 } };
        Positional<ArgumentOutOfRangeException>(index => ordered[index] = 1, () => ordered.Count);
        IOrderedDictionary orderedInterface = new OrderedDictionary { { "key", 0 } };
        Positional<ArgumentOutOfRangeException>(index => orderedInterface[index] = 1, () => orderedInterface.Count);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new List<int> { [0] = 5 });

        // In range, and still no write: the list behind the static type is read-only, or the key is taken.
        IList<int> readOnly = new ReadOnlyCollection<int>([0]);
        Assert.ThrowsExactly<NotSupportedException>(() => readOnly[0] = 1);
        Assert.AreEqual(0, readOnly[0]);
        ImmutableArray<int> oneElement = [0];
        IList<int> immutableArray = oneElement;
        Assert.ThrowsExactly<NotSupportedException>(() => immutableArray[0] = 1);
        Assert.AreEqual(0, immutableArray[0]);
        ImmutableList<int> oneNode = [0];
        IList<int> immutableList = oneNode;
        Assert.ThrowsExactly<NotSupportedException>(() => immutableList[0] = 1);
        Assert.AreEqual(0, immutableList[0]);
        var keys = new SortedList<int, string> { [1] = "a" }.Keys;
        Assert.ThrowsExactly<NotSupportedException>(() => keys[0] = 2);
        Assert.AreEqual(1, keys[0]);
        var wrapper = new Collection<int>(new ReadOnlyCollection<int>([0]));
        Assert.ThrowsExactly<NotSupportedException>(() => wrapper[0] = 1);
        Assert.AreEqual(0, wrapper[0]);
        var readOnlyArrayList = ArrayList.ReadOnly(new ArrayList { 0 });
        Assert.ThrowsExactly<NotSupportedException>(() => readOnlyArrayList[0] = 1);
        Assert.AreEqual(0, readOnlyArrayList[0]);
        var twoKeys = new ByFirstLetter { "a", "b" };
        Assert.ThrowsExactly<ArgumentException>(() => twoKeys[0] = "b");
        Assert.AreEqual("a", twoKeys[0]);

        // Virtual/eventing setters CAN shrink Count on an in-range positional write (a single subscriber skips CheckReentrancy).
        var clearingObservable = new ObservableCollection<int> { 1, 2 };
        clearingObservable.CollectionChanged += (_, _) =>
        {
            if (clearingObservable.Count > 0)
                clearingObservable.Clear();
        };
        clearingObservable[0] = 9;
        Assert.IsEmpty(clearingObservable);

        var clearingCollection = new ClearingCollection { 1, 2 };
        clearingCollection[0] = 9;
        Assert.IsEmpty(clearingCollection);

        var builder = new StringBuilder("a");
        Positional<ArgumentOutOfRangeException>(index => builder[index] = 'b', () => builder.Length);

        void Set(out int slot)
        {
            calls++;
            slot = 1;
        }

        void Bump(ref int slot)
        {
            calls++;
            slot++;
        }
    }

    /// <summary>
    ///     A write with a key adds or replaces, also when the key is an <c>int</c>, and <c>BitVector32</c> takes every
    ///     mask: neither is a positional write (docs/rules/WD8302.md, "Positional writes").
    /// </summary>
    [TestMethod]
    public void KeyedWriteAddsAndBitVectorTakesEveryMask()
    {
        var dictionary = new Dictionary<int, string>();
        Adds(() => dictionary[5] = "five", () => dictionary.Count);
        IDictionary<int, string> sortedList = new SortedList<int, string>();
        Adds(() => sortedList[5] = "five", () => sortedList.Count);
        var sorted = new SortedDictionary<int, string>();
        Adds(() => sorted[5] = "five", () => sorted.Count);
        var ordered = new OrderedDictionary<int, string>();
        Adds(() => ordered[5] = "five", () => ordered.Count);
        var builder = ImmutableDictionary.CreateBuilder<int, string>();
        Adds(() => builder[5] = "five", () => builder.Count);
        var sortedBuilder = ImmutableSortedDictionary.CreateBuilder<int, string>();
        Adds(() => sortedBuilder[5] = "five", () => sortedBuilder.Count);
        var concurrent = new ConcurrentDictionary<int, string>();
        Adds(() => concurrent[5] = "five", () => concurrent.Count);

        var byLength = new Dictionary<string, int>(new ByLength());
        var lookup = byLength.GetAlternateLookup<int>();
        Adds(() => lookup[3] = 1, () => byLength.Count);
        Assert.ThrowsExactly<KeyNotFoundException>(() => _ = lookup[9]);

        var flags = new BitVector32(0);
        int[] masks = [0, 5, -1, int.MaxValue, int.MinValue];
        foreach (var mask in masks)
        {
            flags[mask] = true;
            Assert.IsTrue(flags[mask]);
        }
    }

    /// <summary>
    ///     An array has the size its creation states, a negative size fails at the creation, and a spread copies its
    ///     source, so a later write to the source shows in no result (docs/rules/WD8302.md, known fact and fresh local).
    /// </summary>
    [TestMethod]
    public void CreatedArrayHasItsStatedSizeAndASpreadCopies()
    {
        int[] sizes = [0, 1, 3];
        foreach (var size in sizes)
            Assert.HasCount(size, new int[size]);

        var negative = sizes.Length - 4;
        Assert.ThrowsExactly<OverflowException>(() => _ = new int[negative]);
        int[] listed = [1, 2, 2];
        Assert.HasCount(3, listed);
        var two = listed[1];
        ImmutableSortedSet<int> set = [1, two, 2];
        Assert.HasCount(2, set);

        int[] source = [1, 2];
        int[] array = [.. source];
        List<int> list = [.. source];
        ImmutableArray<int> immutable = [.. source];
        IEnumerable<int> sequence = [.. source];
        IReadOnlyList<int> readOnly = [.. source];
        IList<int> writable = [.. source];
        Span<int> span = [.. source];
        ReadOnlySpan<int> readOnlySpan = [.. source];
        source[0] = 9;
        Assert.AreEqual(1, array[0]);
        Assert.AreEqual(1, list[0]);
        Assert.AreEqual(1, immutable[0]);
        Assert.AreEqual(1, sequence.First());
        Assert.AreEqual(1, readOnly[0]);
        Assert.AreEqual(1, writable[0]);
        Assert.AreEqual(1, span[0]);
        Assert.AreEqual(1, readOnlySpan[0]);
    }

    /// <summary>
    ///     A setter checks its index when it runs: after the right side of <c>=</c>, <c>op=</c> and <c>??=</c>, and after
    ///     the whole right side of a deconstruction, while a <c>^1</c> takes the size at the access. A change of the size
    ///     there makes an index that was in range fail (docs/rules/WD8302.md, stable).
    /// </summary>
    [TestMethod]
    public void SetterChecksTheIndexAfterTheRightSide()
    {
        var one = new List<int> { 0 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => one[0] = one.Remove(0) ? 1 : 2);
        var nulls = new List<string?> { null };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => nulls[0] ??= nulls.Remove(null) ? "a" : "b");
        var compound = new List<int> { 0 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => compound[0] += compound.Remove(0) ? 1 : 2);
        var two = new List<int> { 0, 5 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => (two[0], two[1]) = (1, two.Remove(0) ? 2 : 3));
        var last = new List<int> { 0, 5 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => last[^1] = last.Remove(0) ? 1 : 2);
        var kept = new List<int> { 0, 5 };
        kept[0] = kept.Remove(5) ? 1 : 2;
        Assert.AreEqual(1, kept[0]);
    }

    /// <summary>
    ///     An array of a reference type can be an array of a derived element type. A store into it, and a ref or out
    ///     argument, a ref local or a ref return of its element, check the element type and throw
    ///     <see cref="ArrayTypeMismatchException" /> for a value of another type. Null, a value of the runtime element type,
    ///     an in argument, a ref readonly local and a read pass, and so does every store into an array created with its
    ///     own type (docs/rules/WD8302.md, covariant arrays).
    /// </summary>
    [TestMethod]
    public void CovariantArrayChecksEveryWritableElement()
    {
        // A string[] seen as object?[], as a parameter of that type can receive it.
        var slots = (object?[])Array.CreateInstance(typeof(string), 1);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => slots[0] = 1);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => slots[0] ??= 1);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => (slots[0], _) = (1, 2));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => Store(out slots[0]));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => Touch(ref slots[0]));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => ThroughRefLocal(slots));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => ThroughRefAssignment(slots));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => First(slots));

        slots[0] = null;
        slots[0] = "text";
        Assert.IsTrue(Peek(in slots[0]));
        ref readonly var view = ref slots[0];
        Assert.AreEqual("text", view);
        Assert.AreEqual("text", slots[0]);

        var exact = new object?[1];
        exact[0] = 1;
        Store(out exact[0]);
        Assert.AreEqual(1, exact[0]);

        // An Enum[] holds no array of another type, since only value types derive from Enum; a ValueType[] can hold one.
        Assert.IsFalse(typeof(Enum[]).IsAssignableFrom(typeof(DayOfWeek[])));
        var values = (ValueType[])Array.CreateInstance(typeof(Enum), 1);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => values[0] = 1);
        return;

        static void Store(out object? value) => value = 1;
        static bool Touch(ref object? value) => value is null;
        static bool Peek(in object? value) => value is string;
        static ref object? First(object?[] array) => ref array[0];

        static void ThroughRefLocal(object?[] array)
        {
            ref var first = ref array[0];
            first = "unreached";
        }

        static void ThroughRefAssignment(object?[] array)
        {
            object? fallback = null;
            ref var target = ref fallback;
            target = ref array[0];
            target = "unreached";
        }
    }

    /// <summary>
    ///     A dynamic <c>+=</c> binds its operator at run time: a user-defined operator of the element runs inside the
    ///     write and can change the list, so a later index that the size test covered fails (docs/rules/WD8302.md,
    ///     change).
    /// </summary>
    [TestMethod]
    public void DynamicCompoundRunsAUserOperatorThatShrinksTheList()
    {
        var slots = new List<dynamic>();
        slots.Add(new Shrinker(slots));
        slots.Add(1);
        Assert.HasCount(2, slots);
        slots[0] += 1;
        Assert.HasCount(1, slots);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => (object)slots[1]);
    }

    private sealed class Shrinker(List<dynamic> owner)
    {
        // Removes as many elements from the end as it adds.
        public static Shrinker operator +(Shrinker shrinker, int amount)
        {
            shrinker.Owner.RemoveRange(shrinker.Owner.Count - amount, amount);
            return shrinker;
        }

        private List<dynamic> Owner { get; } = owner;
    }

    // A write with a key that the collection does not hold adds it.
    private static void Adds(Action write, Func<int> count)
    {
        Assert.AreEqual(0, count());
        write();
        Assert.AreEqual(1, count());
    }

    // Out of range on both sides throws; in range the write goes through and the size stays.
    private static void Positional<TException>(Action<int> write, Func<int> size) where TException : Exception
    {
        var before = size();
        Assert.AreEqual(1, before);
        Assert.ThrowsExactly<TException>(() => write(before));
        Assert.ThrowsExactly<TException>(() => write(-1));
        write(0);
        Assert.AreEqual(before, size());
    }

    private sealed class ClearingCollection : Collection<int>
    {
        protected override void SetItem(int index, int item)
        {
            ClearItems();
        }
    }

    private sealed class ByFirstLetter : KeyedCollection<char, string>
    {
        protected override char GetKeyForItem(string item)
        {
            return item[0];
        }
    }

    // Lets a text be found by its length, so the dictionary has an alternate lookup with an int key.
    private sealed class ByLength : IEqualityComparer<string>, IAlternateEqualityComparer<int, string>
    {
        public bool Equals(string? x, string? y)
        {
            return x?.Length == y?.Length;
        }

        public int GetHashCode(string obj)
        {
            return obj.Length;
        }

        public bool Equals(int alternate, string other)
        {
            return alternate == other.Length;
        }

        public int GetHashCode(int alternate)
        {
            return alternate;
        }

        public string Create(int alternate)
        {
            return new string('x', alternate);
        }
    }

    private static string Source(IEnumerable<Case> cases)
    {
        var source = new StringBuilder();
        source.AppendLine("using System.Collections.Immutable;");
        source.AppendLine("using System.Linq;");
        source.AppendLine("[Ward.FunctionalCore]");
        source.AppendLine("public static class Generated");
        source.AppendLine("{");
        foreach (var @case in cases)
            source.AppendLine(@case.Code);
        source.AppendLine("}");
        return source.ToString();
    }

    private static string MethodName(Diagnostic diagnostic)
    {
        var root = diagnostic.Location.SourceTree!.GetRoot();
        return root.FindNode(diagnostic.Location.SourceSpan).AncestorsAndSelf().OfType<MethodDeclarationSyntax>()
            .First().Identifier.Text;
    }

    private enum Truth
    {
        False,
        Unknown,
        True
    }

    private static Truth Not(Truth value)
    {
        return value switch
        {
            Truth.False => Truth.True,
            Truth.True => Truth.False,
            _ => Truth.Unknown
        };
    }

    private static Truth Of(bool value)
    {
        return value ? Truth.True : Truth.False;
    }

    /// <summary>
    ///     A generated method: a condition, the path form that places the use behind it, and the use with its bad
    ///     states. The variables are the index i and the size n, or the divisor d; j and flag are unknown.
    /// </summary>
    private sealed class Case
    {
        private readonly Node _condition;
        private readonly bool _negated;
        private readonly Func<decimal?, decimal, bool> _bad;
        private readonly bool _indexed;
        private readonly bool _understood;

        private Case(Kind kind, string name, string code, Node condition, bool negated, Func<decimal?, decimal, bool> bad,
            bool indexed, bool understood, decimal largestLiteral)
        {
            Kind = kind;
            Name = name;
            Code = code;
            _condition = condition;
            _negated = negated;
            _bad = bad;
            _indexed = indexed;
            _understood = understood;
            RepresentativeBound = (int)Math.Ceiling(2 * (2 * largestLiteral) + 2);
        }

        public Kind Kind { get; }
        public string Name { get; }
        public string Code { get; }

        /// <summary>
        ///     Every threshold of an atom is a literal minus an offset, at most twice the largest literal. The
        ///     representatives are the values next to each threshold and the pairs whose difference sits next to
        ///     each offset, so none is farther from zero than this bound.
        /// </summary>
        public int RepresentativeBound { get; }

        private bool Division => Kind is Kind.IntDivisor or Kind.LongDivisor or Kind.DecimalDivisor;

        public static Case Create(Random random, Kind kind, string name)
        {
            var literals = new Literals(random, kind == Kind.DecimalDivisor);
            var generator = new Generator(random, literals, kind);
            switch (kind)
            {
                case Kind.IntIndex or Kind.LongIndex:
                {
                    var (use, bad, indexed) = PositionUse(random, literals, kind);
                    var parameters = kind == Kind.IntIndex
                        ? "ImmutableArray<int> xs, int i, int j, bool flag"
                        : "int[] xs, long i, long j, bool flag";
                    return Create(random, generator, kind, name, parameters, use, bad, indexed, true, literals);
                }
                default:
                {
                    var type = kind switch { Kind.IntDivisor => "int", Kind.LongDivisor => "long", _ => "decimal" };
                    var offset = random.Next(3) == 0 ? 0 : literals.Positive();
                    var divisor = offset == 0 ? "d" : $"(d {(random.Next(2) == 0 ? "+" : "-")} {literals.Text(offset)})";
                    var sign = divisor.Contains('-', StringComparison.Ordinal) ? -1 : 1;
                    var use = random.Next(2) == 0 ? $"a / {divisor}" : $"a % {divisor}";
                    // The bad state d = -offset lies on the quarter grid the brute force walks, also for a fractional offset,
                    // which the exact decimal bounds read.
                    const bool understood = true;
                    var returns = type == "decimal" ? "decimal" : "long";
                    return Create(random, generator, kind, name, $"{type} a, {type} d, {type} j, bool flag", use,
                        (d, _) => d + sign * offset == 0, true, understood, literals, returns);
                }
            }
        }

        public static Case CreateDecimalClamp(Random random, string name)
        {
            var literals = new Literals(random, true);
            var generator = new Generator(random, literals, Kind.DecimalDivisor);
            var limit = literals.Any();
            var limitText = literals.Text(limit);
            var upperBound = random.Next(2) == 0;
            var use = upperBound ? $"System.Math.Clamp(0m, {limitText}, d)" : $"System.Math.Clamp(0m, d, {limitText})";
            Func<decimal?, decimal, bool> bad = upperBound
                ? (d, _) => d < limit
                : (d, _) => d > limit;
            return Create(random, generator, Kind.DecimalDivisor, name, "decimal a, decimal d, decimal j, bool flag",
                use, bad, true, true, literals, "decimal");
        }

        // Half of the conditions also carry a range test on the subjects, which may or may not be enough.
        private static Case Create(Random random, Generator generator, Kind kind, string name, string parameters, string use,
            Func<decimal?, decimal, bool> bad, bool indexed, bool understood, Literals literals, string returns = "int")
        {
            var condition = generator.Condition(3);
            var shape = random.Next(6);
            var negated = shape % 2 == 1;
            if (random.Next(2) == 0)
            {
                var range = generator.Range();
                condition = negated ? new Junction(new Negation(range), condition, false) : new Junction(range, condition, true);
            }

            var test = condition.Code;
            var zero = returns == "decimal" ? "0m" : "0";
            var code = shape switch
            {
                0 => $"public static {returns} {name}({parameters}) => ({test}) ? {use} : {zero};",
                1 => $"public static {returns} {name}({parameters}) => ({test}) ? {zero} : {use};",
                2 => $"public static {returns} {name}({parameters}) {{ if ({test}) return {use}; return {zero}; }}",
                3 => $"public static {returns} {name}({parameters}) {{ if ({test}) return {zero}; return {use}; }}",
                4 => $"public static bool {name}({parameters}) => ({test}) && {use} > 0;",
                _ => $"public static bool {name}({parameters}) => ({test}) || {use} > 0;"
            };
            return new Case(kind, name, code, condition, negated, bad, indexed, understood, literals.Largest);
        }

        // A use whose index is a constant or a size has no index variable, so i is no subject there.
        private static (string Use, Func<decimal?, decimal, bool> Bad, bool Indexed) PositionUse(Random random, Literals literals,
            Kind kind)
        {
            var offset = literals.PositiveWhole();
            var constant = literals.NonNegative();
            return random.Next(kind == Kind.IntIndex ? 7 : 6) switch
            {
                0 => ("xs[i]", static (i, n) => i < 0 || i >= n, true),
                1 => ($"xs[i + {offset}]", (i, n) => i + offset < 0 || i + offset >= n, true),
                2 => ($"xs[i - {offset}]", (i, n) => i - offset < 0 || i - offset >= n, true),
                3 => ($"xs[{constant}]", (_, n) => constant >= n, false),
                4 => ($"xs[^{offset}]", (_, n) => offset > n, false),
                5 => ($"xs[xs.Length - {offset}]", (_, n) => n - offset < 0, false),
                _ => ("xs[^i]", static (i, n) => i < 1 || i > n, true)
            };
        }

        /// <summary>A report is expected when the use is not understood, or when a bad state can reach it.</summary>
        public bool Expected()
        {
            return !_understood || BadStateReachable();
        }

        /// <summary>
        ///     Searches the box for a bad state that agrees with n &gt;= 0 and that the path does not rule out. Without
        ///     an index variable, i is unknown.
        /// </summary>
        private bool BadStateReachable()
        {
            var step = Kind == Kind.DecimalDivisor ? DecimalStep : 1m;
            var sizes = Division ? 0 : Box;
            for (var first = _indexed ? -Box : 0m; first <= (_indexed ? Box : 0); first += step)
            for (var n = 0; n <= sizes; n++)
            {
                decimal? subject = _indexed ? first : null;
                if (!_bad(subject, n))
                    continue;

                var test = _condition.Evaluate(subject, n);
                if ((_negated ? Not(test) : test) != Truth.False)
                    return true;
            }

            return false;
        }
    }

    private sealed class Literals(Random random, bool quarters)
    {
        public decimal Largest { get; private set; }

        public decimal Any()
        {
            return Track(Scaled(-LiteralLimit, LiteralLimit));
        }

        public decimal Positive()
        {
            var value = Scaled(0, LiteralLimit);
            return Track(value == 0 ? 1 : value);
        }

        public int PositiveWhole()
        {
            return (int)Track(random.Next(1, LiteralLimit + 1));
        }

        public int NonNegative()
        {
            return (int)Track(random.Next(0, LiteralLimit + 1));
        }

        /// <summary>The literal as C# text: a decimal literal for decimal cases, in parentheses when negative.</summary>
        public string Text(decimal value)
        {
            var text = quarters
                ? value.ToString("0.##", CultureInfo.InvariantCulture) + "m"
                : ((long)value).ToString(CultureInfo.InvariantCulture);
            return value < 0 ? $"({text})" : text;
        }

        private decimal Scaled(int low, int high)
        {
            return quarters ? random.Next(4 * low, 4 * high + 1) / 4m : random.Next(low, high + 1);
        }

        private decimal Track(decimal value)
        {
            Largest = Math.Max(Largest, Math.Abs(value));
            return value;
        }
    }

    /// <summary>A condition: its C# text and its three-valued value at (i, n), or at d for a division.</summary>
    private abstract class Node
    {
        public abstract string Code { get; }

        public abstract Truth Evaluate(decimal? first, decimal size);
    }

    private sealed class Atom(string code, Func<decimal?, decimal, Truth> evaluate) : Node
    {
        public override string Code { get; } = code;

        public override Truth Evaluate(decimal? first, decimal size)
        {
            return evaluate(first, size);
        }
    }

    private sealed class Negation(Node operand) : Node
    {
        public override string Code => $"!({operand.Code})";

        public override Truth Evaluate(decimal? first, decimal size)
        {
            return Not(operand.Evaluate(first, size));
        }
    }

    private sealed class Junction(Node left, Node right, bool conjunction) : Node
    {
        public override string Code => $"({left.Code}) {(conjunction ? "&&" : "||")} ({right.Code})";

        public override Truth Evaluate(decimal? first, decimal size)
        {
            var a = left.Evaluate(first, size);
            var b = right.Evaluate(first, size);
            return conjunction
                ? a == Truth.False || b == Truth.False ? Truth.False : a == Truth.True && b == Truth.True ? Truth.True : Truth.Unknown
                : a == Truth.True || b == Truth.True ? Truth.True : a == Truth.False && b == Truth.False ? Truth.False : Truth.Unknown;
        }
    }

    /// <summary>A term of a comparison: its text and its value, or null for a value the fragment does not know.</summary>
    private sealed class Term(string code, Func<decimal?, decimal, decimal?> value, bool variable)
    {
        public string Code { get; } = code;
        public Func<decimal?, decimal, decimal?> Value { get; } = value;
        public bool Variable { get; } = variable;
    }

    private sealed class Generator(Random random, Literals literals, Kind kind)
    {
        private static readonly string[] Operators = ["==", "!=", "<", "<=", ">", ">="];

        private bool Division => kind is Kind.IntDivisor or Kind.LongDivisor or Kind.DecimalDivisor;

        public Node Condition(int depth)
        {
            if (depth == 0 || random.Next(3) == 0)
                return Division ? DivisionAtom() : PositionAtom();

            return random.Next(5) switch
            {
                0 => new Negation(Condition(depth - 1)),
                1 or 2 => new Junction(Condition(depth - 1), Condition(depth - 1), true),
                _ => new Junction(Condition(depth - 1), Condition(depth - 1), false)
            };
        }

        /// <summary>A conjunction of bounds on the index and the size, or a test that excludes some divisors.</summary>
        public Node Range()
        {
            if (Division)
            {
                var value = literals.Any();
                var op = random.Next(3) switch { 0 => "!=", 1 => ">", _ => "<" };
                return Compared($"d {op} {literals.Text(value)}", op, static (d, _) => d, (_, _) => value);
            }

            var low = literals.Any();
            var offset = literals.NonNegative();
            var size = literals.NonNegative();
            Node lower = Compared($"i >= {literals.Text(low)}", ">=", static (i, _) => i, (_, _) => low);
            Node upper = random.Next(3) switch
            {
                0 => Compared($"i + {offset} < xs.Length", "<", (i, _) => i + offset, static (_, n) => n),
                1 => Compared($"i < xs.Length - {offset}", "<", static (i, _) => i, (_, n) => n - offset),
                _ => Compared($"i <= xs.Length - {offset}", "<=", static (i, _) => i, (_, n) => n - offset)
            };
            Node length = Compared($"xs.Length > {size}", ">", static (_, n) => n, (_, _) => size);
            return random.Next(3) switch
            {
                0 => new Junction(lower, upper, true),
                1 => new Junction(new Junction(lower, upper, true), length, true),
                _ => new Junction(lower, length, true)
            };
        }

        private static Node Compared(string code, string op, Func<decimal?, decimal, decimal?> left, Func<decimal?, decimal, decimal?> right)
        {
            return new Atom(code, (x, n) => left(x, n) is { } l && right(x, n) is { } r ? Of(Holds(l, op, r)) : Truth.Unknown);
        }

        private static bool Holds(decimal left, string op, decimal right)
        {
            return op switch
            {
                "==" => left == right,
                "!=" => left != right,
                "<" => left < right,
                "<=" => left <= right,
                ">" => left > right,
                _ => left >= right
            };
        }

        private Node PositionAtom()
        {
            var a = literals.NonNegative();
            var b = literals.NonNegative();
            var (low, high) = (Math.Min(a, b), Math.Max(a, b));
            var signed = literals.Any();
            var other = literals.Any();
            var immutable = kind == Kind.IntIndex;
            return random.Next(18) switch
            {
                < 6 => Comparison(),
                6 => immutable ? new Atom("xs.IsEmpty", static (_, n) => Of(n == 0)) : new Atom("xs.Length == 0", static (_, n) => Of(n == 0)),
                7 => immutable ? new Atom("xs.IsDefaultOrEmpty", static (_, n) => Of(n == 0)) : Comparison(),
                8 => new Atom("xs.Any()", static (_, n) => Of(n > 0)),
                9 => ListPattern(),
                10 => random.Next(2) == 0
                    ? new Atom($"xs is {{ Length: > {a} }}", (_, n) => Of(n > a))
                    : new Atom($"xs is {{ Length: {a} }}", (_, n) => Of(n == a)),
                11 => new Atom($"xs.Length is >= {low} and <= {high}", (_, n) => Of(n >= low && n <= high)),
                12 => Range("i", signed, other),
                13 => new Atom(random.Next(2) == 0 ? "flag" : "xs.Length == j", static (_, _) => Truth.Unknown),
                14 => new Atom(random.Next(2) == 0 ? "j > 0" : "i == j", static (_, _) => Truth.Unknown),
                15 or 16 when immutable => Unsigned(),
                _ => new Atom($"i is not {literals.Text(signed)}", (i, _) => i is { } value ? Of(value != signed) : Truth.Unknown)
            };
        }

        // (uint)x OP (uint)y over int values: the unsigned value of a negative x is x + 2^32.
        private Node Unsigned()
        {
            Term left, right;
            do
            {
                left = UnsignedTerm();
                right = UnsignedTerm();
            } while (!left.Variable && !right.Variable);

            var op = Operators[random.Next(Operators.Length)];
            return Compared($"{left.Code} {op} {right.Code}", op, left.Value, right.Value);
        }

        private Term UnsignedTerm()
        {
            var offset = literals.PositiveWhole();
            var constant = literals.NonNegative();
            return random.Next(6) switch
            {
                0 => new Term("(uint)i", static (i, _) => AsUnsigned(i), true),
                1 => new Term($"(uint)(i + {offset})", (i, _) => AsUnsigned(i + offset), true),
                2 => new Term($"(uint)(i - {offset})", (i, _) => AsUnsigned(i - offset), true),
                3 => new Term("(uint)xs.Length", static (_, n) => n, true),
                4 => new Term($"{constant}u", (_, _) => constant, false),
                _ => new Term("(uint)j", static (_, _) => null, true)
            };

            static decimal? AsUnsigned(decimal? value)
            {
                return value is { } signed && signed < 0 ? signed + Unsigned32 : value;
            }
        }

        private Node DivisionAtom()
        {
            var signed = literals.Any();
            var other = literals.Any();
            return random.Next(8) switch
            {
                < 4 => Comparison(),
                4 => Range("d", signed, other),
                5 => new Atom($"d is {literals.Text(signed)}", (d, _) => d is { } value ? Of(value == signed) : Truth.Unknown),
                6 => new Atom($"d is not {literals.Text(signed)}", (d, _) => d is { } value ? Of(value != signed) : Truth.Unknown),
                _ => new Atom(random.Next(2) == 0 ? "flag" : "j != 0", static (_, _) => Truth.Unknown)
            };
        }

        private Node Range(string variable, decimal first, decimal second)
        {
            var (low, high) = (Math.Min(first, second), Math.Max(first, second));
            return first <= second
                ? new Atom($"{variable} is >= {literals.Text(low)} and <= {literals.Text(high)}",
                    (x, _) => x is { } value ? Of(value >= low && value <= high) : Truth.Unknown)
                : new Atom($"{variable} is < {literals.Text(low)} or > {literals.Text(high)}",
                    (x, _) => x is { } value ? Of(value < low || value > high) : Truth.Unknown);
        }

        private Node ListPattern()
        {
            var (code, size, open) = random.Next(6) switch
            {
                0 => ("[]", 0, false),
                1 => ("[_]", 1, false),
                2 => ("[_, _]", 2, false),
                3 => ("[_, ..]", 1, true),
                4 => ("[_, _, ..]", 2, true),
                _ => ("[.., _, _, _]", 3, true)
            };
            return random.Next(3) == 0
                ? new Atom($"xs is not {code}", (_, n) => Of(!(open ? n >= size : n == size)))
                : new Atom($"xs is {code}", (_, n) => Of(open ? n >= size : n == size));
        }

        private Node Comparison()
        {
            Term left, right;
            do
            {
                left = RandomTerm();
                right = RandomTerm();
            } while (!left.Variable && !right.Variable);

            var op = Operators[random.Next(Operators.Length)];
            return Compared($"{left.Code} {op} {right.Code}", op, left.Value, right.Value);
        }

        private Term RandomTerm()
        {
            var subject = Division ? "d" : "i";
            var offset = Division ? literals.Positive() : literals.PositiveWhole();
            var constant = literals.Any();
            var choice = random.Next(Division ? 5 : 8);
            return choice switch
            {
                0 => new Term(subject, static (x, _) => x, true),
                1 => new Term($"{subject} + {literals.Text(offset)}", (x, _) => x + offset, true),
                2 => new Term($"{subject} - {literals.Text(offset)}", (x, _) => x - offset, true),
                3 => new Term(literals.Text(constant), (_, _) => constant, false),
                4 => new Term("j", static (_, _) => null, true),
                5 => new Term("xs.Length", static (_, n) => n, true),
                6 => new Term($"xs.Length - {offset}", (_, n) => n - offset, true),
                _ => new Term($"xs.Length + {offset}", (_, n) => n + offset, true)
            };
        }
    }
}
