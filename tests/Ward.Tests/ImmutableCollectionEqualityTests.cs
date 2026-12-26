using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>
/// WD6001 and WD6002: System.Collections.Immutable types compare references rather than elements in
/// direct comparisons and in compiler-synthesized record equality; each rule's fix compiles and clears it.
/// </summary>
[TestClass]
public sealed class ImmutableCollectionEqualityTests(TestContext testContext) {
    private static readonly Dictionary<string, (string Source, string OperatorName, string ExpectedHint)> s_comparisonCases = new(StringComparer.Ordinal) {
        ["ImmutableArrayEqualsOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["ImmutableArrayNotEqualsOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Diff(ImmutableArray<int> a, ImmutableArray<int> b) => a != b; }
            """, "!=", "compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["ImmutableArrayEqualsMethod"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["ImmutableArrayObjectEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) => object.Equals(a, b); }
            """, "object.Equals", "compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["ImmutableArrayDefaultComparer"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) => EqualityComparer<ImmutableArray<int>>.Default.Equals(a, b); }
            """, "EqualityComparer<T>.Default.Equals", "compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["ImmutableArrayViaIEquatable"] = ("""
            using System;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) => ((IEquatable<ImmutableArray<int>>)a).Equals(b); }
            """, "Equals", "compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["NullableImmutableArrayOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int>? a, ImmutableArray<int> b) => a == b; }
            """, "==", "unwrap the nullable array and compare elements with SequenceEqual (or AsSpan().SequenceEqual)"),
        ["NullableImmutableArrayEqualsList"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int>? a, List<int> b) => a.Equals(b); }
            """, "Equals", "unwrap the nullable array and compare elements with SequenceEqual"),
        ["ImmutableArrayEqualsList"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, List<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["ImmutableArrayCovariantEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<object> a, ImmutableArray<string> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["ImmutableArrayAgainstCustomEnumerableStruct"] = ("""
            using System.Collections;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public readonly struct Seq : IEnumerable<int> {
                public Seq() { }
                public IEnumerator<int> GetEnumerator() { yield return 1; }
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }
            public static class Check { public static bool Same(ImmutableArray<int> a) => a.Equals(new Seq()); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["ImmutableListEqualsOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, ImmutableList<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ImmutableListNotEqualsOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Diff(ImmutableList<int> a, ImmutableList<int> b) => a != b; }
            """, "!=", "compare elements with SequenceEqual"),
        ["ImmutableListEqualsMethod"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, ImmutableList<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["ImmutableListObjectEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, ImmutableList<int> b) => object.Equals(a, b); }
            """, "object.Equals", "compare elements with SequenceEqual"),
        ["ImmutableListDefaultComparer"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, ImmutableList<int> b) => EqualityComparer<ImmutableList<int>>.Default.Equals(a, b); }
            """, "EqualityComparer<T>.Default.Equals", "compare elements with SequenceEqual"),
        ["ParenthesizedAndCastDefaultComparer"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check {
                public static bool Same(ImmutableList<int> a, ImmutableList<int> b) =>
                    ((IEqualityComparer<ImmutableList<int>>)(EqualityComparer<ImmutableList<int>>.Default)).Equals(a, b);
            }
            """, "EqualityComparer<T>.Default.Equals", "compare elements with SequenceEqual"),
        ["IImmutableListOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IImmutableList<int> a, IImmutableList<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ImmutableListAgainstReadOnlyList"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, IReadOnlyList<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ReadOnlyListAgainstImmutableListOnRight"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IReadOnlyList<int> a, ImmutableList<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ImmutableListEqualsList"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, List<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["CovariantImmutableListEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<object> a, ImmutableList<string> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["CovariantImmutableListReversed"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<string> a, ImmutableList<object> b) => a.Equals(b); }
            """, "Equals", "compare elements with SequenceEqual"),
        ["CovariantReadOnlyListAgainstIImmutableList"] = ("""
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IImmutableList<object> a, IReadOnlyList<string> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ImmutableQueueOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableQueue<int> a, ImmutableQueue<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["IImmutableQueueOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IImmutableQueue<int> a, IImmutableQueue<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ImmutableStackOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableStack<int> a, ImmutableStack<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["IImmutableStackOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IImmutableStack<int> a, IImmutableStack<int> b) => a == b; }
            """, "==", "compare elements with SequenceEqual"),
        ["ImmutableHashSetOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableHashSet<int> a, ImmutableHashSet<int> b) => a == b; }
            """, "==", "compare elements with SetEquals"),
        ["ImmutableSortedSetEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableSortedSet<int> a, ImmutableSortedSet<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SetEquals"),
        ["IImmutableSetOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IImmutableSet<int> a, IImmutableSet<int> b) => a == b; }
            """, "==", "compare elements with SetEquals"),
        ["ListEqualsHashSetRecommendsSetEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, ImmutableHashSet<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SetEquals"),
        ["HashSetEqualsListRecommendsSetEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableHashSet<int> a, ImmutableList<int> b) => a.Equals(b); }
            """, "Equals", "compare elements with SetEquals"),
        ["ImmutableDictionaryOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableDictionary<string, int> a, ImmutableDictionary<string, int> b) => a == b; }
            """, "==", "compare Count and each key-value entry"),
        ["ImmutableSortedDictionaryEquals"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableSortedDictionary<string, int> a, ImmutableSortedDictionary<string, int> b) => a.Equals(b); }
            """, "Equals", "compare Count and each key-value entry"),
        ["IImmutableDictionaryOp"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(IImmutableDictionary<string, int> a, IImmutableDictionary<string, int> b) => a == b; }
            """, "==", "compare Count and each key-value entry"),
        ["ParenthesizedOperands"] = ("""
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, ImmutableList<int> b) => (a) == (b); }
            """, "==", "compare elements with SequenceEqual"),
    };

    [TestMethod]
    [DataRow("ImmutableArrayEqualsOp")]
    [DataRow("ImmutableArrayNotEqualsOp")]
    [DataRow("ImmutableArrayEqualsMethod")]
    [DataRow("ImmutableArrayObjectEquals")]
    [DataRow("ImmutableArrayDefaultComparer")]
    [DataRow("ImmutableArrayViaIEquatable")]
    [DataRow("NullableImmutableArrayOp")]
    [DataRow("NullableImmutableArrayEqualsList")]
    [DataRow("ImmutableArrayEqualsList")]
    [DataRow("ImmutableArrayCovariantEquals")]
    [DataRow("ImmutableArrayAgainstCustomEnumerableStruct")]
    [DataRow("ImmutableListEqualsOp")]
    [DataRow("ImmutableListNotEqualsOp")]
    [DataRow("ImmutableListEqualsMethod")]
    [DataRow("ImmutableListObjectEquals")]
    [DataRow("ImmutableListDefaultComparer")]
    [DataRow("ParenthesizedAndCastDefaultComparer")]
    [DataRow("IImmutableListOp")]
    [DataRow("ImmutableListAgainstReadOnlyList")]
    [DataRow("ReadOnlyListAgainstImmutableListOnRight")]
    [DataRow("ImmutableListEqualsList")]
    [DataRow("CovariantImmutableListEquals")]
    [DataRow("CovariantImmutableListReversed")]
    [DataRow("CovariantReadOnlyListAgainstIImmutableList")]
    [DataRow("ImmutableQueueOp")]
    [DataRow("IImmutableQueueOp")]
    [DataRow("ImmutableStackOp")]
    [DataRow("IImmutableStackOp")]
    [DataRow("ImmutableHashSetOp")]
    [DataRow("ImmutableSortedSetEquals")]
    [DataRow("IImmutableSetOp")]
    [DataRow("ListEqualsHashSetRecommendsSetEquals")]
    [DataRow("HashSetEqualsListRecommendsSetEquals")]
    [DataRow("ImmutableDictionaryOp")]
    [DataRow("ImmutableSortedDictionaryEquals")]
    [DataRow("IImmutableDictionaryOp")]
    [DataRow("ParenthesizedOperands")]
    public async Task ReportsDirectImmutableCollectionReferenceEquality(string name) {
        var (source, op, hint) = s_comparisonCases[name];

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        var finding = Assert.ContainsSingle(findings.Only("WD6001"), string.Join('\n', findings));
        var message = finding.GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains($"'{op}'", message);
        Assert.Contains(hint, message);
    }

    private static readonly Dictionary<string, string> s_silentComparisons = new(StringComparer.Ordinal) {
        ["ListNullCheck"] = """
            using System.Collections.Immutable;
            public static class Check { public static bool IsNull(ImmutableList<int>? a) => a == null || a != null || object.Equals(a, null); }
            """,
        ["ArrayDefaultCheck"] = """
            using System.Collections.Immutable;
            public static class Check {
                public static bool IsDef(ImmutableArray<int> a) =>
                    a == default || a != default || a.Equals(default) || a == new ImmutableArray<int>() || a == (ImmutableArray<int>)default;
            }
            """,
        ["NullableArrayExplicitNullAndDefaultCasts"] = """
            using System.Collections.Immutable;
            public static class Check {
                public static bool Empty(ImmutableArray<int>? a) =>
                    a == null || a == default || a == (ImmutableArray<int>?)null || a == (ImmutableArray<int>?)default;
            }
            """,
        ["ReferenceEquals"] = """
            using System.Collections.Immutable;
            public static class Check { public static bool SameRef(ImmutableList<int> a, ImmutableList<int> b) => ReferenceEquals(a, b); }
            """,
        ["StructuralEquatable"] = """
            using System.Collections;
            using System.Collections.Immutable;
            public static class Check {
                public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) =>
                    ((IStructuralEquatable)a).Equals(b, StructuralComparisons.StructuralEqualityComparer);
            }
            """,
        ["CustomEqualityComparer"] = """
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check {
                public static bool Same(IEqualityComparer<ImmutableList<int>> comparer, ImmutableList<int> a, ImmutableList<int> b) => comparer.Equals(a, b);
            }
            """,
        ["ValueEquatableWrapperWithImplicitConversionAndCustomEquals"] = """
            using System;
            using System.Collections;
            using System.Collections.Generic;
            using System.Collections.Immutable;

            public readonly struct EquatableArray<T>(ImmutableArray<T> array) : IEquatable<EquatableArray<T>>, IEnumerable<T>
                where T : IEquatable<T> {
                private readonly ImmutableArray<T> _array = array;
                public bool Equals(EquatableArray<T> other) => _array.AsSpan().SequenceEqual(other._array.AsSpan());
                public bool Equals(ImmutableArray<T> other) => _array.AsSpan().SequenceEqual(other.AsSpan());
                public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);
                public override int GetHashCode() => _array.IsDefault ? 0 : _array.Length;
                public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);
                public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);
                public static implicit operator EquatableArray<T>(ImmutableArray<T> array) => new(array);
                public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_array).GetEnumerator();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            public static class Check {
                public static bool Same(EquatableArray<int> wrapped, ImmutableArray<int> raw1, ImmutableArray<int> raw2) =>
                    wrapped == raw1 && wrapped.Equals(raw1) && EqualityComparer<EquatableArray<int>>.Default.Equals(raw1, raw2);
            }
            """,
        ["DictionaryAgainstSequenceOfKeyValuePairs"] = """
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public static class Check {
                public static bool Same(ImmutableDictionary<string, int> dict, ImmutableList<KeyValuePair<string, int>> pairs) => dict.Equals(pairs);
            }
            """,
        ["SequenceEqualAndSetEquals"] = """
            using System;
            using System.Collections.Immutable;
            using System.Linq;
            public static class Check {
                public static bool Same(ImmutableArray<int> a1, ImmutableArray<int> a2, ImmutableList<int> l1, ImmutableList<int> l2, ImmutableHashSet<int> s1, ImmutableHashSet<int> s2) =>
                    a1.AsSpan().SequenceEqual(a2.AsSpan()) && l1.SequenceEqual(l2) && s1.SetEquals(s2);
            }
            """,
        ["ListPattern"] = """
            using System.Collections.Immutable;
            public static class Check { public static bool Match(ImmutableArray<int> a) => a is [1, 2]; }
            """,
        ["UntypedObjectComparison"] = """
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<int> a, object b) => a == b || a.Equals(b); }
            """,
        ["IncompatibleElementTypes"] = """
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableArray<int> a, ImmutableArray<string> b) => a.Equals(b); }
            """,
        ["NonCovariantValueTypeBoxing"] = """
            using System.Collections.Immutable;
            public static class Check { public static bool Same(ImmutableList<object> a, ImmutableList<int> b) => a.Equals(b); }
            """,
        ["MutableListAndArray"] = """
            using System.Collections.Generic;
            public static class Check { public static bool Same(List<int> l1, List<int> l2, int[] a1, int[] a2) => l1 == l2 || a1 == a2; }
            """,
    };

    [TestMethod]
    [DataRow("ListNullCheck")]
    [DataRow("ArrayDefaultCheck")]
    [DataRow("NullableArrayExplicitNullAndDefaultCasts")]
    [DataRow("ReferenceEquals")]
    [DataRow("StructuralEquatable")]
    [DataRow("CustomEqualityComparer")]
    [DataRow("ValueEquatableWrapperWithImplicitConversionAndCustomEquals")]
    [DataRow("DictionaryAgainstSequenceOfKeyValuePairs")]
    [DataRow("SequenceEqualAndSetEquals")]
    [DataRow("ListPattern")]
    [DataRow("UntypedObjectComparison")]
    [DataRow("IncompatibleElementTypes")]
    [DataRow("NonCovariantValueTypeBoxing")]
    [DataRow("MutableListAndArray")]
    public async Task SilentOnNonDefectComparisons(string name) {
        var findings = await Compiler.FindingsAsync(s_silentComparisons[name], testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD6001"), string.Join('\n', findings));
    }

    [TestMethod]
    public async Task DirectComparisonFixesCompileAndClearWD6001() {
        const string bad = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            using System.Linq;

            public static class Check {
                public static bool ArrayEq(ImmutableArray<int> a, ImmutableArray<int> b) => a == b;
                public static bool NullableArrayEq(ImmutableArray<int>? a, ImmutableArray<int> b) => a == b;
                public static bool ListEq(ImmutableList<int> a, ImmutableList<int> b) => a.Equals(b);
                public static bool SetEq(ImmutableHashSet<int> a, ImmutableHashSet<int> b) => a == b;
                public static bool DictEq(ImmutableDictionary<string, int> a, ImmutableDictionary<string, int> b) => a == b;
            }
            """;
        var initial = (await Compiler.FindingsAsync(bad, testContext.CancellationToken)).Only("WD6001");
        Assert.HasCount(5, initial);

        string[] replacements = [
            "a.AsSpan().SequenceEqual(b.AsSpan())",
            "a is { } left && left.AsSpan().SequenceEqual(b.AsSpan())",
            "a.SequenceEqual(b)",
            "a.SetEquals(b)",
            "a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && EqualityComparer<int>.Default.Equals(kv.Value, v))",
        ];
        var fixedSource = Compiler.Edit(bad, initial.Select((finding, i) => new TextChange(finding.Location.SourceSpan, replacements[i])));
        var left = await Compiler.FindingsAsync(fixedSource, testContext.CancellationToken);

        Assert.IsEmpty(left.Only("WD6001"), fixedSource);
    }

    private static readonly Dictionary<string, (string Source, string RecordName, string MemberName)> s_recordCases = new(StringComparer.Ordinal) {
        ["PublicSealedRecordImmutableArray"] = ("""
            using System.Collections.Immutable;
            public sealed record Order(string Id, ImmutableArray<string> Tags);
            """, "Order", "Tags"),
        ["PublicSealedRecordImmutableList"] = ("""
            using System.Collections.Immutable;
            public sealed record Cart(string Id, ImmutableList<int> Items);
            """, "Cart", "Items"),
        ["PrivateRecordUsedForReadAndCompare"] = ("""
            using System.Collections.Immutable;
            public static class Host {
                private sealed record Snapshot(ImmutableArray<int> Values);
                public static bool Same(ImmutableArray<int> a, ImmutableArray<int> b) {
                    var left = new Snapshot(a);
                    var right = new Snapshot(b);
                    return left == right && left.Values.Length > 0;
                }
            }
            """, "Snapshot", "Values"),
        ["InternalRecordImmutableList"] = ("""
            using System.Collections.Immutable;
            internal sealed record Batch(ImmutableList<string> Names);
            """, "Batch", "Names"),
        ["NonSealedRecord"] = ("""
            using System.Collections.Immutable;
            public record Base(ImmutableArray<int> Values);
            """, "Base", "Values"),
        ["RecordStruct"] = ("""
            using System.Collections.Immutable;
            public readonly record struct Token(ImmutableArray<byte> Bytes);
            """, "Token", "Bytes"),
        ["GenericRecord"] = ("""
            using System.Collections.Immutable;
            public sealed record Box<T>(ImmutableArray<T> Items);
            """, "Box", "Items"),
        ["NullableImmutableArray"] = ("""
            using System.Collections.Immutable;
            public sealed record Optional(ImmutableArray<int>? Values);
            """, "Optional", "Values"),
        ["AutoProperty"] = ("""
            using System.Collections.Immutable;
            public sealed record Filter { public ImmutableHashSet<string> Allowed { get; init; } = []; }
            """, "Filter", "Allowed"),
        ["FieldBackedProperty"] = ("""
            using System.Collections.Immutable;
            public sealed record Filter {
                public ImmutableList<string> Allowed { get => field; init => field = value; } = [];
            }
            """, "Filter", "Allowed"),
        ["ExplicitPrivateField"] = ("""
            using System.Collections.Immutable;
            public sealed record Bag {
                private readonly ImmutableDictionary<string, int> _counts;
                public Bag(ImmutableDictionary<string, int> counts) => _counts = counts;
                public int Total => _counts.Count;
            }
            """, "Bag", "_counts"),
        ["DerivedRecordAddsCollection"] = ("""
            using System.Collections.Immutable;
            public record Base(string Name);
            public sealed record Derived(string Name, ImmutableSortedSet<int> Codes) : Base(Name);
            """, "Derived", "Codes"),
        ["ImmutableInterfaces"] = ("""
            using System.Collections.Immutable;
            public sealed record Contract(IImmutableDictionary<string, string> Headers);
            """, "Contract", "Headers"),
        ["RecordStructInParameterEqualsDoesNotReplaceSynthesizedEquals"] = ("""
            using System.Collections.Immutable;
            public readonly record struct Token(ImmutableArray<byte> Bytes) {
                public bool Equals(in Token other) => Bytes.Length == other.Bytes.Length;
            }
            """, "Token", "Bytes"),
        ["GenericEqualsMethodDoesNotReplaceSynthesizedEquals"] = ("""
            using System.Collections.Immutable;
            public sealed record Order(ImmutableArray<string> Tags) {
                public bool Equals<T>(Order? other) => other is not null && Tags.Length == other.Tags.Length;
            }
            """, "Order", "Tags"),
    };

    [TestMethod]
    [DataRow("PublicSealedRecordImmutableArray")]
    [DataRow("PublicSealedRecordImmutableList")]
    [DataRow("PrivateRecordUsedForReadAndCompare")]
    [DataRow("InternalRecordImmutableList")]
    [DataRow("NonSealedRecord")]
    [DataRow("RecordStruct")]
    [DataRow("GenericRecord")]
    [DataRow("NullableImmutableArray")]
    [DataRow("AutoProperty")]
    [DataRow("FieldBackedProperty")]
    [DataRow("ExplicitPrivateField")]
    [DataRow("DerivedRecordAddsCollection")]
    [DataRow("ImmutableInterfaces")]
    [DataRow("RecordStructInParameterEqualsDoesNotReplaceSynthesizedEquals")]
    [DataRow("GenericEqualsMethodDoesNotReplaceSynthesizedEquals")]
    public async Task ReportsRecordWithImmutableCollectionMember(string name) {
        var (source, recordName, memberName) = s_recordCases[name];

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        var finding = Assert.ContainsSingle(findings.Only("WD6002"), string.Join('\n', findings));
        var message = finding.GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains($"Record '{recordName}' compares '{memberName}'", message);
    }

    [TestMethod]
    public async Task ReportsEachImmutableCollectionMemberOnARecord() {
        const string source = """
            using System.Collections.Immutable;
            public sealed record Invoice(ImmutableArray<int> Lines, ImmutableList<string> Notes);
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD6002");

        Assert.HasCount(2, findings);
        Assert.Contains("Lines", findings[0].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Notes", findings[1].GetMessage(CultureInfo.InvariantCulture));
    }

    private static readonly Dictionary<string, string> s_silentRecords = new(StringComparer.Ordinal) {
        ["SealedRecordWithEqualsAndGetHashCode"] = """
            using System;
            using System.Collections.Immutable;
            public sealed record Order(string Id, ImmutableArray<string> Tags) {
                public bool Equals(Order? other) => other is not null && Id == other.Id && Tags.AsSpan().SequenceEqual(other.Tags.AsSpan());
                public override int GetHashCode() {
                    var hash = new HashCode();
                    hash.Add(Id);
                    foreach (var tag in Tags.AsSpan()) { hash.Add(tag); }
                    return hash.ToHashCode();
                }
            }
            """,
        ["NonSealedAndDerivedRecordWithEqualityContract"] = """
            using System;
            using System.Collections.Immutable;
            using System.Linq;
            public record BaseOrder(string Id, ImmutableList<string> Tags) {
                public virtual bool Equals(BaseOrder? other) =>
                    other is not null && EqualityContract == other.EqualityContract && Id == other.Id && Tags.SequenceEqual(other.Tags);
                public override int GetHashCode() {
                    var hash = new HashCode();
                    hash.Add(EqualityContract);
                    hash.Add(Id);
                    foreach (var tag in Tags) { hash.Add(tag); }
                    return hash.ToHashCode();
                }
            }
            public sealed record LabeledOrder(string Id, ImmutableList<string> Tags, ImmutableHashSet<string> Labels) : BaseOrder(Id, Tags) {
                public bool Equals(LabeledOrder? other) =>
                    other is not null && base.Equals(other) && Labels.SetEquals(other.Labels);
                public override int GetHashCode() {
                    var hash = new HashCode();
                    hash.Add(base.GetHashCode());
                    foreach (var label in Labels.OrderBy(static x => x, StringComparer.Ordinal)) { hash.Add(label); }
                    return hash.ToHashCode();
                }
            }
            """,
        ["RecordStructWithEquals"] = """
            using System;
            using System.Collections.Immutable;
            public readonly record struct Token(ImmutableArray<byte> Bytes) {
                public bool Equals(Token other) => Bytes.AsSpan().SequenceEqual(other.Bytes.AsSpan());
                public override int GetHashCode() {
                    var hash = new HashCode();
                    foreach (var b in Bytes.AsSpan()) { hash.Add(b); }
                    return hash.ToHashCode();
                }
            }
            """,
        ["GenericRecordWithEquals"] = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;
            public sealed record Box<T>(ImmutableArray<T> Items) {
                public bool Equals(Box<T>? other) => other is not null && Items.AsSpan().SequenceEqual(other.Items.AsSpan(), EqualityComparer<T>.Default);
                public override int GetHashCode() {
                    var hash = new HashCode();
                    foreach (var item in Items.AsSpan()) { hash.Add(item); }
                    return hash.ToHashCode();
                }
            }
            """,
        ["PartialRecordWithEqualsInSecondPart"] = """
            using System;
            using System.Collections.Immutable;
            public sealed partial record Order(ImmutableArray<int> Lines);
            public sealed partial record Order {
                public bool Equals(Order? other) => other is not null && Lines.AsSpan().SequenceEqual(other.Lines.AsSpan());
                public override int GetHashCode() => Lines.Length;
            }
            """,
        ["DerivedRecordForwardingToBaseWithEquals"] = """
            using System;
            using System.Collections.Immutable;
            public record Base(ImmutableArray<int> Items) {
                public virtual bool Equals(Base? other) =>
                    other is not null && EqualityContract == other.EqualityContract && Items.AsSpan().SequenceEqual(other.Items.AsSpan());
                public override int GetHashCode() => Items.Length;
            }
            public sealed record Derived(ImmutableArray<int> Items, int Extra) : Base(Items);
            """,
        ["ComputedPropertyAndStaticMembers"] = """
            using System.Collections.Immutable;
            public sealed record Query(int Count) {
                public static readonly ImmutableArray<int> EmptyField = [];
                public static ImmutableList<int> EmptyProp => [];
                public ImmutableArray<int> Computed => [Count];
            }
            """,
        ["NonRecordClassAndStruct"] = """
            using System.Collections.Immutable;
            public sealed class Holder(ImmutableArray<int> items, ImmutableList<string> names) {
                public ImmutableArray<int> Items { get; } = items;
                public ImmutableList<string> Names { get; } = names;
            }
            public readonly struct ValueHolder(ImmutableArray<int> items) {
                public ImmutableArray<int> Items { get; } = items;
            }
            """,
        ["NonImmutableCollectionsInRecord"] = """
            using System.Collections.Generic;
            public sealed record Dto(string[] Tags, IReadOnlyList<int> Numbers);
            """,
    };

    [TestMethod]
    [DataRow("SealedRecordWithEqualsAndGetHashCode")]
    [DataRow("NonSealedAndDerivedRecordWithEqualityContract")]
    [DataRow("RecordStructWithEquals")]
    [DataRow("GenericRecordWithEquals")]
    [DataRow("PartialRecordWithEqualsInSecondPart")]
    [DataRow("DerivedRecordForwardingToBaseWithEquals")]
    [DataRow("ComputedPropertyAndStaticMembers")]
    [DataRow("NonRecordClassAndStruct")]
    [DataRow("NonImmutableCollectionsInRecord")]
    public async Task SilentWhenRecordDefinesEqualsOrIsNotAffected(string name) {
        var compilation = Compiler.Compile(s_silentRecords[name]);
        var compilerDiagnostics = compilation.GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .ToList();
        Assert.IsEmpty(compilerDiagnostics, string.Join('\n', compilerDiagnostics));

        var diagnostics = await compilation.WithAnalyzers(Compiler.Analyzers).GetAnalyzerDiagnosticsAsync(testContext.CancellationToken);
        Assert.IsEmpty(diagnostics.Where(static diagnostic => diagnostic.Id is "AD0001" or "WD6001" or "WD6002"), string.Join('\n', diagnostics));
    }

    [TestMethod]
    public async Task ExplicitUpcasts_GenericConstraints_SetCovariance_ValueTuple_AndExplicitInterfaceEquals() {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;

            public static class DeepCases {
                public static bool CastObjMethod(ImmutableList<int> a, ImmutableList<int> b) => a.Equals((object)b);
                public static bool CastObjOp(ImmutableList<int> a, ImmutableList<int> b) => a == (object)b;
                public static bool CastObjReceiver(ImmutableList<int> a, ImmutableList<int> b) => ((object)a).Equals(b);
                public static bool CastValueType(ImmutableArray<int> a, ImmutableArray<int> b) => ((ValueType)a).Equals(b);
                public static bool NarrowCast(object o, ImmutableList<int> b) => ((ImmutableList<int>)o) == b;
                public static bool AsCast(object o, ImmutableList<int> b) => (o as ImmutableList<int>) == b;

                public static bool GenericOp<T>(T a, T b) where T : class, IImmutableList<int> => a == b;
                public static bool GenericEquals<T>(T a, T b) where T : class, IImmutableList<int> => a.Equals(b);
                public static bool GenericComparer<T>(T a, T b) where T : IImmutableList<int> => EqualityComparer<T>.Default.Equals(a, b);

                // Forward covariance compiles with SetEquals; reverse covariance against a broader set uses the broader set.
                public static bool SetForwardCovariant(ImmutableHashSet<object> set, ImmutableList<string> list) => set.Equals(list);
                public static bool SetVsBroaderSet(ImmutableHashSet<string> narrow, ImmutableHashSet<object> broad) => narrow.Equals(broad);
                // Reverse covariance against a non-set (ImmutableHashSet<string>.SetEquals(ImmutableList<object>)) does not compile (CS1503).
                public static bool SetReverseCovariantSilent(ImmutableHashSet<string> set, ImmutableList<object> list) => set.Equals(list);
                // Empty initializer `new ImmutableArray<int>() { }` checks IsDefault just like `default`.
                public static bool EmptyInitializerDefaultSilent(ImmutableArray<int> a) => a == new ImmutableArray<int>() { };
            }

            public sealed record GenericBox<T>(T Items) where T : IImmutableList<int>;
            public sealed record TupleBatch((ImmutableArray<int> Ids, string Tag) Payload);
            public sealed record ExplicitValueTupleBatch(ValueTuple<ImmutableArray<int>, string> Payload);
            public readonly record struct ExplicitInterfaceOnly(ImmutableArray<byte> Bytes) : IEquatable<ExplicitInterfaceOnly> {
                bool IEquatable<ExplicitInterfaceOnly>.Equals(ExplicitInterfaceOnly other) => Bytes.Length == other.Bytes.Length;
            }
            public record BaseRec(int Id);
            public sealed record CapturedCtorParam(int Id, ImmutableArray<int> items) : BaseRec(Id) {
                public int Count => items.Length;
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        var wd6001 = findings.Only("WD6001");
        Assert.HasCount(11, wd6001, string.Join('\n', wd6001));
        Assert.DoesNotContain(static f => f.Location.GetLineSpan().StartLinePosition.Line >= 22, wd6001);

        var wd6002 = findings.Only("WD6002");
        Assert.HasCount(5, wd6002, string.Join('\n', wd6002));
        Assert.Contains("GenericBox", wd6002[0].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("TupleBatch", wd6002[1].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("ExplicitValueTupleBatch", wd6002[2].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("ExplicitInterfaceOnly", wd6002[3].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("compares 'items'", wd6002[4].GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("<items>P", wd6002[4].GetMessage(CultureInfo.InvariantCulture));
    }
}
