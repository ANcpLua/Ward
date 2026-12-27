using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8106Tests(TestContext testContext)
{
    [TestMethod]
    [DataRow("amount.{|WD8106:ToString|}()")]
    [DataRow("amount.{|WD8106:ToString|}(\"C\")")]
    [DataRow("int.{|WD8106:TryParse|}(text, out _)")]
    [DataRow("string.{|WD8106:Format|}(\"{0}\", amount)")]
    [DataRow("text.{|WD8106:ToUpper|}()")]
    [DataRow("text.{|WD8106:ToLower|}()")]
    [DataRow("Convert.{|WD8106:ToDouble|}(text)")]
    [DataRow("date.{|WD8106:ToString|}(\"yyyy/MM/dd\")")]
    public Task WD8106_OverloadWithExtraCultureProvider_Reports(string expression)
    {
        return VerifyAsync($$"""
                             using System;
                             [Ward.FunctionalCore]
                             public static class Sample
                             {
                                 public static object Format(decimal amount, string text, DateTime date) => {{expression}};
                             }
                             """);
    }

    [TestMethod]
    [DataRow("string.{|WD8106:Compare|}(text, \"a\")")]
    [DataRow("text.{|WD8106:CompareTo|}(\"a\")")]
    [DataRow("text.{|WD8106:StartsWith|}(\"a\")")]
    [DataRow("text.{|WD8106:EndsWith|}(\"a\")")]
    [DataRow("text.{|WD8106:IndexOf|}(\"a\", 0)")]
    [DataRow("text.{|WD8106:LastIndexOf|}(\"a\")")]
    public Task WD8106_StringSearchAndComparisonWithoutComparisonKind_Reports(string expression)
    {
        return VerifyAsync($$"""
                             [Ward.FunctionalCore]
                             public static class Sample
                             {
                                 public static object Test(string text) => {{expression}};
                             }
                             """);
    }

    [TestMethod]
    [DataRow("values.{|WD8106:OrderBy|}(s => s)")]
    [DataRow("values.{|WD8106:OrderByDescending|}(s => s)")]
    [DataRow("ordered.{|WD8106:ThenBy|}(s => s)")]
    [DataRow("ordered.{|WD8106:ThenByDescending|}(s => s)")]
    [DataRow("values.{|WD8106:Order|}()")]
    [DataRow("values.{|WD8106:OrderDescending|}()")]
    [DataRow("values.{|WD8106:Min|}()")]
    [DataRow("values.{|WD8106:Max|}(s => s)")]
    [DataRow("values.{|WD8106:MinBy|}(s => s)")]
    [DataRow("values.{|WD8106:MaxBy|}(s => s)")]
    [DataRow("Array.{|WD8106:Sort|}(values)")]
    [DataRow("Array.{|WD8106:BinarySearch|}(values, \"a\")")]
    [DataRow("list.{|WD8106:Sort|}()")]
    [DataRow("list.{|WD8106:BinarySearch|}(\"a\")")]
    [DataRow("values.{|WD8106:OrderBy|}(s => s, comparer: null)")]
    [DataRow("values.{|WD8106:OrderBy|}(s => s, Comparer<string>.Default)")]
    [DataRow("ordered.{|WD8106:ThenByDescending|}(s => s, comparer: (IComparer<string>)Comparer<string>.Default)")]
    [DataRow("Array.{|WD8106:Sort|}(values, Comparer<string>.Default)")]
    [DataRow("list.{|WD8106:BinarySearch|}(\"a\", Comparer<string>.Default)")]
    [DataRow("values.AsSpan().{|WD8106:Sort|}()")]
    [DataRow("values.AsSpan().{|WD8106:Sort|}(Comparer<string>.Default)")]
    [DataRow("values.AsSpan().{|WD8106:Sort|}(new IComparer<string>[values.Length].AsSpan())")]
    public Task WD8106_StringKeysOrElementsUseDefaultComparer_Reports(string statement)
    {
        return VerifyAsync($$"""
                             using System;
                             using System.Collections.Generic;
                             using System.Linq;
                             [Ward.FunctionalCore]
                             public static class Sample
                             {
                                 public static int Test(string[] values, List<string> list)
                                 {
                                     var ordered = values.OrderBy(s => s.Length);
                                     {{statement}};
                                     return 0;
                                 }
                             }
                             """);
    }

    [TestMethod]
    [DataRow("names.AsSpan().{|WD8106:BinarySearch|}(key)")]
    [DataRow("names.AsSpan().{|WD8106:BinarySearch|}((IComparable<string>)key)")]
    [DataRow("MemoryExtensions.{|WD8106:BinarySearch|}<string>(comparable: key, span: readOnly)")]
    [DataRow("readOnly.{|WD8106:BinarySearch|}<string>((IComparable<string>)(string)boxedKey)")]
    [DataRow("readOnly.{|WD8106:BinarySearch|}(key, Comparer<string>.Default)")]
    [DataRow("names.AsSpan().{|WD8106:BinarySearch|}(key, (IComparer<string>)null)")]
    public Task WD8106_SpanBinarySearchUsesStringOrDefaultComparer_Reports(string search)
    {
        return VerifyAsync($$"""
                             using System;
                             using System.Collections.Generic;

                             [Ward.FunctionalCore]
                             public static class Directory
                             {
                                 public static int Find(string[] names, ReadOnlySpan<string> readOnly, string key, object boxedKey)
                                     => {{search}};
                             }
                             """);
    }

    [TestMethod]
    [DataRow("names.AsSpan().BinarySearch(new OrdinalNeedle(key))")]
    [DataRow("readOnly.BinarySearch(comparable)")]
    [DataRow("MemoryExtensions.BinarySearch<string>(comparable: broader, span: names.AsSpan())")]
    [DataRow("readOnly.BinarySearch(needle)")]
    [DataRow("readOnly.BinarySearch<string>(null)")]
    [DataRow("names.AsSpan().BinarySearch(default(string))")]
    [DataRow("readOnly.BinarySearch(key, StringComparer.Ordinal)")]
    [DataRow("readOnly.BinarySearch(key, comparer)")]
    public Task WD8106_SpanBinarySearchUsesSuppliedStrategy_NoReport(string search)
    {
        return VerifyAsync($$"""
                             using System;
                             using System.Collections.Generic;

                             [Ward.FunctionalCore]
                             public static class Directory
                             {
                                 public readonly struct OrdinalNeedle(string key) : IComparable<string>
                                 {
                                     public int CompareTo(string other) => string.CompareOrdinal(key, other);
                                 }

                                 public static int Find<T>(string[] names, ReadOnlySpan<string> readOnly, string key,
                                     IComparable<string> comparable, IComparable<object> broader, T needle,
                                     IComparer<object> comparer) where T : IComparable<string>
                                     => {{search}};
                             }
                             """);
    }

    [TestMethod]
    [DataRow("{|WD8106:entry.City|}, entry.Rank, {|WD8106:entry.Name|} descending")]
    [DataRow("{|WD8106:entry.City|} descending, {|WD8106:entry.Name|} ascending")]
    public Task WD8106_QueryOrdersByStringKeys_Reports(string orderings)
    {
        return VerifyAsync($$"""
                             using System.Collections.Generic;
                             using System.Linq;

                             [Ward.FunctionalCore]
                             public static class Directory
                             {
                                 public static IEnumerable<string> Sort((string City, string Name, int Rank)[] entries)
                                     => from entry in entries orderby {{orderings}} select entry.Name;
                             }
                             """);
    }

    [TestMethod]
    public Task WD8106_QueryOrdersByNumericKeyOrRunsOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               public static IEnumerable<string> ByLength(string[] names)
                                   => from name in names orderby name.Length descending select name;
                           }

                           public static class Shell
                           {
                               public static IEnumerable<string> ByName(string[] names)
                                   => from name in names orderby name select name;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_QueryBindsToCustomOrdinalOrdering_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8106", """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            public sealed class OrdinalNames(string[] names)
            {
                public IEnumerable<string> OrderBy(Func<string, string> key)
                    => names.OrderBy(key, StringComparer.Ordinal);
            }

            [Ward.FunctionalCore]
            public static class Directory
            {
                public static IEnumerable<string> Sort(OrdinalNames names)
                    => from name in names orderby name select name;
            }
            """, "is_global = true\nward_pure_apis = OrdinalNames", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8106_InterpolationAndConcatenationReportAtTheValue_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               public static string Interpolate(decimal amount, DateTime date, int? maybe)
                                   => $"Value: {{|WD8106:amount|}:C} at {{|WD8106:date|}:d}. Code: {{|WD8106:maybe|}}";

                               public static string Generic<T>(T value) where T : IFormattable => "Formatted: " + {|WD8106:value|};
                               public static string Concat(decimal amount, DateTime date) => {|WD8106:amount|} + " on " + {|WD8106:date|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_ExplicitProvidersAndCultureFreeInterpolation_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               public enum Phase { New, Last }

                               public static string CultureFree(char code, bool ok, Guid id, Rune rune,
                                   Version version, Uri uri, Phase phase, string text)
                                   => $"{code}{ok}{id}{rune}{version}{uri}{phase.ToString()}{text.ToString()}";

                               public static string WithHandler(decimal amount)
                                   => string.Create(CultureInfo.InvariantCulture, $"Cost: {amount:C}");

                               public static string WithFormattable(decimal amount)
                                   => FormattableString.Invariant($"Cost: {amount:C}");

                               public static IFormattable ToFormat(decimal amount) => $"Cost: {amount:C}";

                               public static string Explicit(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);
                               public static bool Parse(string value) => int.TryParse(value, CultureInfo.InvariantCulture, out _);
                               public static bool Search(string value) => value.StartsWith('a') || value.EndsWith("a", StringComparison.Ordinal);
                               public static int Compare(string a, string b) => string.Compare(a, b, StringComparison.Ordinal);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_ExplicitComparerAndStringPayloadWithNumericKey_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               private static IComparer<string> Default => StringComparer.Ordinal;

                               public static int Test(string[] values, List<string> list, IComparer<string> comparer)
                               {
                                   Array.Sort(values, StringComparer.Ordinal);
                                   Array.Sort(new[] { 1, 2 }, values);
                                   list.Sort(StringComparer.Ordinal);
                                   list.Sort(string.CompareOrdinal);
                                   values.OrderBy(s => s, StringComparer.Ordinal);
                                   values.OrderBy(s => s, comparer);
                                   values.OrderBy(s => s, Default);
                                   values.AsSpan().Sort(StringComparer.Ordinal);
                                   values.AsSpan().Sort(comparer);
                                   values.AsSpan().Sort(new int[values.Length].AsSpan(), StringComparer.Ordinal);
                                   new int[values.Length].AsSpan().Sort(values.AsSpan());
                                   values.MinBy(s => s.Length);
                                   values.OrderBy(s => s.Length);
                                   return Array.BinarySearch(values, "a", StringComparer.Ordinal);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_ShellCultureOverloadAndGeneratedOrShellBody_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           public static class Shell
                           {
                               public static string Format(decimal amount) => amount.ToString();
                               public static string Format(decimal amount, IFormatProvider provider) => amount.ToString(provider);
                           }

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               [System.CodeDom.Compiler.GeneratedCode("test", "1")]
                               public static string Generated(decimal amount) => amount.ToString("C");
                               public static string ShellFormats(decimal amount) => Shell.Format(amount);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionFactoriesWithoutComparer_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Glossary
                           {
                               public static ImmutableSortedSet<string> Sorted(ImmutableArray<string> names) => names.{|WD8106:ToImmutableSortedSet|}();
                               public static ImmutableSortedSet<string> Null(ImmutableArray<string> names) => names.{|WD8106:ToImmutableSortedSet|}(null);
                               public static ImmutableSortedSet<string> Default(ImmutableArray<string> names) => names.{|WD8106:ToImmutableSortedSet|}(Comparer<string>.Default);
                               public static ImmutableSortedDictionary<string, int> Lengths(ImmutableArray<string> names) => names.{|WD8106:ToImmutableSortedDictionary|}(name => name, name => name.Length);
                               public static ImmutableSortedDictionary<string, int> Pairs(ImmutableArray<KeyValuePair<string, int>> pairs) => pairs.{|WD8106:ToImmutableSortedDictionary|}();
                               public static ImmutableSortedSet<string> Letters() => ImmutableSortedSet.{|WD8106:Create|}("z", "ä", "a", "B");
                               public static ImmutableSortedSet<string> None() => ImmutableSortedSet.{|WD8106:Create|}<string>();
                               public static ImmutableSortedSet<string> Range(ImmutableArray<string> names) => ImmutableSortedSet.{|WD8106:CreateRange|}(names);
                               public static ImmutableSortedSet<string>.Builder Builder() => ImmutableSortedSet.{|WD8106:CreateBuilder|}<string>();
                               public static ImmutableSortedDictionary<string, int> Map() => ImmutableSortedDictionary.{|WD8106:Create|}<string, int>();
                               public static ImmutableSortedDictionary<string, int> MapRange(ImmutableArray<KeyValuePair<string, int>> pairs) => ImmutableSortedDictionary.{|WD8106:CreateRange|}(pairs);
                               public static ImmutableSortedDictionary<string, int>.Builder MapBuilder() => ImmutableSortedDictionary.{|WD8106:CreateBuilder|}<string, int>();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionEmptyInstanceAndComparerReset_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Glossary
                           {
                               public static ImmutableSortedSet<string> Set() => ImmutableSortedSet<string>.{|WD8106:Empty|}.Add("a");

                               public static ImmutableSortedDictionary<string, int> Lengths(ImmutableArray<string> names)
                                   => ImmutableSortedDictionary<string, int>.{|WD8106:Empty|}.SetItems(names.Select(static name => KeyValuePair.Create(name, name.Length)));

                               public static ImmutableSortedSet<string> Reset(ImmutableSortedSet<string> names) => names.{|WD8106:WithComparer|}(null);
                               public static ImmutableSortedSet<string> Cleared() => ImmutableSortedSet<string>.Empty.{|WD8106:WithComparer|}(Comparer<string>.Default);
                               public static ImmutableSortedDictionary<string, int> Map() => ImmutableSortedDictionary<string, int>.Empty.{|WD8106:WithComparers|}(null);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionConstructorsWithoutComparer_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Glossary
                           {
                               public static int Set(ImmutableArray<string> names) => new {|WD8106:SortedSet|}<string>(names).Count;
                               public static int Empty() => new System.Collections.Generic.{|WD8106:SortedSet|}<string>().Count;
                               public static int Map() => new {|WD8106:SortedDictionary|}<string, int>().Count;
                               public static int List() => new {|WD8106:SortedList|}<string, int>(16).Count;
                               public static int Copy(SortedDictionary<string, int> map) => new {|WD8106:SortedList|}<string, int>(map).Count;
                               public static int Null() => new {|WD8106:SortedSet|}<string>((IComparer<string>?)null).Count;

                               public static int Typed()
                               {
                                   SortedSet<string> names = {|WD8106:new|}();
                                   return names.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionExpressionWithoutComparer_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Glossary
                           {
                               public static ImmutableSortedSet<string> Immutable() => {|WD8106:["b", "a"]|};
                               public static SortedSet<string> Mutable() => {|WD8106:["b", "a"]|};
                               public static ImmutableSortedSet<string> Default() => {|WD8106:[with(Comparer<string>.Default), "b"]|};
                               public static SortedSet<string> Spread(ImmutableArray<string> names) => {|WD8106:[.. names]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionsWithOrdinalComparer_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Glossary
                           {
                               public static ImmutableSortedSet<string> Sorted(ImmutableArray<string> names) => names.ToImmutableSortedSet(StringComparer.Ordinal);
                               public static ImmutableSortedDictionary<string, int> Lengths(ImmutableArray<string> names) => names.ToImmutableSortedDictionary(name => name, name => name.Length, StringComparer.Ordinal);
                               public static ImmutableSortedSet<string> Letters() => ImmutableSortedSet.Create(StringComparer.Ordinal, "z", "ä", "a", "B");
                               public static ImmutableSortedSet<string> Range(ImmutableArray<string> names, IComparer<string> order) => ImmutableSortedSet.CreateRange(order, names);
                               public static ImmutableSortedSet<string>.Builder Builder() => ImmutableSortedSet.CreateBuilder(StringComparer.Ordinal);
                               public static ImmutableSortedSet<string> Empty() => ImmutableSortedSet<string>.Empty.WithComparer(StringComparer.Ordinal);
                               public static ImmutableSortedDictionary<string, int> Map() => ImmutableSortedDictionary<string, int>.Empty.WithComparers(StringComparer.Ordinal);
                               public static ImmutableSortedDictionary<string, int> Created() => ImmutableSortedDictionary.Create<string, int>(StringComparer.OrdinalIgnoreCase);
                               public static int Set(ImmutableArray<string> names) => new SortedSet<string>(names, StringComparer.Ordinal).Count;
                               public static int Dictionary() => new SortedDictionary<string, int>(StringComparer.Ordinal).Count;
                               public static int List() => new SortedList<string, int>(16, StringComparer.Ordinal).Count;
                               public static ImmutableSortedSet<string> Expression() => [with(StringComparer.Ordinal), "b", "a"];
                               public static SortedSet<string> Mutable() => [with(StringComparer.Ordinal), "b", "a"];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionsOfOtherKeysOrThatKeepTheirComparer_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static ImmutableSortedSet<int> Sorted(ImmutableArray<int> values) => values.ToImmutableSortedSet();
                               public static ImmutableSortedSet<int> Empty() => ImmutableSortedSet<int>.Empty.Add(1);
                               public static ImmutableSortedDictionary<int, string> Map() => ImmutableSortedDictionary<int, string>.Empty;
                               public static int Set() => new SortedSet<int>().Count;
                               public static ImmutableSortedSet<int> Expression() => [2, 1];
                               public static ImmutableSortedSet<string> Built(ImmutableSortedSet<string>.Builder builder) => builder.ToImmutableSortedSet();
                               public static ImmutableSortedSet<string> Added(ImmutableSortedSet<string> names) => names.Add("a").Union(["b"]).Clear();
                               public static SortedSet<string> View(SortedSet<string> names) => names.GetViewBetween("a", "m");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_NullCultureToStringOperations_Reports()
    {
        return VerifyAsync("""
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Text
                           {
                               public static string Replaced(string value) => value.{|WD8106:Replace|}("I", "x", true, null);
                               public static string Defaulted(string value) => value.{|WD8106:Replace|}("I", "x", false, default(CultureInfo));
                               public static int Compared(string a, string b) => string.{|WD8106:Compare|}(a, b, true, null);
                               public static bool Starts(string value) => value.{|WD8106:StartsWith|}("I", true, null);
                               public static bool Ends(string value) => value.{|WD8106:EndsWith|}("I", true, (CultureInfo)null);
                               public static string Lower(string value) => value.{|WD8106:ToLower|}(null);
                               public static string Upper(string value) => value.{|WD8106:ToUpper|}(default);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_ExplicitCultureToStringOperations_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Text
                           {
                               public static string Invariant(string value) => value.Replace("I", "x", true, CultureInfo.InvariantCulture);
                               public static string Supplied(string value, CultureInfo culture) => value.Replace("I", "x", true, culture);
                               public static string Ordinal(string value) => value.Replace("I", "x", StringComparison.OrdinalIgnoreCase);
                               public static int Compared(string a, string b, CultureInfo culture) => string.Compare(a, b, true, culture);
                               public static bool Starts(string value, CultureInfo culture) => value.StartsWith("I", true, culture);
                               public static bool Ends(string value) => value.EndsWith("I", true, CultureInfo.InvariantCulture);
                               public static string Lower(string value, CultureInfo culture) => value.ToLower(culture);
                               public static string Upper(string value) => value.ToUpper(CultureInfo.InvariantCulture);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_NullFormatProviderAndCompoundStringConcatenation_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class FormatNulls
                           {
                               public static string FormatNumber(decimal amount) => amount.{|WD8106:ToString|}((IFormatProvider?)null);
                               public static string FormatPattern(decimal amount) => amount.{|WD8106:ToString|}("N2", default);
                               public static bool ParseInt(string text) => int.{|WD8106:TryParse|}(text, null, out _);
                               public static string FormatString(decimal amount) => string.{|WD8106:Format|}(null, "{0}", amount);
                               public static string AppendCompound(string prefix, decimal amount)
                               {
                                   var s = prefix;
                                   s += {|WD8106:amount|};
                                   return s;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_SortedCollectionOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           public static class Shell
                           {
                               public static ImmutableSortedSet<string> Sorted(ImmutableArray<string> names) => names.ToImmutableSortedSet();
                               public static int Set() => new SortedSet<string>().Count;
                               public static ImmutableSortedSet<string> Empty() => ImmutableSortedSet<string>.Empty;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8106_ImmutableBuilderSortAndBinarySearch_ReportsAndRespectsOrdinalComparer()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class BuilderSort
                           {
                               public static ImmutableArray<string> BadArray(ImmutableArray<string> items)
                               {
                                   var builder = items.ToBuilder();
                                   builder.{|WD8106:Sort|}();
                                   builder.{|WD8106:Sort|}((IComparer<string>?)null);
                                   builder.{|WD8106:Sort|}(Comparer<string>.Default);
                                   builder.Sort(StringComparer.Ordinal);
                                   return builder.ToImmutable();
                               }

                               public static int BadList(ImmutableList<string> items, string target)
                               {
                                   var builder = items.ToBuilder();
                                   builder.{|WD8106:Sort|}();
                                   builder.Sort(StringComparer.Ordinal);
                                   _ = builder.{|WD8106:BinarySearch|}(target);
                                   _ = builder.{|WD8106:BinarySearch|}(target, null);
                                   return builder.BinarySearch(target, StringComparer.Ordinal);
                               }
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8106", source, testContext.CancellationToken);
    }
}
