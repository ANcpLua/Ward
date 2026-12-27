using System;
using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Shared;

/// <summary>
///     Runtime measurements backing member table rows (docs/model/purity.md, "The member table"; docs/rules/WD8102.md).
/// </summary>
[TestClass]
public sealed class MemberTableRuntimeTests(TestContext testContext)
{
    /// <summary>
    ///     floating(T): a division of <c>Vector&lt;float&gt;</c> or <c>Vector&lt;double&gt;</c> by zero gives an infinity or
    ///     NaN and throws nothing, while <c>Vector&lt;int&gt;</c> throws <see cref="DivideByZeroException" />
    ///     (docs/model/purity.md, "The member table").
    /// </summary>
    [TestMethod]
    public void VectorDivision_FloatingPointByZeroThrowsNothing()
    {
        Assert.IsTrue(double.IsPositiveInfinity(Vector.Divide(new Vector<double>(1.0), 0.0)[0]));
        Assert.IsTrue(double.IsNaN(Vector.Divide(Vector<double>.Zero, Vector<double>.Zero)[0]));
        Assert.IsTrue(float.IsPositiveInfinity((new Vector<float>(1f) / 0f)[0]));
        Assert.IsTrue(float.IsNaN((Vector<float>.Zero / Vector<float>.Zero)[0]));
        var zero = 0;
        Assert.ThrowsExactly<DivideByZeroException>(() => new Vector<int>(1) / zero);
        Assert.ThrowsExactly<DivideByZeroException>(() => Vector.Divide(new Vector<int>(1), Vector<int>.Zero));
    }

    /// <summary>
    ///     The range preconditions of <c>sbyte</c>, <c>ushort</c> and <c>uint</c> CreateChecked, as those of <c>byte</c>,
    ///     <c>short</c> and <c>int</c>: a value strictly between the bounds converts, through truncation toward zero for a
    ///     fraction, and a value at a bound or beyond, or NaN, throws <see cref="OverflowException" /> (measured
    ///     2026-12-05 with SDK 11.0.100, finding mta-gap-sbyte-cc, -uint16-cc, -uint32-cc).
    /// </summary>
    [TestMethod]
    public void CreateCheckedBounds_Measure()
    {
        Bounds<sbyte>(-129, 128);
        Bounds<ushort>(-1, 65536);
        Bounds<uint>(-1, 4294967296);
        return;

        static void Bounds<T>(long below, long above) where T : INumberBase<T>
        {
            foreach (var inside in new[] { below + 1, above - 1 })
            {
                _ = T.CreateChecked(inside);
                _ = T.CreateChecked((Int128)inside);
                _ = T.CreateChecked((double)inside);
                _ = T.CreateChecked((decimal)inside);
            }

            _ = T.CreateChecked(below + 0.5);
            _ = T.CreateChecked(above - 0.5);
            _ = T.CreateChecked(below + 0.5m);
            _ = T.CreateChecked(above - 0.5m);
            foreach (var outside in new[] { below, above })
            {
                Assert.ThrowsExactly<OverflowException>(() => T.CreateChecked(outside));
                Assert.ThrowsExactly<OverflowException>(() => T.CreateChecked((Int128)outside));
                Assert.ThrowsExactly<OverflowException>(() => T.CreateChecked((double)outside));
                Assert.ThrowsExactly<OverflowException>(() => T.CreateChecked((decimal)outside));
            }

            Assert.ThrowsExactly<OverflowException>(() => T.CreateChecked(double.NaN));
        }
    }

    /// <summary>
    ///     The instead of the CreateChecked rows: between NFloat, BigInteger or BFloat16 and Decimal32, Decimal64 or
    ///     Decimal128, and between NFloat and BigInteger or BFloat16, CreateChecked, CreateSaturating and CreateTruncating
    ///     all throw <see cref="NotSupportedException" /> for the value one (22 of 576 pairs of System numeric types,
    ///     measured 2026-12-05 with SDK 11.0.100), while the way through double converts; BigInteger and BFloat16 convert
    ///     into each other.
    /// </summary>
    [TestMethod]
    public void CreateBetweenNewNumericTypes_Measure()
    {
        var failures = 0;
        Pairs<NFloat>(ref failures);
        Pairs<BigInteger>(ref failures);
        Pairs<BFloat16>(ref failures);
        Assert.AreEqual(18, failures);

        Assert.ThrowsExactly<NotSupportedException>(() => NFloat.CreateChecked(BigInteger.One));
        Assert.ThrowsExactly<NotSupportedException>(() => BigInteger.CreateSaturating(new NFloat(1.0)));
        Assert.ThrowsExactly<NotSupportedException>(() => NFloat.CreateTruncating(BFloat16.One));
        Assert.ThrowsExactly<NotSupportedException>(() => BFloat16.CreateChecked(new NFloat(1.0)));
        Assert.AreEqual(BigInteger.One, BigInteger.CreateChecked(BFloat16.One));
        Assert.AreEqual(BFloat16.One, BFloat16.CreateChecked(BigInteger.One));
        Assert.AreEqual(Decimal64.One, Decimal64.CreateChecked(double.CreateChecked(new NFloat(1.0))));
        Assert.AreEqual(BigInteger.One, BigInteger.CreateChecked(double.CreateChecked(Decimal128.One)));
        return;

        static void Pairs<T>(ref int failures) where T : INumberBase<T>
        {
            failures += Count<T, Decimal32>() + Count<T, Decimal64>() + Count<T, Decimal128>();
        }

        static int Count<TLeft, TRight>() where TLeft : INumberBase<TLeft> where TRight : INumberBase<TRight>
        {
            var count = 0;
            foreach (var create in new[]
                     {
                         () => Throws(() => TLeft.CreateChecked(TRight.One)),
                         () => Throws(() => TLeft.CreateSaturating(TRight.One)),
                         () => Throws(() => TLeft.CreateTruncating(TRight.One)),
                         () => Throws(() => TRight.CreateChecked(TLeft.One)),
                         () => Throws(() => TRight.CreateSaturating(TLeft.One)),
                         () => Throws(() => TRight.CreateTruncating(TLeft.One))
                     })
                if (create())
                    count++;

            return count / 3;
        }

        static bool Throws(Func<object> create)
        {
            try
            {
                _ = create();
                return false;
            }
            catch (NotSupportedException)
            {
                return true;
            }
        }
    }

    /// <summary>
    ///     vector(T) on the GetHashCode and ToString rows of <c>Vector&lt;T&gt;</c>: over <c>decimal</c> both throw
    ///     <see cref="NotSupportedException" />, over <c>int</c> neither does (measured 2026-12-05 with SDK 11.0.100).
    /// </summary>
    [TestMethod]
    public void VectorOfAnUnsupportedElementType_Measure()
    {
        Vector<decimal> unsupported = default;
        Assert.ThrowsExactly<NotSupportedException>(() => unsupported.GetHashCode());
        Assert.ThrowsExactly<NotSupportedException>(() => unsupported.ToString());
        Vector<int> supported = default;
        _ = supported.GetHashCode();
        Assert.IsFalse(string.IsNullOrEmpty(supported.ToString()));
    }

    /// <summary>
    ///     The three rows the Neon judge reopened on 2026-12-05 (judge-b.md), measured that day with SDK 11.0.100 on
    ///     osx-arm64: JapaneseCalendar.ToFourDigitYear accepts 1 to 7981, the last year of the current era, and throws
    ///     <see cref="ArgumentOutOfRangeException" /> from 7982 on; double.CreateChecked from a Complex&lt;float&gt; or
    ///     Complex&lt;Half&gt; with an imaginary part throws <see cref="OverflowException" />, from Complex and
    ///     Complex&lt;double&gt; it gives NaN; the ReadOnlySpan and ReadOnlyMemory constructors over (array, start, length)
    ///     throw outside start + length &lt;= array.Length and accept (null, 0, 0).
    /// </summary>
    [TestMethod]
    public void DoubleFromComplex_Measure()
    {
        var japanese = new JapaneseCalendar();
        Assert.AreEqual(7981, japanese.ToFourDigitYear(7981));
        Assert.AreEqual(7981, japanese.GetYear(japanese.MaxSupportedDateTime));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => japanese.ToFourDigitYear(7982));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => japanese.ToFourDigitYear(int.MaxValue));

        Assert.ThrowsExactly<OverflowException>(() => double.CreateChecked(new Complex<float>(1, 1)));
        Assert.ThrowsExactly<OverflowException>(() => double.CreateChecked(new Complex<Half>((Half)1, (Half)1)));
        Assert.AreEqual(1.0, double.CreateChecked(new Complex<float>(1, 0)));
        Assert.IsTrue(double.IsNaN(double.CreateChecked(new Complex(1, 1))));
        Assert.IsTrue(double.IsNaN(double.CreateChecked(new Complex<double>(1, 1))));

        Assert.IsTrue(new ReadOnlySpan<int>(null, 0, 0).IsEmpty);
        Assert.IsTrue(new ReadOnlyMemory<int>(null, 0, 0).IsEmpty);
        Assert.IsTrue(new ReadOnlySpan<int>(new int[2], 2, 0).IsEmpty);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new ReadOnlySpan<int>(new int[2], 1, 2).Length);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new ReadOnlyMemory<int>(new int[2], 1, 2).Length);
    }

    private const string RegisteredScheme = "fprog-probe-reg";
    private const string UnregisteredScheme = "fprog-probe-unreg";

    [TestMethod]
    public void UriParserRegistry_MeasureTryCreateAndIsWellFormed()
    {
        if (!UriParser.IsKnownScheme(RegisteredScheme))
            UriParser.Register(new GenericUriParser(GenericUriParserOptions.NoFragment), RegisteredScheme, 0);

        var okReg = Uri.TryCreate(
            new Uri($"{RegisteredScheme}://h/a/b/"),
            new Uri("../c/./d#f", UriKind.Relative),
            out var uriReg);
        var okUnreg = Uri.TryCreate(
            new Uri($"{UnregisteredScheme}://h/a/b/"),
            new Uri("../c/./d#f", UriKind.Relative),
            out var uriUnreg);

        var wfReg = Uri.IsWellFormedUriString($"{RegisteredScheme}://h/a/../b#f", UriKind.Absolute);
        var wfUnreg = Uri.IsWellFormedUriString($"{UnregisteredScheme}://h/a/../b#f", UriKind.Absolute);

        testContext.WriteLine($"TryCreate(Uri, Uri): reg=({okReg}, {uriReg?.AbsoluteUri}) unreg=({okUnreg}, {uriUnreg?.AbsoluteUri})");
        testContext.WriteLine($"IsWellFormedUriString: reg={wfReg} unreg={wfUnreg}");

        Assert.IsTrue(okReg);
        Assert.IsTrue(okUnreg);
        Assert.IsNotNull(uriReg);
        Assert.IsNotNull(uriUnreg);
        Assert.AreEqual($"{RegisteredScheme}://h/a/c/d%23f", uriReg.AbsoluteUri);
        Assert.AreEqual($"{UnregisteredScheme}://h/a/c/d#f", uriUnreg.AbsoluteUri);
        Assert.AreNotEqual(uriReg.AbsoluteUri, uriUnreg.AbsoluteUri);

        // The constructor over two Uri values combines them the same way, so the base's registered parser decides it too.
        var built = new Uri(new Uri($"{RegisteredScheme}://h/a/b/"), new Uri("../c/./d#f", UriKind.Relative));
        var builtUnregistered = new Uri(new Uri($"{UnregisteredScheme}://h/a/b/"), new Uri("../c/./d#f", UriKind.Relative));
        testContext.WriteLine($"new Uri(Uri, Uri): reg={built.AbsoluteUri} unreg={builtUnregistered.AbsoluteUri}");
        Assert.AreEqual($"{RegisteredScheme}://h/a/c/d%23f", built.AbsoluteUri);
        Assert.AreEqual($"{UnregisteredScheme}://h/a/c/d#f", builtUnregistered.AbsoluteUri);

        Assert.IsFalse(wfReg);
        Assert.IsTrue(wfUnreg);
    }

    /// <summary>
    ///     exact(array): a writable span or memory over an array of reference type checks that the array is exactly
    ///     <c>T[]</c> and throws <see cref="ArrayTypeMismatchException" /> for an array of a derived element type, while a
    ///     read-only view and an array of a value type pass (docs/model/purity.md, "The member table").
    /// </summary>
    [TestMethod]
    public void WritableSpanOverACovariantArray_Measure()
    {
        var values = (object[])Array.CreateInstance(typeof(string), 2);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = new Span<object>(values));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = new Span<object>(values, 0, 1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = new Memory<object>(values));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = new Memory<object>(values, 0, 1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = values.AsSpan());
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = values.AsSpan(1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = values.AsSpan(0, 1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = values.AsSpan(1..));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = values.AsMemory());
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = values.AsMemory(1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => Convert(values));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = (Memory<object>)values);

        ReadOnlySpan<object> view = values;
        Assert.IsNull(view[1]);
        Assert.IsNull(new ReadOnlyMemory<object>(values).Span[1]);
        return;

        static void Convert(object[] array)
        {
            Span<object> span = array;
            span[0] = "unreached";
        }
    }

    /// <summary>
    ///     culturefree(comparer): <c>Comparer&lt;string&gt;.Default</c> orders "ä" and "z" one way under de-DE and the other
    ///     under sv-SE, while the default comparers of numbers, dates, chars and tuples of them give the same order under
    ///     both (docs/model/purity.md, "The member table").
    /// </summary>
    [TestMethod]
    public void DefaultComparer_MeasureCurrentCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var german = Orders();
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            var swedish = Orders();
            testContext.WriteLine($"de-DE {german.Text} sv-SE {swedish.Text}");
            Assert.AreNotEqual(german.Text, swedish.Text);
            Assert.AreSequenceEqual(german.Free, swedish.Free);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        return;

        // The signs stay numbers: formatted under sv-SE, -1 reads with U+2212 as its minus sign.
        static (int Text, int[] Free) Orders()
        {
            var text = Order("ä", "z");
            int[] free =
            [
                Order(-1, 2),
                Order('ä', 'z'),
                Order(DateTime.MinValue, DateTime.MaxValue),
                Order((1, 'ä'), (1, 'z')),
                Order<DayOfWeek?>(DayOfWeek.Sunday, null),
                OrderOneAfterZero<BFloat16>(),
                OrderOneAfterZero<Decimal32>(),
                OrderOneAfterZero<Decimal64>(),
                OrderOneAfterZero<Decimal128>()
            ];
            return (text, free);
        }

        static int OrderOneAfterZero<T>() where T : INumberBase<T>
        {
            return Order(T.One, T.Zero);
        }

        // Comparer<T>.Default as an untyped Sort receives it, read through a type parameter.
        static int Order<T>(T first, T second)
        {
            return Math.Sign(System.Collections.Generic.Comparer<T>.Default.Compare(first, second));
        }
    }

    /// <summary>
    ///     The run-time behaviour behind the fixes of the 0.13.0 review (docs/rules/WD8302.md): a fractional held size,
    ///     a conditional reference into a covariant array, the StringBuilder indexer, a deconstruction into an
    ///     ObservableCollection, Vector&lt;T&gt; over an unsupported type, Array.Fill, ArraySegment and AsMemory(string, Range).
    /// </summary>
    [TestMethod]
    public void Review013_Measure()
    {
        int[] empty = [];
        decimal below = empty.Length - 0.5m;
        Assert.ThrowsExactly<ArgumentException>(() => Math.Clamp(0m, 0m, below));

        var covariant = (object[])Array.CreateInstance(typeof(string), 1);
        object fallback = 0;
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => AssignThroughCondition(covariant, true, fallback));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => TouchThroughCondition(covariant, true, fallback));

        var sb = new System.Text.StringBuilder("x");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => sb[0] = sb.Clear().Length == 0 ? 'a' : 'b');
        var empties = new System.Text.StringBuilder();
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => _ = empties[^1]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => empties[^1] = 'a');

        var observed = new System.Collections.ObjectModel.ObservableCollection<int> { 10, 20 };
        observed.CollectionChanged += (_, _) =>
        {
            if (observed.Count > 0)
                observed.Clear();
        };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => (observed[0], observed[1]) = (1, 2));

        Assert.ThrowsExactly<NotSupportedException>(() => _ = default(Vector<decimal>) / 1m);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.Divide(default(Vector<char>), 'a'));
        Assert.IsTrue(Vector<byte>.IsSupported && Vector<sbyte>.IsSupported
                      && Vector<short>.IsSupported && Vector<ushort>.IsSupported
                      && Vector<int>.IsSupported && Vector<uint>.IsSupported
                      && Vector<long>.IsSupported && Vector<ulong>.IsSupported
                      && Vector<nint>.IsSupported && Vector<nuint>.IsSupported
                      && Vector<float>.IsSupported && Vector<double>.IsSupported);
        Assert.IsFalse(Vector<decimal>.IsSupported || Vector<char>.IsSupported
                       || Vector<Half>.IsSupported || Vector<bool>.IsSupported);

        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => Array.Fill(covariant, 1));
        Array.Fill(covariant, "text");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Array.Fill(new int[1], 1, 0, 5));
        var segment = new ArraySegment<object>(covariant);
        Assert.AreEqual("text", segment[0]);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => segment[0] = 1);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = "ab".AsMemory(0..5));
        return;

        static object AssignThroughCondition(object[] slots, bool flag, object other)
        {
            (flag ? ref slots[0] : ref other) = 1;
            return other;
        }

        static void TouchThroughCondition(object[] slots, bool flag, object other) => Touch(ref flag ? ref slots[0] : ref other);

        static void Touch(ref object slot) => slot = slot is string ? 1 : 2;
    }

    /// <summary>
    ///     From the review of 9d27154: a default boxed into an object[] that is a string[] throws, and a user-defined
    ///     conversion of a compound operand runs after the access and before the setter (docs/rules/WD8302.md).
    /// </summary>
    [TestMethod]
    public void Review013Followup_Measure()
    {
        var covariant = (object[])Array.CreateInstance(typeof(string), 1);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => covariant[0] = default(int));
        covariant[0] = null!;
        Assert.IsNull(covariant[0]);

        var items = new System.Collections.Generic.List<int> { 1 };
        var box = new ClearingBox(items);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => items[0] += box);
        Assert.IsEmpty(items);
    }

    // Clears the list that holds the value it converts for.
    private sealed class ClearingBox(System.Collections.Generic.List<int> owner)
    {
        public static implicit operator int(ClearingBox box)
        {
            box.Owner.Clear();
            return 1;
        }

        private System.Collections.Generic.List<int> Owner { get; } = owner;
    }

    /// <summary>
    ///     N2 and N3 of the 0.14.0 review: a null store through an ArraySegment over a covariant array, Array.Fill with
    ///     null, with a count of 0 and over an empty array throw nothing, while a value of another type does
    ///     (docs/model/purity.md, nullvalue).
    /// </summary>
    [TestMethod]
    public void Review014_Measure()
    {
        var covariant = (object?[])Array.CreateInstance(typeof(string), 2);
        var segment = new ArraySegment<object?>(covariant);
        segment[0] = null;
        Assert.IsNull(segment[0]);
        Array.Fill(covariant, null);
        Array.Fill(covariant, 1, 0, 0);
        var empty = (object[])Array.CreateInstance(typeof(string), 0);
        Array.Fill(empty, 1);
        Assert.IsEmpty(empty);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => Array.Fill(covariant, 1, 0, 1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => segment[1] = 1);
    }

    [TestMethod]
    public void CaseInsensitiveComparer_MeasureCurrentCulture()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var ctorTr = new CaseInsensitiveComparer().Compare("i", "I");
            var defTr = CaseInsensitiveComparer.Default.Compare("i", "I");
            var invTr = CaseInsensitiveComparer.DefaultInvariant.Compare("i", "I");

            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var ctorInv = new CaseInsensitiveComparer().Compare("i", "I");
            var defInv = CaseInsensitiveComparer.Default.Compare("i", "I");
            var invInv = CaseInsensitiveComparer.DefaultInvariant.Compare("i", "I");

            testContext.WriteLine($"CaseInsensitiveComparer(\"i\", \"I\"): tr-TR=(ctor:{ctorTr}, Default:{defTr}, DefaultInvariant:{invTr}) invariant=(ctor:{ctorInv}, Default:{defInv}, DefaultInvariant:{invInv})");

            Assert.AreNotEqual(0, ctorTr);
            Assert.AreNotEqual(0, defTr);
            Assert.AreEqual(0, invTr);
            Assert.AreEqual(0, ctorInv);
            Assert.AreEqual(0, defInv);
            Assert.AreEqual(0, invInv);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    /// <summary>
    ///     Measures every <c>ArraySegment&lt;T&gt;</c> constructor, slice, span/memory accessor, conversion and copy form
    ///     across <c>default</c>, <c>Empty</c>, exact arrays and covariant arrays (docs/rules/WD8302.md, "Covariant arrays").
    /// </summary>
    [TestMethod]
    public void ArraySegmentForms_Measure()
    {
        var cov = (object[])Array.CreateInstance(typeof(string), 2);
        var exactObj = new object[2];
        var ints = new[] { 10, 20 };

        // Constructors and implicit T[] -> ArraySegment<T> do not perform covariant element checks.
        Assert.ThrowsExactly<ArgumentNullException>(() => _ = new ArraySegment<object>(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => _ = new ArraySegment<object>(null!, 0, 0));
        Assert.HasCount(2, new ArraySegment<object>(cov));
        Assert.HasCount(2, new ArraySegment<object>(cov, 0, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new ArraySegment<int>(ints, -1, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new ArraySegment<int>(ints, 0, -1));
        Assert.ThrowsExactly<ArgumentException>(() => _ = new ArraySegment<int>(ints, 1, 2));
        ArraySegment<object> fromNull = null!;
        Assert.IsEmpty(fromNull);
        ArraySegment<object> fromCov = cov;
        Assert.HasCount(2, fromCov);

        ArraySegment<int> defInt = default;
        ArraySegment<object> defObj = default;
        var newObj = new ArraySegment<object>();
        var emptyObj = ArraySegment<object>.Empty;
        var covSeg = new ArraySegment<object>(cov);
        var covZero = new ArraySegment<object>(cov, 0, 0);
        var exactSeg = new ArraySegment<object>(exactObj);
        var intSeg = new ArraySegment<int>(ints);

        // Slice throws InvalidOperationException on default even for index 0, and ArgumentOutOfRangeException out of range.
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = defInt.Slice(0));
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = defInt.Slice(0, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.Slice(3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.Slice(-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.Slice(1, 2));
        Assert.HasCount(2, covSeg.Slice(0));
        Assert.HasCount(1, covSeg.Slice(0, 1));

        // default, new ArraySegment<T>() and Empty produce empty writable views without throwing.
        Assert.IsTrue(defInt.AsSpan().IsEmpty);
        Assert.IsTrue(defObj.AsSpan().IsEmpty);
        Assert.IsTrue(newObj.AsSpan().IsEmpty);
        Assert.IsTrue(emptyObj.AsSpan().IsEmpty);
        Assert.IsTrue(defInt.AsMemory().IsEmpty);
        Assert.IsTrue(defObj.AsMemory().IsEmpty);
        Assert.IsTrue(newObj.AsMemory().IsEmpty);
        Assert.IsTrue(emptyObj.AsMemory().IsEmpty);
        Assert.IsTrue(defInt.AsSpan(0).IsEmpty);
        Assert.IsTrue(defInt.AsSpan(0, 0).IsEmpty);
        Assert.IsTrue(defInt.AsSpan(^0).IsEmpty);
        Assert.IsTrue(defInt.AsSpan(0..0).IsEmpty);
        Assert.IsTrue(defInt.AsMemory(0).IsEmpty);
        Assert.IsTrue(defInt.AsMemory(0, 0).IsEmpty);
        Assert.IsTrue(defObj.AsSpan(0).IsEmpty);
        Assert.IsTrue(defObj.AsSpan(0, 0).IsEmpty);
        Assert.IsTrue(defObj.AsMemory(0).IsEmpty);
        Assert.IsTrue(defObj.AsMemory(0, 0).IsEmpty);
        Assert.IsTrue(((Span<object>)defObj).IsEmpty);
        Assert.IsTrue(((Span<object>)newObj).IsEmpty);
        Assert.IsTrue(((Span<object>)emptyObj).IsEmpty);
        Assert.IsTrue(((Memory<object>)defObj).IsEmpty);
        Assert.IsTrue(((Memory<object>)newObj).IsEmpty);
        Assert.IsTrue(((Memory<object>)emptyObj).IsEmpty);

        // Exact and value-type segments succeed in range and throw ArgumentOutOfRangeException out of range.
        Assert.HasCount(2, exactSeg.AsSpan());
        Assert.HasCount(2, exactSeg.AsMemory());
        Assert.HasCount(2, (Span<object>)exactSeg);
        Assert.HasCount(2, (Memory<object>)exactSeg);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.AsSpan(3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.AsSpan(1, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.AsSpan(^3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.AsSpan(0..3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.AsMemory(3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = intSeg.AsMemory(1, 2));

        // Every writable Span/Memory form over a covariant ArraySegment<object> throws ArrayTypeMismatchException,
        // including zero-length segments and zero-length slices.
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan());
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covZero.AsSpan());
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsMemory());
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covZero.AsMemory());
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan(0));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan(0, 0));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan(0, 1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan(^1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan(0..0));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsSpan(0..1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsMemory(0));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsMemory(0, 0));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = covSeg.AsMemory(0, 1));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = (Span<object>)covSeg);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = (Span<object>)covZero);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = (Memory<object>)covSeg);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => _ = (Memory<object>)covZero);

        // Read-only views never throw on default or covariant segments; ToArray on them is safe too.
        ReadOnlySpan<object> roCovSpan = covSeg;
        ReadOnlyMemory<object> roCovMem = covSeg;
        ReadOnlySpan<object> roDefSpan = defObj;
        ReadOnlyMemory<object> roDefMem = defObj;
        Assert.HasCount(2, roCovSpan);
        Assert.HasCount(2, roCovMem);
        Assert.IsTrue(roDefSpan.IsEmpty);
        Assert.IsTrue(roDefMem.IsEmpty);
        Assert.HasCount(2, roCovSpan.ToArray());
        Assert.IsEmpty(roDefSpan.ToArray());

        // ToArray, GetEnumerator and direct collection spread throw InvalidOperationException on default.
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = defInt.ToArray());
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = defInt.GetEnumerator());
        Assert.ThrowsExactly<InvalidOperationException>(() => { int[] _ = [.. defInt]; });
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => covSeg[0] = 1);
        covSeg[0] = null!;
    }

    /// <summary>
    ///     Measures the legacy findings closed after 0.14.0 (verdict-0.14.0.md, F1-F7 and M1-M3): conditional ref
    ///     assignments storing null, tuple-literal and wrapped user-defined conversions, <c>string += object</c>
    ///     calling <c>ToString</c>, <c>ArraySegment&lt;T&gt;</c> right-hand-side reset and <c>^1</c>, the 24 generic
    ///     <c>Vector</c> / <c>Vector&lt;T&gt;</c> rows over unsupported element types, boxed <c>default(int?)</c>, and
    ///     culture-free ordering of <see cref="System.Runtime.InteropServices.NFloat" />.
    /// </summary>
    [TestMethod]
    public void LegacyAfter014_Measure()
    {
        // F1: a conditional ref with a runtime bool lowers to ldelema, checking element type even when storing null.
        var cov = (object?[])Array.CreateInstance(typeof(string), 2);
        object? fallback = "ok";
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => AssignCondNull(cov, true, ref fallback));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => CoalesceCondNull(cov, true, ref fallback));
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => DeconCondNull(cov, true, ref fallback));

        // M3: boxing default(Nullable<T>) produces a null reference and passes the check.
        cov[0] = default(int?);
        cov[0] = default(Guid?);

        // F2: element conversions inside tuple-literal deconstructions run before list[0] = ... stores.
        var l1 = new System.Collections.Generic.List<int> { 10, 20 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => (l1[0], _) = (new ClearingInt(l1), 1));
        var l2 = new System.Collections.Generic.List<int> { 10, 20 };
        var sink = 0;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => (l2[0], sink) = (1, new ClearingInt(l2)));
        _ = sink;
        var l3 = new System.Collections.Generic.List<int> { 10, 20 };
        dynamic dyn3 = new ClearingInt(l3);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => (l3[0], _) = (dyn3, 1));

        // F3: nested/wrapped conversions (boxing, ??=, widening, += widening, nullable, base ref, BigInteger outer).
        var lo = new System.Collections.Generic.List<object?> { 1, 2 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => lo[0] = (int)new ClearingObj(lo));
        var lo2 = new System.Collections.Generic.List<object?> { null, 2 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => lo2[0] ??= (int)new ClearingObj(lo2));
        var lo3 = new System.Collections.Generic.List<object?> { 1, 2 };
        dynamic dynObj = new ClearingObj(lo3);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => lo3[0] = (int)dynObj);
        var ll = new System.Collections.Generic.List<long> { 1, 2 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ll[0] = new ClearingLong(ll));
        var ll2 = new System.Collections.Generic.List<long> { 1, 2 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ll2[0] += new ClearingLong(ll2));
        var ln = new System.Collections.Generic.List<int?> { 1, 2 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ln[0] = new ClearingNullable(ln));
        var ld = new System.Collections.Generic.List<BaseItem> { new(), new() };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ld[0] = new ClearingDerived(ld));
        var lb = new System.Collections.Generic.List<BigInteger> { 1, 2 };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => lb[0] = (int)new ClearingBig(lb));

        // F7: string += object invokes virtual object.ToString() before set_Item.
        var ls = new System.Collections.Generic.List<string> { "a", "b" };
        object clearText = new ClearingToString(ls);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ls[0] += clearText);

        // F4 & F5: ArraySegment<T> passes its address before the right side runs, and ^1 checks Count.
        var seg = new ArraySegment<int>([1, 2]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => seg[0] = ResetSegment(ref seg));
        var emptySeg = new ArraySegment<int>([]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = emptySeg[^1]);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => emptySeg[^1] = 1);
        var covSeg = new ArraySegment<object?>(cov);
        Assert.IsNull(covSeg[^1]);
        Assert.ThrowsExactly<ArrayTypeMismatchException>(() => covSeg[^1] = 1);

        // F6: all 24 generic Vector / Vector<T> rows throw NotSupportedException on decimal and succeed on int.
        var d0 = default(Vector<decimal>);
        var d1 = default(Vector<decimal>);
        var decBuf = new decimal[16];
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.Abs(d0));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.Clamp(d0, d0, d1));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.Count(d0, 0m));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.Dot(d0, d1));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.Sum(d0));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.ToScalar(d0));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0.Equals(d1));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0.Equals((object)d1));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 + d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 & d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 | d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 == d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 ^ d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 != d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 * d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 * 1m);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = 1m * d0);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = ~d0);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0 - d1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = -d0);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = +d0);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = d0.TryCopyTo(decBuf));
        Assert.ThrowsExactly<NotSupportedException>(() => Vector.StoreUnsafe(d0, ref decBuf[0]));
        Assert.ThrowsExactly<NotSupportedException>(() => Vector.StoreUnsafe(d0, ref decBuf[0], 0));

        var i0 = default(Vector<int>);
        var i1 = default(Vector<int>);
        Assert.AreEqual(0, Vector.Dot(i0 + i1, Vector.Abs(i0)));
        Assert.IsTrue(i0.TryCopyTo(new int[Vector<int>.Count]));

        // F7: += "a" + obj, = $"{obj}", and IFormattable interpolation clear the list before set_Item;
        // += on an IFormattable without ToString() override calls object.ToString() and leaves the list intact.
        var strNested = new System.Collections.Generic.List<string> { "a" };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => strNested[0] += "p" + new ClearingToString(strNested));
        var strAssign = new System.Collections.Generic.List<string> { "a" };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => strAssign[0] = "p" + new ClearingToString(strAssign));
        var strInterp = new System.Collections.Generic.List<string> { "a" };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => strInterp[0] = $"{new ClearingToString(strInterp)}");
        var strFmtInterp = new System.Collections.Generic.List<string> { "a" };
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => strFmtInterp[0] = $"{new ClearingFormattable(strFmtInterp)}");
        var strFmtConcat = new System.Collections.Generic.List<string> { "a" };
        strFmtConcat[0] += new ClearingFormattable(strFmtConcat);
        Assert.HasCount(1, strFmtConcat);

        // M2: NFloat default comparer orders identically under de-DE and sv-SE.
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var de = Math.Sign(System.Collections.Generic.Comparer<NFloat>.Default.Compare((NFloat)1.0, (NFloat)0.0));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            var sv = Math.Sign(System.Collections.Generic.Comparer<NFloat>.Default.Compare((NFloat)1.0, (NFloat)0.0));
            Assert.AreEqual(de, sv);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }

        return;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void AssignCondNull(object?[] arr, bool flag, ref object? other) => (flag ? ref arr[0] : ref other) = null;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void CoalesceCondNull(object?[] arr, bool flag, ref object? other) => (flag ? ref arr[0] : ref other) ??= null;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void DeconCondNull(object?[] arr, bool flag, ref object? other) => ((flag ? ref arr[0] : ref other), _) = (null, 1);

        static int ResetSegment(ref ArraySegment<int> target)
        {
            var previous = target.Count;
            target = default;
            return previous;
        }
    }

    private sealed class ClearingInt(System.Collections.Generic.List<int> list)
    {
        public static implicit operator int(ClearingInt value)
        {
            value._list.Clear();
            return 0;
        }

        private readonly System.Collections.Generic.List<int> _list = list;
    }

    private sealed class ClearingObj(System.Collections.Generic.List<object?> list)
    {
        public static implicit operator int(ClearingObj value)
        {
            value._list.Clear();
            return 0;
        }

        private readonly System.Collections.Generic.List<object?> _list = list;
    }

    private sealed class ClearingLong(System.Collections.Generic.List<long> list)
    {
        public static implicit operator int(ClearingLong value)
        {
            value._list.Clear();
            return 0;
        }

        private readonly System.Collections.Generic.List<long> _list = list;
    }

    private sealed class ClearingNullable(System.Collections.Generic.List<int?> list)
    {
        public static implicit operator int(ClearingNullable value)
        {
            value._list.Clear();
            return 0;
        }

        private readonly System.Collections.Generic.List<int?> _list = list;
    }

    private class BaseItem;

    private sealed class ClearingDerived(System.Collections.Generic.List<BaseItem> list)
    {
        public static implicit operator DerivedItem(ClearingDerived value)
        {
            value._list.Clear();
            return new DerivedItem();
        }

        private readonly System.Collections.Generic.List<BaseItem> _list = list;
    }

    private sealed class DerivedItem : BaseItem;

    private sealed class ClearingBig(System.Collections.Generic.List<BigInteger> list)
    {
        public static implicit operator int(ClearingBig value)
        {
            value._list.Clear();
            return 0;
        }

        private readonly System.Collections.Generic.List<BigInteger> _list = list;
    }

    private sealed class ClearingToString(System.Collections.Generic.List<string> list)
    {
        public override string ToString()
        {
            list.Clear();
            return "x";
        }
    }

    private sealed class ClearingFormattable(System.Collections.Generic.List<string> list) : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            list.Clear();
            return "x";
        }
    }

    /// <summary>
    ///     Measures the fractional and strict <c>decimal</c> boundary cases backing <c>PartialUseGuards</c>
    ///     (Vitals item <c>d466fb45</c>): <c>Math.Clamp</c> throws <see cref="ArgumentException" /> for values inside
    ///     <c>(-0.5m, 0m)</c> and <c>(0m, 1m)</c>, and <c>Convert.ToByte(decimal)</c> accepts <c>-0.5m</c> (banker's
    ///     rounding to <c>0</c>) while throwing <see cref="OverflowException" /> at <c>-0.6m</c> and <c>255.5m</c>.
    /// </summary>
    [TestMethod]
    public void DecimalBounds_Measure()
    {
        Assert.ThrowsExactly<ArgumentException>(() => _ = Math.Clamp(1m, 0m, -0.4m));
        Assert.ThrowsExactly<ArgumentException>(() => _ = Math.Clamp(1m, 0m, -0.5m));
        Assert.ThrowsExactly<ArgumentException>(() => _ = Math.Clamp(1m, 1m, 0.5m));
        Assert.ThrowsExactly<ArgumentException>(() => _ = Math.Clamp(1m, 2m, 0.5m));
        Assert.ThrowsExactly<ArgumentException>(() => _ = decimal.Clamp(1m, 0m, -0.4m));
        Assert.AreEqual(0.5m, Math.Clamp(1m, 0m, 0.5m));

        Assert.AreEqual((byte)0, Convert.ToByte(-0.5m));
        Assert.AreEqual((byte)255, Convert.ToByte(255.4m));
        Assert.ThrowsExactly<OverflowException>(() => _ = Convert.ToByte(-0.6m));
        Assert.ThrowsExactly<OverflowException>(() => _ = Convert.ToByte(255.5m));
        Assert.ThrowsExactly<OverflowException>(() => _ = Convert.ToByte(255.9m));
    }

    /// <summary>
    ///     <c>UriParser.Register</c> writes the parser it receives as well as the process-wide registry, so its row is
    ///     <c>effect(uriParser),effect(global)</c>: a second <c>Register</c> of the same instance throws
    ///     <see cref="InvalidOperationException" /> naming the scheme the first call gave it (measured 2026-12-05 with SDK
    ///     11.0.100; read by reflection the same day, the parser's <c>_scheme</c>, <c>_port</c> and flags changed).
    /// </summary>
    [TestMethod]
    public void UriParserRegister_Measure()
    {
        var parser = new GenericUriParser(GenericUriParserOptions.Default);
        UriParser.Register(parser, "fprog-measure-a", 81);
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => UriParser.Register(parser, "fprog-measure-b", 82));
        Assert.Contains("fprog-measure-a", error.Message);
    }

    /// <summary>
    ///     Measures the 94 generic <c>Vector</c> / <c>Vector&lt;T&gt;</c> members surfaced by candidate signal 6
    ///     (docs/model/purity.md, "The member table"): every one throws <see cref="NotSupportedException" /> on
    ///     unsupported element types, <c>CreateHarmonicSequence</c> also throws <see cref="DivideByZeroException" /> on
    ///     integral zero lane denominators (succeeding on <c>float</c>/<c>double</c>), the 80 lane and shift members and 3
    ///     other sequence factories succeed on <c>float</c>, with spot checks on <c>int</c> and <c>double</c>, and <c>Vector&lt;T&gt;.IsSupported</c> never throws.
    /// </summary>
    [TestMethod]
    public void VectorSignal6Candidates_Measure()
    {
        Assert.IsFalse(Vector<decimal>.IsSupported);
        Assert.IsFalse(Vector<char>.IsSupported);
        Assert.IsFalse(Vector<Half>.IsSupported);
        Assert.IsFalse(Vector<bool>.IsSupported);
        Assert.IsFalse(Vector<Int128>.IsSupported);

        // CreateHarmonicSequence throws DivideByZeroException on integral zero denominators (including byte wrap-around)
        // and never throws on float or double.
        Assert.ThrowsExactly<DivideByZeroException>(() => _ = Vector.CreateHarmonicSequence(0, 1));
        Assert.ThrowsExactly<DivideByZeroException>(() => _ = Vector.CreateHarmonicSequence(1, -1));
        Assert.ThrowsExactly<DivideByZeroException>(() => _ = Vector.CreateHarmonicSequence((byte)255, (byte)1));
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector.CreateHarmonicSequence(1m, 1m));
        Assert.IsTrue(float.IsPositiveInfinity(Vector.CreateHarmonicSequence(0f, 0f)[0]));
        Assert.IsTrue(float.IsNaN(Vector.CreateHarmonicSequence(float.NaN, 0f)[0]));
        Assert.IsTrue(double.IsPositiveInfinity(Vector.CreateHarmonicSequence(0d, 0d)[0]));

        // C# 14 extension static properties throw NotSupportedException on constrained unsupported types (Half/decimal).
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<Half>.E);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<decimal>.E);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<Half>.Epsilon);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<Half>.NaN);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<Half>.NegativeInfinity);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<decimal>.NegativeOne);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<Half>.NegativeZero);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<decimal>.Pi);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<Half>.PositiveInfinity);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<decimal>.SignSequence);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = Vector<decimal>.Tau);
        Assert.AreEqual(float.E, Vector<float>.E[0]);
        Assert.AreEqual(-1, Vector<int>.NegativeOne[0]);
        Assert.AreEqual(1, Vector<int>.SignSequence[0]);

        // Shift operators on Vector<T> throw NotSupportedException on unsupported types and succeed even on float/double.
        var dec = default(Vector<decimal>);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = dec << 1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = dec >> 1);
        Assert.ThrowsExactly<NotSupportedException>(() => _ = dec >>> 1);
        _ = new Vector<float>(1f) << 1;
        _ = new Vector<double>(1d) >> 1;
        _ = new Vector<int>(-1) >>> 1;

        // Edge cases on SquareRoot and sequence factories do not throw on supported types.
        _ = Vector.SquareRoot(new Vector<int>(int.MinValue));
        _ = Vector.SquareRoot(new Vector<float>(-1f));
        _ = Vector.CreateSequence(int.MaxValue, 1);
        _ = Vector.CreateAlternatingSequence(1, -1);
        _ = Vector.CreateGeometricSequence(int.MaxValue, int.MaxValue);

        // Sweep every single-type-parameter public static method on Vector returning or accepting Vector<T>
        // (excluding pointer/span/byref and index/division members tested elsewhere) on both Half/decimal and float.
        var checkedCount = 0;
        var unsupportedTypes = new[] { typeof(decimal), typeof(Half) };
        foreach (var method in typeof(Vector).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
        {
            if (!method.IsGenericMethodDefinition || method.GetGenericArguments().Length != 1)
                continue;

            var parameters = method.GetParameters();
            var touchesVector = IsGenericVector(method.ReturnType);
            var skip = false;
            foreach (var parameter in parameters)
            {
                if (parameter.ParameterType.IsPointer || parameter.ParameterType.IsByRef || parameter.ParameterType.Name.Contains("Span", StringComparison.Ordinal))
                    skip = true;
                if (IsGenericVector(parameter.ParameterType))
                    touchesVector = true;
            }

            if (skip || !touchesVector || method.Name is "GetElement" or "WithElement" or "Divide" or "CreateHarmonicSequence")
                continue;

            var threwOnUnsupported = false;
            foreach (var bad in unsupportedTypes)
            {
                System.Reflection.MethodInfo bound;
                try
                {
                    bound = method.MakeGenericMethod(bad);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                var callArgs = MakeDefaults(bound, bad);
                var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => bound.Invoke(null, callArgs));
                Assert.IsInstanceOfType<NotSupportedException>(thrown.InnerException, $"{method.Name}<{bad.Name}>");
                threwOnUnsupported = true;
            }

            Assert.IsTrue(threwOnUnsupported, $"{method.Name} matched no unsupported probe type");

            var good = method.MakeGenericMethod(typeof(float));
            good.Invoke(null, MakeDefaults(good, typeof(float)));
            checkedCount++;
        }

        Assert.IsGreaterThanOrEqualTo(90, checkedCount);
        return;

        static bool IsGenericVector(Type type) =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Vector<>);

        static object[] MakeDefaults(System.Reflection.MethodInfo method, Type elem)
        {
            var parameters = method.GetParameters();
            var values = new object[parameters.Length];
            for (var i = 0; i < parameters.Length; i++)
                values[i] = parameters[i].ParameterType == elem
                    ? Activator.CreateInstance(elem)!
                    : Activator.CreateInstance(parameters[i].ParameterType)!;
            return values;
        }
    }

    /// <summary>
    ///     Runtime facts behind the 2026-12-08 numeric-boundary sweep corrections on SDK 11.0.100:
    ///     <see cref="TimeSpan.Divide(double)" /> and <c>TimeSpan / double</c> throw <see cref="ArgumentException" /> on
    ///     <see cref="double.NaN" /> (even though <c>NaN != 0</c>) and <see cref="OverflowException" /> on <c>0.0</c>, while
    ///     non-zero finite/infinite divisors on <see cref="TimeSpan.Zero" /> return; <see cref="DateTimeOffset.FromFileTime" />
    ///     applies the local UTC offset and throws <see cref="ArgumentException" /> at <c>2650467743999999999</c> whenever
    ///     the local offset at <see cref="DateTime.MaxValue" /> is positive, while <see cref="DateTime.FromFileTimeUtc" />
    ///     succeeds in every time zone.
    /// </summary>
    [TestMethod]
    public void BoundarySweepFindings_Measure()
    {
        Assert.ThrowsExactly<ArgumentException>(() => TimeSpan.Zero.Divide(double.NaN));
        Assert.ThrowsExactly<ArgumentException>(() => _ = TimeSpan.Zero / double.NaN);
        Assert.ThrowsExactly<OverflowException>(() => TimeSpan.Zero.Divide(0.0));
        Assert.ThrowsExactly<OverflowException>(() => _ = TimeSpan.Zero / 0.0);
        Assert.AreEqual(TimeSpan.Zero, TimeSpan.Zero.Divide(double.BitIncrement(0.0)));
        Assert.AreEqual(TimeSpan.Zero, TimeSpan.Zero.Divide(double.BitDecrement(0.0)));
        Assert.AreEqual(TimeSpan.Zero, TimeSpan.Zero / double.PositiveInfinity);

        const long maxFileTime = 2650467743999999999L;
        Assert.AreEqual(DateTime.MaxValue, DateTime.FromFileTimeUtc(maxFileTime));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => DateTime.FromFileTimeUtc(maxFileTime + 1));

        // In any positive-UTC-offset time zone, DateTimeOffset.FromFileTime(maxFileTime) overflows DateTime.MaxValue.
        if (TimeZoneInfo.Local.GetUtcOffset(DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)) > TimeSpan.Zero)
            Assert.ThrowsExactly<ArgumentException>(() => DateTimeOffset.FromFileTime(maxFileTime));
        else
            _ = DateTimeOffset.FromFileTime(maxFileTime);
    }
}
