using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8302Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8302_SystemParseMethodsInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Parsing
                           {
                               public static int Number(string text) => int.{|WD8302:Parse|}(text);

                               public static System.Guid Id(string text) => System.Guid.{|WD8302:Parse|}(text);

                               public static System.DayOfWeek Day(string text) => System.Enum.{|WD8302:Parse|}<System.DayOfWeek>(text);

                               public static System.DateTime When(string text)
                                   => System.DateTime.{|WD8302:Parse|}(text, System.Globalization.CultureInfo.InvariantCulture);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseThroughIParsableTypeParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Generic
                           {
                               public static T Read<T>(string text) where T : System.IParsable<T> => T.{|WD8302:Parse|}(text, null);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseThroughUsingStatic_Reports()
    {
        return VerifyAsync("""
                           using static System.Int32;

                           [Ward.FunctionalCore]
                           public static class Parsing
                           {
                               public static int Number(string text) => {|WD8302:Parse|}(text);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EnumerablePartialMethodsAsExtensions_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Lists
                           {
                               public static int Head(IEnumerable<int> xs) => xs.{|WD8302:First|}();

                               public static int Tail(int[] xs) => xs.{|WD8302:Last|}();

                               public static int Only(List<int> xs) => xs.{|WD8302:Single|}(x => x > 0);

                               public static int Third(IEnumerable<int> xs) => xs.{|WD8302:ElementAt|}(2);

                               public static int FromEnd(IEnumerable<int> xs) => xs.{|WD8302:ElementAt|}(^1);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EnumerablePartialMethodsCalledStatically_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Lists
                           {
                               public static int Head(IEnumerable<int> xs) => Enumerable.{|WD8302:First|}(xs);

                               public static int GenericHead(IEnumerable<int> xs) => Enumerable.{|WD8302:First|}<int>(xs);

                               public static int Tail(IEnumerable<int> xs) => System.Linq.Enumerable.{|WD8302:Last|}(xs, x => x > 0);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EnumerablePartialMethodInConditionalAccess_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Lists
                           {
                               public static int? Head(List<int>? xs) => xs?.{|WD8302:First|}();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DictionaryIndexerReads_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static int Concrete(Dictionary<string, int> d, string key) => {|WD8302:d[key]|};

                               public static int Mutable(IDictionary<string, int> d, string key) => {|WD8302:d[key]|} + 1;

                               public static int ReadOnly(IReadOnlyDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int Constrained<TDict>(TDict d) where TDict : IReadOnlyDictionary<string, int>
                                   => {|WD8302:d["a"]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DictionaryIndexerReadAndWrite_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Counter
                           {
                               public static Dictionary<string, int> Count(string key)
                               {
                                   var d = new Dictionary<string, int>();
                                   {|WD8302:d[key]|}++;
                                   --{|WD8302:d[key]|};
                                   {|WD8302:d[key]|} += 1;
                                   return d;
                               }

                               public static Dictionary<string, string?> Fill(string key)
                               {
                                   var d = new Dictionary<string, string?>();
                                   {|WD8302:d[key]|} ??= "x";
                                   return d;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IndexerOfClassDerivedFromDictionary_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Registry : Dictionary<string, int> { }

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static int Get(Registry registry) => {|WD8302:registry["a"]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConditionalIndexerSpanIncludesReceiver_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Holder
                           {
                               public Dictionary<string, int> Map { get; } = new();
                           }

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static int? Direct(Dictionary<string, int>? d) => {|WD8302:d?["a"]|};

                               public static int? Member(Holder? holder) => {|WD8302:holder?.Map["a"]|};

                               public static int? Nested(Dictionary<string, Dictionary<string, int>>? d) => {|WD8302:{|WD8302:d?["a"]|}["b"]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InLambdaLocalFunctionAndInitializers_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Config
                           {
                               private static readonly string[] Raw = ["1", "2"];

                               public static readonly int First = int.{|WD8302:Parse|}({|WD8302:Raw[0]|});

                               public int Second => int.{|WD8302:Parse|}({|WD8302:Raw[1]|});

                               public static IEnumerable<int> All() => Raw.Select(x => int.{|WD8302:Parse|}(x));

                               public static int Local(IEnumerable<int> xs)
                               {
                                   return Head();

                                   int Head() => xs.{|WD8302:First|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public static class Inner
                               {
                                   public static int Number(string text) => int.{|WD8302:Parse|}(text);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_UnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [assembly: Ward.FunctionalCore]

                           public static class Anywhere
                           {
                               public static int Number(string text) => int.{|WD8302:Parse|}(text);

                               public static int Head(IEnumerable<int> xs) => xs.{|WD8302:First|}();

                               public static int Get(IReadOnlyDictionary<string, int> d) => {|WD8302:d["a"]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           public static class Shell
                           {
                               public static int Number(string text) => int.Parse(text);

                               public static int Head(IEnumerable<int> xs) => xs.First();

                               public static int Get(IReadOnlyDictionary<string, int> d) => d["a"];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_TotalAlternativesInCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Globalization;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Total
                           {
                               public static int? Number(string text) => int.TryParse(text, out var value) ? value : null;

                               public static int Head(IEnumerable<int> xs) => xs.FirstOrDefault();

                               public static int Tail(IEnumerable<int> xs) => xs.LastOrDefault(-1);

                               public static int Third(IEnumerable<int> xs) => xs.ElementAtOrDefault(2);

                               public static int Get(IReadOnlyDictionary<string, int> d) => d.TryGetValue("a", out var v) ? v : d.GetValueOrDefault("b");

                               public static int Item(List<int> xs) => xs.Count > 0 ? xs[0] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseExact_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Parsing
                           {
                               public static System.DateTime When(string text)
                                   => System.DateTime.{|WD8302:ParseExact|}(text, "yyyy", System.Globalization.CultureInfo.InvariantCulture);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseOfPureTypeOutsideSystemNamespace_Reports()
    {
        return VerifyAsync("""
                           namespace Domain
                           {
                               public sealed record Email(string Value)
                               {
                                   public static Email Parse(string text) => new(text);
                               }

                               [Ward.FunctionalCore]
                               public static class Use
                               {
                                   public static Email Read(string text) => Email.Parse(text);

                                   public static System.Numerics.BigInteger Big(string text) => System.Numerics.BigInteger.{|WD8302:Parse|}(text);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MethodGroupOfPartialMember_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Groups
                           {
                               public static IEnumerable<int> Numbers(IEnumerable<string> xs) => xs.Select(int.{|WD8302:Parse|});

                               public static System.Func<IEnumerable<int>, int> Head() => Enumerable.{|WD8302:First|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MethodGroupShapes_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;
                           using static System.Int32;

                           [Ward.FunctionalCore]
                           public static class Groups
                           {
                               public static Func<string, int> Explicit() => new Func<string, int>(int.{|WD8302:Parse|});

                               public static Func<string, int> Cast() => (Func<string, int>)(int.{|WD8302:Parse|});

                               public static Func<int> WithReceiver(IEnumerable<int> xs) => xs.{|WD8302:First|};

                               public static Func<string, DayOfWeek> Generic() => Enum.{|WD8302:Parse|}<DayOfWeek>;

                               public static Func<string, int> Static() => {|WD8302:Parse|};

                               public static Func<string, Guid> Qualified() => global::System.Guid.{|WD8302:Parse|};

                               public static int Local(string s)
                               {
                                   Func<string, int> f = int.{|WD8302:Parse|};
                                   return f(s);
                               }

                               public static IEnumerable<int> InLambda(IEnumerable<IEnumerable<string>> xss)
                                   => xss.Select(xs => xs.Select(int.{|WD8302:Parse|}).{|WD8302:Last|}());
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NameOfPartialMember_NoReport()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Groups
                           {
                               public static string Name() => nameof(int.Parse);

                               public static string Operator() => nameof(Enumerable.First) + nameof(System.Guid.Parse);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MethodGroupsOfTotalMembersAndOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           namespace Domain
                           {
                               public sealed record Email(string Value)
                               {
                                   public static Email Parse(string text) => new(text);
                               }

                               [Ward.FunctionalCore]
                               public static class Groups
                               {
                                   public static Func<IEnumerable<int>, int> Head() => Enumerable.FirstOrDefault;

                                   public static Func<string, int> Lookup(Dictionary<string, int> d) => d.GetValueOrDefault;

                                   public static Func<string, Email> Own() => Email.Parse;

                                   public static Func<string, bool> Empty() => string.IsNullOrEmpty;
                               }

                               public static class Shell
                               {
                                   public static IEnumerable<int> Numbers(IEnumerable<string> xs) => xs.Select(int.Parse);

                                   public static Func<IEnumerable<int>, int> Head() => Enumerable.First;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_QueryableFirstIsNotEnumerable_NoReport()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Queries
                           {
                               public static int Head(IQueryable<int> xs) => xs.First();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DictionaryIndexerWrites_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Builder
                           {
                               public static Dictionary<string, int> Build(string key)
                               {
                                   var d = new Dictionary<string, int> { ["a"] = 1 };
                                   d[key] = 2;
                                   (d["b"], d["c"]) = (3, 4);
                                   return d;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IndexersOfOtherSystemCollectionsDictionaries_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Concurrent;
                           using System.Collections.Frozen;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public static class Others
                           {
                               public static int Concurrent(ConcurrentDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int Sorted(SortedDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int Immutable(ImmutableDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int ImmutableSorted(ImmutableSortedDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int Frozen(FrozenDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static ref readonly int FrozenRef(FrozenDictionary<string, int> d) => ref {|WD8302:d["a"]|};

                               public static int ReadOnly(ReadOnlyDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int List(SortedList<string, int> d) => {|WD8302:d["a"]|};

                               public static int Ordered(OrderedDictionary<string, int> d) => {|WD8302:d["a"]|};

                               public static int Builder(ImmutableDictionary<string, int>.Builder d) => {|WD8302:d["a"]|};

                               public static int SortedBuilder(ImmutableSortedDictionary<string, int>.Builder d) => {|WD8302:d["a"]|};

                               public static int? Conditional(ImmutableDictionary<string, int>? d) => {|WD8302:d?["a"]|};

                               public static int Generic<TKey>(FrozenDictionary<TKey, int> d, TKey key) where TKey : notnull => {|WD8302:d[key]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IndexerOfClassDerivedFromReadOnlyDictionary_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;

                           public sealed class Registry(IDictionary<string, int> inner) : ReadOnlyDictionary<string, int>(inner) { }

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static int Get(Registry registry) => {|WD8302:registry["a"]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OtherSystemCollectionsDictionaryWritesAndIncrements_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Concurrent;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Writes
                           {
                               public static ImmutableDictionary<string, int> Build(string key)
                               {
                                   var b = ImmutableDictionary.CreateBuilder<string, int>();
                                   b[key] = 1;
                                   (b["x"], b["y"]) = (2, 3);
                                   {|WD8302:b[key]|} += 1;
                                   return b.ToImmutable();
                               }

                               public static ConcurrentDictionary<string, int> Count(ConcurrentDictionary<string, int> d, string key)
                               {
                                   d[key] = 0;
                                   {|WD8302:d[key]|}++;
                                   return d;
                               }

                               public static SortedList<string, int> Seed() => new() { ["a"] = 1 };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DictionaryKeysAndUnguardedPositions_Reports()
    {
        return VerifyAsync("""
                           using System.Collections;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Collections.ObjectModel;
                           using System.Collections.Specialized;
                           using System.Linq;
                           using System.Text.Json.Nodes;

                           public sealed class TotalMap(ImmutableDictionary<string, int> inner, int fallback) : IReadOnlyDictionary<string, int>
                           {
                               public int this[string key] => inner.TryGetValue(key, out var v) ? v : fallback;
                               public IEnumerable<string> Keys => inner.Keys;
                               public IEnumerable<int> Values => inner.Values;
                               public int Count => inner.Count;
                               public bool ContainsKey(string key) => inner.ContainsKey(key);
                               public bool TryGetValue(string key, out int value) => inner.TryGetValue(key, out value);
                               public IEnumerator<KeyValuePair<string, int>> GetEnumerator() => inner.GetEnumerator();
                               IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                           }

                           public sealed class Keyed : KeyedCollection<string, string>
                           {
                               protected override string GetKeyForItem(string item) => item;
                           }

                           [Ward.FunctionalCore]
                           public static class Use
                           {
                               public static int Total(TotalMap map) => map["a"];

                               public static JsonNode? Json(JsonObject o) => o["x"];

                               public static JsonNode? Node(JsonNode n) => n["x"];

                               public static IEnumerable<int> Lookup(ILookup<string, int> l) => l["a"];

                               public static string Keyed(Keyed k) => {|WD8302:k["a"]|};

                               public static int Items(List<int> xs, int[] ys, ImmutableArray<int> zs, ImmutableList<int> ws)
                                   => {|WD8302:xs[0]|} + {|WD8302:ys[0]|} + {|WD8302:zs[0]|} + {|WD8302:ws[0]|};

                               public static char Letter(string s) => {|WD8302:s[0]|};

                               public static object? Table(Hashtable t) => t["a"];

                               public static string? Names(NameValueCollection c) => c["a"];

                               public static object? Ordered(OrderedDictionary d) => d["a"];

                               public static int Pair(KeyValuePair<string, int> p) => p.Value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_CompilerGeneratedRecordMembers_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Snapshot(IReadOnlyDictionary<string, int> Values, string Raw);
                           """);
    }

    [TestMethod]
    public Task WD8302_NameTokenSpanAcrossAliasesCommentsAndLineBreaks_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;
                           using Num = System.Int32;

                           [Ward.FunctionalCore]
                           public static class Spans
                           {
                               public static int Global(string text) => global::System.Int32.{|WD8302:Parse|}(text);

                               public static int Alias(string text) => Num.{|WD8302:Parse|}(text);

                               public static int Suppressed(string? text) => int.{|WD8302:Parse|}(text!);

                               public static int Broken(IEnumerable<int> xs)
                                   => xs
                                       /* head */ . /* of */
                                       {|WD8302:First|} /* list */ ();

                               public static int Cast(object xs) => ((IEnumerable<int>)xs).{|WD8302:Single|}();

                               public static int Chained(IEnumerable<IEnumerable<int>> xs) => xs.{|WD8302:Last|}().{|WD8302:ElementAt|}<int>(1);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParenthesizedMethodGroupInvocation_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Parsing
                           {
                               public static int Number(string text) => (int.{|WD8302:Parse|})(text);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IndexerSpanWithCastParenthesesThisAndBase_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed class Table : Dictionary<string, int>
                           {
                               public int Own(string key) => {|WD8302:this[key]|};

                               public int Inherited(string key) => {|WD8302:base[key]|};

                               public static int Cast(ImmutableDictionary<string, int> d) => {|WD8302:((IDictionary<string, int>)d)["a"]|};

                               public static int Paren(Dictionary<string, int> d) => {|WD8302:(d)["a"]|};

                               public static int Lines(Dictionary<string, int> d) => {|WD8302:d
                                   [ /* key */ "a" ]|};

                               public static int Nested(Dictionary<string, Dictionary<string, int>> d) => {|WD8302:{|WD8302:d["a"]|}["b"]|};

                               public static string Receiver(Dictionary<string, int> d) => {|WD8302:d["a"]|}.ToString();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NestedInitializerOnIndexerReadsIt_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Seeds
                           {
                               public static Dictionary<string, List<int>> Lists(string key)
                                   => new() { {|WD8302:[key]|} = { 1, 2 } };

                               public static Dictionary<string, Dictionary<string, int>> Maps()
                                   => new() { {|WD8302:["a"]|} = { ["b"] = 1 } };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NullConditionalAssignmentIsAWrite_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Holder
                           {
                               public Dictionary<string, int> Map { get; } = new();
                           }

                           [Ward.FunctionalCore]
                           public static class Writes
                           {
                               public static Holder? Set(Dictionary<string, int>? d, Holder? holder)
                               {
                                   d?["a"] = 1;
                                   holder?.Map["b"] = 2;
                                   return holder;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NullConditionalCompoundAssignment_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Holder
                           {
                               public Dictionary<string, int> Map { get; } = new();
                           }

                           [Ward.FunctionalCore]
                           public static class Writes
                           {
                               public static Holder? Add(Dictionary<string, int>? d, Holder? holder)
                               {
                                   {|WD8302:d?["a"]|} += 1;
                                   {|WD8302:holder?.Map["b"]|} -= 2;
                                   return holder;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReadsOnTheRightOfWrites_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Swaps
                           {
                               public static Dictionary<string, int> Swap(IReadOnlyDictionary<string, int> source)
                               {
                                   var d = new {|WD8302:Dictionary|}<string, int>(source);
                                   (d["a"], (d["b"], _)) = ({|WD8302:d["b"]|}, ({|WD8302:d["a"]|}, 0));
                                   d["c"] = d["d"] = {|WD8302:d["a"]|};
                                   return d;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InConstructorsOperatorsAccessorsAndPrimaryConstructors_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed record Money(decimal Amount)
                           {
                               private readonly int _code;

                               public Money(string text) : this(decimal.{|WD8302:Parse|}(text)) { }

                               public static Money operator +(Money left, string right) => new(left.Amount + decimal.{|WD8302:Parse|}(right));

                               public static explicit operator Money(decimal[] xs) => new(xs.{|WD8302:Last|}());

                               public decimal Rounded
                               {
                                   get { return decimal.{|WD8302:Parse|}(Amount.ToString()); }
                               }

                               public string Code { get => _code.ToString(); init => _code = int.{|WD8302:Parse|}(value); }

                               public int this[IReadOnlyDictionary<string, int> d] => {|WD8302:d["a"]|};
                           }

                           public abstract record Base(int Value);

                           [Ward.FunctionalCore]
                           public sealed record Derived(string Text) : Base(int.{|WD8302:Parse|}(Text));

                           [Ward.FunctionalCore]
                           public readonly record struct Point(string X)
                           {
                               public int Parsed { get; } = int.{|WD8302:Parse|}(X);
                           }

                           [Ward.FunctionalCore]
                           public sealed class Primary(IReadOnlyDictionary<string, int> d)
                           {
                               public int A { get; } = {|WD8302:d["a"]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InAsyncIteratorQueryInterpolationPatternAndInitializers_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;
                           using System.Threading.Tasks;

                           public sealed class Box
                           {
                               public int Value { get; init; }
                           }

                           [Ward.FunctionalCore]
                           public static class Forms
                           {
                               public static async Task<int> Later(Task<string> text) => int.{|WD8302:Parse|}(await text);

                               public static IEnumerable<int> Each(IEnumerable<string> xs)
                               {
                                   foreach (var x in xs)
                                       yield return int.{|WD8302:Parse|}(x);
                               }

                               public static IEnumerable<int> Query(IReadOnlyDictionary<string, int> d, IEnumerable<string> keys)
                                   => from k in keys where {|WD8302:d[k]|} > 0 select {|WD8302:d[k]|};

                               public static string Text(IEnumerable<int> xs) => $"head {xs.{|WD8302:First|}():D2}";

                               public static bool Matches(IReadOnlyDictionary<string, int> d) => {|WD8302:d["a"]|} is > 0 and < 10;

                               public static string Kind(IEnumerable<int> xs) => xs.{|WD8302:Single|}() switch { 0 => "zero", _ => "other" };

                               public static int[] Collect(string a) => [int.{|WD8302:Parse|}(a), 1];

                               public static Box Make(string a) => new() { Value = int.{|WD8302:Parse|}(a) };

                               public static System.Func<string, System.Func<string, int>> Deep()
                                   => a => b => ((System.Func<int>)(() => int.{|WD8302:Parse|}(a + b)))();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PartialTypeAnnotatedOnAnotherPart_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static partial class Split
                           {
                               public static partial int Read(string text);
                           }

                           public static partial class Split
                           {
                               public static partial int Read(string text) => int.{|WD8302:Parse|}(text);

                               public static int Other(string text) => int.{|WD8302:Parse|}(text);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InExtensionMembers_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Extensions
                           {
                               extension(IEnumerable<int> xs)
                               {
                                   public int Head => xs.{|WD8302:First|}();

                                   public int Lookup(IReadOnlyDictionary<int, int> d) => {|WD8302:d[xs.{|WD8302:Last|}()]|};

                                   public static int Read(string text) => int.{|WD8302:Parse|}(text);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IndexerInheritedThroughInterfaceWithNamedArgument_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public interface IRegistry : IReadOnlyDictionary<string, int>
                           {
                               string Name { get; }
                           }

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static int Get(IRegistry registry) => {|WD8302:registry[key: "a"]|};

                               public static int Keyed(IDictionary<(string, int), int> d) => {|WD8302:d[("a", 1)]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImmutableArrayExtensionsAreNotEnumerable_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Immutables
                           {
                               public static int Head(ImmutableArray<int> xs) => xs.{|WD8302:First|}();

                               public static int Tail(ImmutableArray<int> xs) => xs.{|WD8302:Last|}();

                               public static int Only(ImmutableArray<int> xs) => xs.{|WD8302:Single|}();

                               public static int Third(ImmutableArray<int> xs) => xs.{|WD8302:ElementAt|}(2);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_FirstOnImmutableArrayBindsOutsideEnumerable_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Lists
                           {
                               public static int Head(ImmutableArray<int> xs) => xs.{|WD8302:First|}();

                               public static int Tail(ImmutableArray<int> xs) => xs.{|WD8302:Last|}(x => x > 0);

                               public static int Only(ImmutableArray<int> xs) => xs.{|WD8302:Single|}();

                               public static int Third(ImmutableArray<int> xs) => xs.{|WD8302:ElementAt|}(2);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImmutableArrayExtensionsStaticBuilderAndConditional_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Immutables
                           {
                               public static int Head(ImmutableArray<int> xs) => ImmutableArrayExtensions.{|WD8302:First|}(xs);

                               public static int Only(ImmutableArray<int> xs) => System.Linq.ImmutableArrayExtensions.{|WD8302:Single|}(xs, x => x > 0);

                               public static int Start(ImmutableArray<int>.Builder builder) => builder.{|WD8302:First|}();

                               public static int End(ImmutableArray<int>.Builder builder) => builder.{|WD8302:Last|}();

                               public static int? Maybe(ImmutableArray<int>? xs) => xs?.{|WD8302:Last|}();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImmutableArrayOrDefaultAndOtherOperators_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Immutables
                           {
                               public static int Head(ImmutableArray<int> xs) => xs.FirstOrDefault();

                               public static int Tail(ImmutableArray<int> xs) => xs.LastOrDefault(x => x > 0);


                               public static int Third(ImmutableArray<int> xs) => xs.ElementAtOrDefault(2);

                               public static int Start(ImmutableArray<int>.Builder builder) => builder.FirstOrDefault() + builder.LastOrDefault();

                               public static int Sum(ImmutableArray<int> xs) => xs.Any() ? xs.Aggregate(0, (a, b) => a + b) : xs.Where(x => x > 0).Select(x => x).ToArray().Length;

                               public static int Indexed(ImmutableArray<int> xs) => xs.Length > 0 ? xs[0] : 0;

                               public static Func<ImmutableArray<int>, int> Group() => ImmutableArrayExtensions.FirstOrDefault;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MethodGroupOfImmutableArrayOperator_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Immutables
                           {
                               public static Func<ImmutableArray<int>, int> Group() => ImmutableArrayExtensions.{|WD8302:First|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImmutableArrayLookalikesAndShell_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           namespace Domain
                           {
                               public static class ImmutableArrayExtensions
                               {
                                   public static int First(this ImmutableArray<int> xs, int fallback) => xs.IsEmpty ? fallback : xs[0];
                               }

                               [Ward.FunctionalCore]
                               public static class Use
                               {
                                   public static int Head(ImmutableArray<int> xs) => xs.First(0);
                               }

                               public static class Shell
                               {
                                   public static int Head(ImmutableArray<int> xs) => xs.First() + xs.Last() + xs.Single() + xs.ElementAt(0);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LookalikeUserMembers_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           namespace System
                           {
                               public sealed class Parser
                               {
                                   public int Parse(string text) => text.Length;
                               }
                           }

                           namespace Domain
                           {
                               public sealed class Dictionary<TKey, TValue> where TKey : notnull
                               {
                                   public TValue this[TKey key] => default!;
                               }

                               public sealed record Path(IReadOnlyList<int> Steps)
                               {
                                   public int First() => Steps.Count > 0 ? Steps[0] : 0;

                                   public int this[string name] => name.Length;
                               }

                               public static class PathExtensions
                               {
                                   public static int Last(this Path path) => path.Steps.Count;
                               }

                               [Ward.FunctionalCore]
                               public static class Use
                               {
                                   public static int Instance(System.Parser parser) => parser.Parse("1");

                                   public static int Own(Dictionary<string, int> d) => d["a"];

                                   public static int Members(Path path) => path.First() + path.Last() + path["x"];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_GeneratedCodeInCore_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Generated
                           {
                               public static int All(int[] xs, IReadOnlyDictionary<string, int> d) => xs.First() + int.Parse("1") + d["a"];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InExpressionTreeLambda_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq.Expressions;

                           [Ward.FunctionalCore]
                           public static class Trees
                           {
                               public static Expression<Func<IReadOnlyDictionary<string, int>, int>> Get()
                                   => d => {|WD8302:d["a"]|} + int.{|WD8302:Parse|}("1");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DelegateMadeFromMethodGroupReportedAtTheGroupNotAtItsInvocation_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static unsafe class Delegates
                           {
                               public static int Bound() => ((Func<string, int>)int.{|WD8302:Parse|})("1");

                               public static int Pointer()
                               {
                                   delegate*<string, int> parse = &int.{|WD8302:Parse|};
                                   return parse("1");
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InvokingDelegateParameter_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static unsafe class Delegates
                           {
                               public static int Through(Func<string, int> parse) => parse("1");

                               public static int Pointer(delegate*<string, int> parse) => parse("1");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SpanReadWithoutGuard_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Runtime.InteropServices;

                           [Ward.FunctionalCore]
                           public static class Native
                           {
                               [DllImport("native")]
                               public static extern int Parse(string text);
                           }

                           [Ward.FunctionalCore]
                           public abstract unsafe partial class Odd<T> where T : unmanaged
                           {
                               public abstract int Abstract(string text);

                               public static int External(string text) => Native.Parse(text);

                               public static T Value(T* p) => p[0];

                               public static int Stack()
                               {
                                   Span<int> s = stackalloc int[2];
                                   return {|WD8302:s[0]|};
                               }

                               public static void Empty() { }

                               public interface INested
                               {
                                   int Parse(string text) => text.Length;
                               }

                               partial void Hook();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_GenericStructAndNestedInterfaceInCore_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public readonly struct Cache<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> map) where TKey : notnull
                           {
                               public TValue Get(TKey key) => {|WD8302:map[key]|};

                               public interface ISource
                               {
                                   TValue Head(IEnumerable<TValue> xs) => xs.{|WD8302:First|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseAndParseExactThroughNonPureTypeParameter_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           public interface IInput<T> where T : IInput<T>
                           {
                               static abstract T Parse(string text);
                               static abstract T ParseExact(string text);
                           }

                           [Ward.FunctionalCore]
                           public static class Read
                           {
                               public static T One<T>(string text) where T : IInput<T> => T.Parse(text);

                               public static Func<string, T> Exact<T>() where T : IInput<T> => T.ParseExact;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseExactOfPureTypeAsMethodGroup_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Read
                           {
                               public static Func<string, string, IFormatProvider, DateTime> Exact() => DateTime.{|WD8302:ParseExact|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InstanceParseAndParseOfCoreAndShellTypes_NoReport()
    {
        return VerifyAsync("""
                           namespace Domain;

                           public sealed class Shell
                           {
                               public static int Parse(string value) => value.Length;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Core
                           {
                               public int Parse(string value) => value.Length;

                               public static int ParseExact(string value) => value.Length;

                               public static int Use(Core parser, string value) => parser.Parse(value) + ParseExact(value) + Shell.Parse(value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConvertToFromChangeTypeAndMethodGroup_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int Int(string text) => Convert.{|WD8302:ToInt32|}(text, CultureInfo.InvariantCulture);

                               public static byte[] Decode(string text) => Convert.{|WD8302:FromBase64String|}(text);

                               public static object Change(object value) => Convert.{|WD8302:ChangeType|}(value, typeof(decimal), CultureInfo.InvariantCulture);

                               public static Func<string, int> Parser() => Convert.{|WD8302:ToInt32|};

                               public static Func<string, byte[]> Decoder() => Convert.{|WD8302:FromHexString|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_TotalScalarConvertOverloads_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int Same(int value) => Convert.ToInt32(value);
                               public static DateTime SameDate(DateTime value) => Convert.ToDateTime(value);
                               public static int FromByte(byte value) => Convert.ToInt32(value);
                               public static Func<byte, int> FromByte() => Convert.ToInt32;
                               public static long FromUnsigned(uint value) => Convert.ToInt64(value);
                               public static int FromBit(bool value) => Convert.ToInt32(value);
                               public static bool Nonzero(double value) => Convert.ToBoolean(value);
                               public static char FromByteCode(byte value) => Convert.ToChar(value);
                               public static char FromCodeUnit(ushort value) => Convert.ToChar(value);
                               public static ushort CodeUnit(char value) => Convert.ToUInt16(value);
                               public static decimal ExactInteger(ulong value) => Convert.ToDecimal(value);
                               public static double Approximate(decimal value) => Convert.ToDouble(value);
                               public static float Round(double value) => Convert.ToSingle(value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OverflowingAndUnsupportedScalarConvertOverloads_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int Narrow(long value) => Convert.{|WD8302:ToInt32|}(value);
                               public static Func<long, int> Narrow() => Convert.{|WD8302:ToInt32|};
                               public static ulong Unsigned(long value) => Convert.{|WD8302:ToUInt64|}(value);
                               public static char FromSigned(sbyte value) => Convert.{|WD8302:ToChar|}(value);
                               public static short NarrowCode(char value) => Convert.{|WD8302:ToInt16|}(value);
                               public static decimal FromReal(double value) => Convert.{|WD8302:ToDecimal|}(value);
                               public static double FromCode(char value) => Convert.{|WD8302:ToDouble|}(value);
                               public static decimal DecimalCode(char value) => Convert.{|WD8302:ToDecimal|}(value);
                               public static bool NonzeroCode(char value) => Convert.{|WD8302:ToBoolean|}(value);
                               public static DateTime Date(int value) => Convert.{|WD8302:ToDateTime|}(value);
                               public static int FromBox(byte value) => Convert.{|WD8302:ToInt32|}((object)value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConvertStringProducingAndTryMethods_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static string Format(int value) => Convert.ToString(value, CultureInfo.InvariantCulture);

                               public static string Hex(byte[] value) => Convert.ToHexString(value);

                               public static string HexLower(byte[] value) => Convert.ToHexStringLower(value);

                               public static string Encode(byte[] value) => Convert.ToBase64String(value);


                               public static int Decode(string text, Span<byte> bytes)
                                   => Convert.TryFromBase64String(text, bytes, out var count) ? count : 0;

                               public static Func<byte[], string> Formatter() => Convert.ToHexString;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SeedlessAggregateAndValueExtremaAndAverage_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Stats
                           {
                               public static int Combine(IEnumerable<int> xs) => xs.{|WD8302:Aggregate|}((a, b) => a + b);

                               public static int Minimum(IEnumerable<int> xs) => xs.{|WD8302:Min|}();

                               public static int Maximum(IEnumerable<int> xs) => xs.{|WD8302:Max|}();

                               public static double Mean(IEnumerable<int> xs) => xs.{|WD8302:Average|}();

                               public static int Closest(IEnumerable<int> xs) => xs.{|WD8302:MinBy|}(x => Math.Abs(x));

                               public static int Farthest(IEnumerable<int> xs) => xs.{|WD8302:MaxBy|}(x => Math.Abs(x));

                               public static Func<IEnumerable<int>, Func<int, int, int>, int> CombineGroup() => Enumerable.{|WD8302:Aggregate|};

                               public static Func<IEnumerable<int>, int> MaxGroup() => Enumerable.{|WD8302:Max|};

                               public static Func<IEnumerable<int>, double> MeanGroup() => Enumerable.{|WD8302:Average|};

                               public static Func<IEnumerable<int>, Func<int, int>, int> ClosestGroup() => Enumerable.{|WD8302:MinBy|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SeededAggregateAndNullableExtremaAndAverage_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Stats
                           {
                               public static int Combine(IEnumerable<int> xs) => xs.Aggregate(0, (a, b) => a + b);

                               public static int? Maximum(IEnumerable<int?> xs) => xs.Max();

                               public static double? Mean(IEnumerable<int?> xs) => xs.Average();

                               public static Func<IEnumerable<int>, int, Func<int, int, int>, int> CombineGroup() => Enumerable.Aggregate;

                               public static Func<IEnumerable<int?>, int?> MaxGroup() => Enumerable.Max;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_CollectionDequeuePeekPopAndMethodGroups_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Next(Queue<int> queue) => queue.{|WD8302:Dequeue|}();

                               public static int Read(PriorityQueue<int, int> queue) => queue.{|WD8302:Peek|}();

                               public static int Previous(Stack<int> stack) => stack.{|WD8302:Pop|}();

                               public static ImmutableStack<int> Previous(ImmutableStack<int> stack) => stack.{|WD8302:Pop|}();

                               public static Func<int> Reader(Queue<int> queue) => queue.{|WD8302:Dequeue|};

                               public static Func<int> Top(Stack<int> stack) => stack.{|WD8302:Peek|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_CollectionTryOperationsAndSimilarMethodOutsideCollections_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Score
                           {
                               public int Pop() => 0;

                               public static int Next(Queue<int> queue) => queue.TryDequeue(out var value) ? value : 0;

                               public static int Read(Queue<int> queue) => queue.TryPeek(out var value) ? value : 0;

                               public static int Previous(Stack<int> stack) => stack.TryPop(out var value) ? value : 0;

                               public static Func<int> Top(Score score) => score.Pop;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_KeysAndPositionsOfKeyedCollection_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static string Key(KeyedCollection<string, string> values, string key)
                                   => values.Contains(key) ? {|WD8302:values[key]|} : "";

                               public static string Position(KeyedCollection<string, string> values, int index)
                                   => {|WD8302:values[index]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArrayStringAndSpanIndexAndRangeReads_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int One(int[] values) => {|WD8302:values[0]|};

                               public static int Matrix(int[,] values) => {|WD8302:values[0, 0]|};

                               public static int FromEnd(List<int> values, Index index) => {|WD8302:values[index]|};

                               public static int[] Slice(int[] values, Range range) => {|WD8302:values[range]|};

                               public static char Char(string text) => {|WD8302:text[^1]|};

                               public static char? Maybe(string? text) => {|WD8302:text?[0]|};

                               public static string Slice(string text) => {|WD8302:text[1..]|};

                               public static Span<int> Slice(Span<int> values) => {|WD8302:values[1..]|};

                               public static int Value(ReadOnlySpan<int> values) => {|WD8302:values[0]|};

                               public static int ReadAndWrite(int[] values)
                               {
                                   {|WD8302:values[0]|}++;
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PositionalWritesOnly_Reports()
    {
        // A write checks the index before it assigns, and before the call that takes the element as an out argument.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Writes
                           {
                               public static int Set(int[] xs, Span<int> span, List<int> list)
                               {
                                   {|WD8302:xs[0]|} = 1;
                                   ({|WD8302:xs[1]|}, {|WD8302:span[0]|}, {|WD8302:list[0]|}) = (2, 3, 4);
                                   Arg(out {|WD8302:xs[2]|});
                                   return 0;

                                   static void Arg(out int value) => value = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EveryFormOfAPositionalWrite_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Forms
                           {
                               public static int[] Assignment(int[] slots, int value)
                               {
                                   {|WD8302:slots[0]|} = value;
                                   return slots;
                               }

                               public static int[] CompoundAssignment(int[] slots, int value)
                               {
                                   {|WD8302:slots[0]|} += value;
                                   return slots;
                               }

                               public static int[] Increment(int[] slots)
                               {
                                   {|WD8302:slots[0]|}++;
                                   ++{|WD8302:slots[1]|};
                                   return slots;
                               }

                               public static int[] Decrement(int[] slots)
                               {
                                   {|WD8302:slots[0]|}--;
                                   --{|WD8302:slots[1]|};
                                   return slots;
                               }

                               public static int[] RefArgument(int[] slots)
                               {
                                   Bump(ref {|WD8302:slots[0]|});
                                   return slots;
                               }

                               public static bool OutArgument(int[] slots, string text)
                                   => int.TryParse(text, CultureInfo.InvariantCulture, out {|WD8302:slots[0]|});

                               public static int[] FromEnd(int[] slots, int value)
                               {
                                   {|WD8302:slots[^1]|} = value;
                                   return slots;
                               }

                               public static List<int> FromEndOfAList(List<int> slots, int value)
                               {
                                   {|WD8302:slots[^1]|} = value;
                                   return slots;
                               }

                               public static string?[] CoalescingAssignment(string?[] names)
                               {
                                   {|WD8302:names[0]|} ??= "";
                                   return names;
                               }

                               public static int[] Deconstruction(int[] slots)
                               {
                                   ({|WD8302:slots[0]|}, {|WD8302:slots[1]|}) = (1, 2);
                                   return slots;
                               }

                               public static int[]? NullConditional(int[]? slots)
                               {
                                   {|WD8302:slots?[0]|} = 1;
                                   return slots;
                               }

                               public static List<int> IndexerInitializer() => new() { {|WD8302:[0]|} = 5 };

                               private static void Bump(ref int slot) => slot++;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PositionalWriteThroughEachCollectionType_Reports()
    {
        // Measured on 2026-12-04 with SDK 11.0.100: each of these writes throws for an empty collection.
        return VerifyAsync("""
                           using System;
                           using System.Collections;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Collections.ObjectModel;
                           using System.Collections.Specialized;

                           [Ward.FunctionalCore]
                           public static class Types
                           {
                               public static int OfArray(int[] values) => {|WD8302:values[0]|} = 1;

                               public static int OfMatrix(int[,] values) => {|WD8302:values[0, 0]|} = 1;

                               public static int OfSpan(Span<int> values) => {|WD8302:values[0]|} = 1;

                               public static int OfList(List<int> values) => {|WD8302:values[0]|} = 1;

                               public static int OfListInterface(IList<int> values) => {|WD8302:values[0]|} = 1;

                               public static object OfUntypedListInterface(IList values) => {|WD8302:values[0]|} = 1;

                               public static object OfArrayList(ArrayList values) => {|WD8302:values[0]|} = 1;

                               public static bool OfBitArray(BitArray values) => {|WD8302:values[0]|} = true;

                               public static int OfArrayBuilder(ImmutableArray<int>.Builder values) => {|WD8302:values[0]|} = 1;

                               public static int OfListBuilder(ImmutableList<int>.Builder values) => {|WD8302:values[0]|} = 1;

                               public static int OfCollection(Collection<int> values) => {|WD8302:values[0]|} = 1;

                               public static int OfObservableCollection(ObservableCollection<int> values) => {|WD8302:values[0]|} = 1;

                               public static string OfKeyedCollection(KeyedCollection<string, string> values) => {|WD8302:values[0]|} = "a";

                               public static string OfStringCollection(StringCollection values) => {|WD8302:values[0]|} = "a";

                               public static object OfOrderedDictionary(OrderedDictionary values) => {|WD8302:values[0]|} = 1;

                               public static object OfOrderedDictionaryInterface(IOrderedDictionary values) => {|WD8302:values[0]|} = 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PositionalWriteMessage_Reports()
    {
        const string rest =
            "; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)";
        const string write =
            "'this[]' fails for some inputs; instead of 'this[]': check the index against Length or Count first, or guard the write with a list pattern" + rest;
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Slots
                           {
                               public static int Read(int[] slots) => {|#0:slots[0]|};

                               public static int Write(int[] slots, int value) => {|#1:slots[0]|} = value;

                               public static int ReadAndWrite(int[] slots) => {|#2:slots[0]|}++;

                               public static bool Out(int[] slots) => Set(out {|#3:slots[0]|});

                               private static bool Set(out int slot) => (slot = 1) > 0;
                           }
                           """,
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(0)
                .WithMessage("'this[]' fails for some inputs; instead of 'this[]': a list pattern, or check the index against Length or Count first" + rest),
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error).WithLocation(1).WithMessage(write),
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error).WithLocation(2).WithMessage(write),
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error).WithLocation(3).WithMessage(write));
    }

    [TestMethod]
    public Task WD8302_GuardedPositionalWrites_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Guarded
                           {
                               public static int[] Loop(int[] slots)
                               {
                                   for (var i = 0; i < slots.Length; i++)
                                       slots[i] = i;

                                   return slots;
                               }

                               public static int[] IndexTest(int[] slots, int index, int value)
                               {
                                   if (index >= 0 && index < slots.Length)
                                       slots[index] = value;

                                   return slots;
                               }

                               public static int[] ListPattern(int[] slots, int value)
                               {
                                   if (slots is [_, ..])
                                       slots[0] = value;

                                   return slots;
                               }

                               public static int[] LengthTest(int[] slots, int value)
                               {
                                   if (slots.Length > 0)
                                       slots[0] = value;

                                   return slots;
                               }

                               public static int[] EveryFormAfterOneTest(int[] slots, int value)
                               {
                                   if (slots.Length < 2)
                                       return slots;

                                   slots[0] = value;
                                   slots[1] += value;
                                   slots[^1]++;
                                   --slots[^2];
                                   (slots[0], slots[1]) = (slots[1], slots[0]);
                                   Bump(ref slots[1]);
                                   return slots;
                               }

                               public static bool OutArgument(int[] slots, string text)
                                   => slots.Length > 0 && int.TryParse(text, CultureInfo.InvariantCulture, out slots[0]);

                               public static string?[] CoalescingAssignment(string?[] names)
                               {
                                   if (names is [_, ..])
                                       names[0] ??= "";

                                   return names;
                               }

                               public static Span<int> OfSpan(Span<int> slots, int value)
                               {
                                   if (!slots.IsEmpty)
                                       slots[0] = value;

                                   return slots;
                               }

                               public static List<int> OfList(List<int> slots, int index, int value)
                               {
                                   if ((uint)index < (uint)slots.Count)
                                       slots[index] = value;

                                   return slots;
                               }

                               public static List<int> LoopOverAList(List<int> slots)
                               {
                                   for (var i = 0; i < slots.Count; i++)
                                       slots[i] = slots[i] * 2;

                                   return slots;
                               }

                               public static List<int> TwoWritesToAListInOneDeconstruction(List<int> slots)
                               {
                                   if (slots.Count >= 2)
                                       (slots[0], slots[1]) = (1, 2);

                                   return slots;
                               }

                               public static int[]? NullConditional(int[]? slots, int value)
                               {
                                   if (slots?.Length > 0)
                                       slots[0] = value;

                                   return slots;
                               }

                               private static void Bump(ref int slot) => slot++;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArrayOfCreatedSize_NoReport()
    {
        // A local that holds an array from its only assignment has the size its creation states.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Created
                           {
                               public static int[] Pair(int x, int y)
                               {
                                   var pair = new int[2];
                                   pair[0] = x;
                                   pair[1] = y;
                                   return pair;
                               }

                               public static int ReadOfPair()
                               {
                                   var pair = new int[2];
                                   return pair[0] + pair[^2];
                               }

                               public static int[] CollectionExpression()
                               {
                                   int[] values = [1, 2];
                                   values[1] = 3;
                                   return values;
                               }

                               public static int[] Initializers()
                               {
                                   var listed = new[] { 1, 2 };
                                   int[] braced = { 3 };
                                   var sized = new int[3] { 4, 5, 6 };
                                   listed[1] = braced[0];
                                   sized[2] += listed[0];
                                   return sized;
                               }

                               public static int[] SizedByALength(ImmutableArray<int> values)
                               {
                                   var result = new int[values.Length];
                                   for (var i = 0; i < values.Length; i++)
                                       result[i] = values[i] * 2;

                                   return result;
                               }

                               public static int[] SizedByAParameter(int count)
                               {
                                   if (count < 0)
                                       return [];

                                   var result = new int[count];
                                   for (var i = 0; i < count; i++)
                                       result[i] = i;

                                   return result;
                               }

                               public static int[] SizedWithAnOffset(int count, int last)
                               {
                                   if (count < 0)
                                       return [];

                                   var result = new int[count + 1];
                                   result[count] = last;
                                   return result;
                               }

                               public static int[][] Rows(int width)
                               {
                                   if (width < 0)
                                       return [];

                                   var rows = new int[2][];
                                   rows[0] = new int[width];
                                   rows[1] = [];
                                   return rows;
                               }

                               public static int[] Histogram(string text)
                               {
                                   var counts = new int[26];
                                   foreach (var letter in text)
                                       if (letter >= 'a' && letter <= 'z')
                                           counts[letter - 'a']++;

                                   return counts;
                               }

                               public static int ThroughASpan()
                               {
                                   Span<int> pair = new int[2];
                                   pair[1] = 3;
                                   return pair[1];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizeOperandChangedAfterTheCreation_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Created
                           {
                               public static int ParameterWrittenAgain(int count)
                               {
                                   if (count < 0)
                                       return 0;

                                   var slots = new int[count];
                                   count = 3;
                                   return count > 2 ? {|WD8302:slots[2]|} : 0;
                               }

                               public static int ListGrewSince(List<int> values)
                               {
                                   var slots = new int[values.Count];
                                   values.Add(1);
                                   return values.Count > 0 ? {|WD8302:slots[0]|} : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArrayWhoseCreatedSizeLeavesTheIndexOpen_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Created
                           {
                               public static int[] PastTheEnd(int x)
                               {
                                   var pair = new int[2];
                                   {|WD8302:pair[2]|} = x;
                                   return pair;
                               }

                               public static int[] Empty(int x)
                               {
                                   int[] none = [];
                                   {|WD8302:none[0]|} = x;
                                   return none;
                               }

                               public static int[] SizeThatMayBeZero(int count, int x)
                               {
                                   if (count < 0)
                                       return [];

                                   var slots = new int[count];
                                   {|WD8302:slots[0]|} = x;
                                   return slots;
                               }

                               public static int[] AssignedAgain(int[] other, int x)
                               {
                                   var pair = new int[2];
                                   pair = other;
                                   {|WD8302:pair[0]|} = x;
                                   return pair;
                               }

                               public static int ThroughARefLocal(int[] other)
                               {
                                   var pair = new int[2];
                                   ref var alias = ref pair;
                                   alias = other;
                                   return {|WD8302:pair[0]|};
                               }

                               public static int[] SizeChangedAfterTheCreation(int count)
                               {
                                   if (count < 0)
                                       return [];

                                   var slots = new int[count];
                                   count++;
                                   for (var i = 0; i < count; i++)
                                       {|WD8302:slots[i]|} = i;

                                   return slots;
                               }

                               public static int[] WithASpread(ImmutableArray<int> values, int x)
                               {
                                   int[] copy = [.. values, 0];
                                   {|WD8302:copy[1]|} = x;
                                   return copy;
                               }

                               public static int[] FromACall(ImmutableArray<int> values, int x)
                               {
                                   var slots = values.ToArray();
                                   {|WD8302:slots[0]|} = x;
                                   return slots;
                               }

                               public static int[] OneOfTwo(bool wide, int x)
                               {
                                   var slots = wide ? new int[2] : new int[1];
                                   {|WD8302:slots[1]|} = x;
                                   return slots;
                               }

                               public static int OfASortedSet()
                               {
                                   ImmutableSortedSet<int> set = [1, 2, 2];
                                   return {|WD8302:set[2]|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_KeyedWritesWithAnIntKeyAndBitMasks_NoReport()
    {
        // Measured on 2026-12-04 with SDK 11.0.100: a keyed write adds or replaces, and BitVector32 takes any mask.
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Collections.Specialized;

                           [Ward.FunctionalCore]
                           public static class Keyed
                           {
                               public static Dictionary<int, string> OfDictionary(Dictionary<int, string> names)
                               {
                                   names[5] = "five";
                                   return names;
                               }

                               public static SortedList<int, string> OfSortedList(SortedList<int, string> names)
                               {
                                   names[5] = "five";
                                   return names;
                               }

                               public static ImmutableDictionary<int, string> OfBuilder(ImmutableDictionary<int, string>.Builder names)
                               {
                                   names[5] = "five";
                                   return names.ToImmutable();
                               }

                               public static int OfAlternateLookup(Dictionary<string, int>.AlternateLookup<int> byLength) => byLength[3] = 1;

                               public static bool OfBitMask(BitVector32 flags, int mask)
                               {
                                   flags[mask] = true;
                                   return flags[mask];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_AlternateLookupReadWithAnIntKey_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Keyed
                           {
                               public static int Read(Dictionary<string, int>.AlternateLookup<int> byLength) => {|WD8302:byLength[3]|};

                               public static int ReadAndWrite(Dictionary<string, int>.AlternateLookup<int> byLength) => {|WD8302:byLength[3]|} += 1;

                               public static int Frozen(FrozenDictionary<string, int>.AlternateLookup<int> byLength) => {|WD8302:byLength[3]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WriteIntoAFreshArrayBetweenTestAndUse_NoReport()
    {
        // The array is the member's own: its only other uses are element accesses, a spread and its return.
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Mark(List<int> values)
                               {
                                   var seen = new bool[1];
                                   if (values.Count == 0)
                                       return 0;

                                   seen[0] = true;
                                   return values[0];
                               }

                               public static ImmutableArray<int> FromAResizableSource(IReadOnlyList<int> values)
                               {
                                   var result = new int[values.Count];
                                   for (var i = 0; i < values.Count; i++)
                                       result[i] = values[i] * 2;

                                   return [.. result];
                               }

                               public static int[] WithAHoistedCount(List<int> values)
                               {
                                   var count = values.Count;
                                   var result = new int[count];
                                   for (var i = 0; i < count; i++)
                                       result[i] = values[i];

                                   return result;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ChangeBetweenTestAndPositionalWrite_Reports()
    {
        // A write is guarded as a read is: a mutating change between the test and the write takes the guard away. The
        // setter checks the index after the right side, so slots.Remove(0) there lies between the test and that check.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static List<int> Cleared(List<int> slots)
                               {
                                   if (slots.Count > 0)
                                   {
                                       slots.Clear();
                                       {|WD8302:slots[0]|} = 1;
                                   }

                                   return slots;
                               }

                               public static List<int> SecondWriteToAList(List<int> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} = slots.Remove(0) ? 1 : 0;
                                       {|WD8302:slots[1]|} = 2;
                                   }

                                   return slots;
                               }

                               public static int ArrayHandedToACall(IReadOnlyList<int> values)
                               {
                                   var seen = new bool[1];
                                   Keep(seen);
                                   if (values.Count == 0)
                                       return 0;

                                   seen[0] = true;
                                   return {|WD8302:values[0]|};
                               }

                               public static int[] IndexWrittenBetween(int[] slots, int index)
                               {
                                   if (index >= 0 && index < slots.Length)
                                   {
                                       index++;
                                       {|WD8302:slots[index]|} = 1;
                                   }

                                   return slots;
                               }

                               private static bool Keep(bool[] seen) => seen.Length > 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ChangeInTheRightSideOfAPositionalWrite_Reports()
    {
        // A setter checks the index when it runs: after the right side of =, op= and ??=, and after the whole right side
        // of a deconstruction. A change there lies between the test and that check (measured 2026-12-05 with SDK
        // 11.0.100, PartialUseGuardsTests.SetterChecksTheIndexAfterTheRightSide).
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class RightSide
                           {
                               public static List<int> Assigned(List<int> slots)
                               {
                                   if (slots.Count >= 1)
                                       {|WD8302:slots[0]|} = slots.Remove(0) ? 1 : 2;

                                   return slots;
                               }

                               public static List<string?> Coalesced(List<string?> slots)
                               {
                                   if (slots.Count >= 1)
                                       {|WD8302:slots[0]|} ??= slots.Remove(null) ? "a" : "b";

                                   return slots;
                               }

                               public static List<int> Compound(List<int> slots)
                               {
                                   if (slots.Count >= 1)
                                       {|WD8302:slots[0]|} += slots.Remove(0) ? 1 : 2;

                                   return slots;
                               }

                               public static List<int> Deconstructed(List<int> slots)
                               {
                                   if (slots.Count >= 2)
                                       ({|WD8302:slots[0]|}, {|WD8302:slots[1]|}) = (1, slots.Remove(0) ? 2 : 3);

                                   return slots;
                               }

                               public static List<int> LastBySize(List<int> slots)
                               {
                                   if (slots.Count > 0)
                                       {|WD8302:slots[slots.Count - 1]|} = slots.Remove(0) ? 1 : 2;

                                   return slots;
                               }

                               public static List<int> LastFromEnd(List<int> slots)
                               {
                                   if (slots.Count > 0)
                                       {|WD8302:slots[^1]|} = slots.Remove(0) ? 1 : 2;

                                   return slots;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_RightSideThatKeepsTheSize_NoReport()
    {
        // Nothing in these right sides changes the size of the list that the setter checks: reads, a plain element write,
        // a change to a fresh local, and a change to another collection while the written one is an array.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class RightSide
                           {
                               public static List<int> Swapped(List<int> slots)
                               {
                                   if (slots.Count >= 2)
                                       (slots[0], slots[1]) = (slots[1], slots[0]);

                                   return slots;
                               }

                               public static List<int> FromItsOwnElements(List<int> slots)
                               {
                                   if (slots.Count >= 2)
                                       slots[0] = slots[1] + slots.Count;

                                   return slots;
                               }

                               public static List<int> ChainedWrites(List<int> slots)
                               {
                                   if (slots.Count >= 2)
                                       slots[0] = slots[1] = 5;

                                   return slots;
                               }

                               public static List<int> ScratchChanged(List<int> slots, int value)
                               {
                                   var scratch = new List<int> { value };
                                   if (slots.Count >= 1)
                                       slots[0] = scratch.Remove(value) ? 1 : 2;

                                   return slots;
                               }

                               public static int[] ArrayKeepsItsSize(int[] slots, List<int> other)
                               {
                                   if (slots.Length >= 1)
                                       slots[0] = other.Remove(0) ? 1 : 2;

                                   return slots;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StoreIntoAnArrayThatADerivedArrayCanStandFor_Reports()
    {
        // Arrays of reference types are covariant: an object[] can be a string[], and a store or a writable reference
        // checks the element type (measured 2026-12-05 with SDK 11.0.100,
        // PartialUseGuardsTests.CovariantArrayChecksEveryWritableElement). The index is guarded in every member.
        return VerifyAsync("""
                           #nullable enable
                           using System.Collections.Generic;
                           using System.Linq;

                           public interface IShape;

                           public class Shape : IShape;

                           [Ward.FunctionalCore]
                           public static class Covariant
                           {
                               public static object[] Assigned(object[] slots, object value)
                               {
                                   if (slots.Length >= 1)
                                       {|WD8302:slots[0]|} = value;

                                   return slots;
                               }

                               public static IShape[] Implementing(IShape[] shapes, IShape shape)
                               {
                                   if (shapes.Length >= 1)
                                       {|WD8302:shapes[0]|} = shape;

                                   return shapes;
                               }

                               public static Shape[] Deriving(Shape[] shapes, Shape shape)
                               {
                                   if (shapes.Length >= 1)
                                       {|WD8302:shapes[0]|} = shape;

                                   return shapes;
                               }

                               public static object[][] Nested(object[][] rows)
                               {
                                   if (rows.Length >= 1)
                                       {|WD8302:rows[0]|} = new object[1];

                                   return rows;
                               }

                               public static T[] Generic<T>(T[] items, T item)
                               {
                                   if (items.Length >= 1)
                                       {|WD8302:items[0]|} = item;

                                   return items;
                               }

                               public static System.ValueType[] Boxed(System.ValueType[] values, System.ValueType value)
                               {
                                   if (values.Length >= 1)
                                       {|WD8302:values[0]|} = value;

                                   return values;
                               }

                               public static object[] FromEnd(object[] slots, object value)
                               {
                                   if (slots.Length >= 1)
                                       {|WD8302:slots[^1]|} = value;

                                   return slots;
                               }

                               public static object?[] Coalesced(object?[] slots, object value)
                               {
                                   if (slots.Length >= 1)
                                       {|WD8302:slots[0]|} ??= value;

                                   return slots;
                               }

                               public static object[] Concatenated(object[] slots)
                               {
                                   if (slots.Length >= 1)
                                       {|WD8302:slots[0]|} += "!";

                                   return slots;
                               }

                               public static object[] Deconstructed(object[] slots, object first, object second)
                               {
                                   if (slots.Length >= 2)
                                       ({|WD8302:slots[0]|}, {|WD8302:slots[1]|}) = (first, second);

                                   return slots;
                               }

                               public static bool OutArgument(object[] slots) => slots.Length >= 1 && Make(out {|WD8302:slots[0]|});

                               public static bool RefArgument(object[] slots) => slots.Length >= 1 && Touch(ref {|WD8302:slots[0]|});

                               public static object RefLocal(object[] slots)
                               {
                                   if (slots.Length == 0)
                                       return 0;

                                   ref var first = ref {|WD8302:slots[0]|};
                                   return first;
                               }

                               public static ref object RefReturn(object[] slots, ref object fallback)
                               {
                                   if (slots.Length > 0)
                                       return ref {|WD8302:slots[0]|};

                                   return ref fallback;
                               }

                               public static object RefAssigned(object[] slots, object fallback)
                               {
                                   ref var target = ref fallback;
                                   if (slots.Length > 0)
                                       target = ref {|WD8302:slots[0]|};

                                   return target;
                               }

                               public static object[] CreatedAsAnotherType(object value)
                               {
                                   object[] texts = new string[1];
                                   {|WD8302:texts[0]|} = value;
                                   return texts;
                               }

                               public static string[] CastAfterTheCreation(object value)
                               {
                                   var names = new string[1];
                                   {|WD8302:((object[])names)[0]|} = value;
                                   return names;
                               }

                               public static object[] FromACall(IEnumerable<object> values, object value)
                               {
                                   var copy = values.ToArray();
                                   if (copy.Length > 0)
                                       {|WD8302:copy[0]|} = value;

                                   return copy;
                               }

                               private static bool Make(out object value)
                               {
                                   value = 1;
                                   return true;
                               }

                               private static bool Touch(ref object value) => value is not null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StoreIntoAnArrayOfExactlyItsElementType_NoReport()
    {
        // An array that the member creates with the local's own type, an array of a sealed or value type, a null store,
        // a read, an in argument and a ref readonly local meet no element type check.
        return VerifyAsync("""
                           #nullable enable
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Exact
                           {
                               public static object[] Created(object first, object second)
                               {
                                   var pair = new object[2];
                                   pair[0] = first;
                                   pair[1] = second;
                                   return pair;
                               }

                               public static object[] Listed(object first, object second)
                               {
                                   object[] pair = [first, first];
                                   pair[1] = second;
                                   return pair;
                               }

                               public static object[] Initialized(object value)
                               {
                                   var row = new object[] { value, value };
                                   row[0] = value;
                                   return row;
                               }

                               public static object[] Copied(IEnumerable<object> values, object value)
                               {
                                   object[] copy = [.. values];
                                   if (copy.Length > 0)
                                       copy[0] = value;

                                   return copy;
                               }

                               public static string[] Sealed(string[] names, string name)
                               {
                                   if (names.Length > 0)
                                       names[0] = name;

                                   return names;
                               }

                               public static int[] Values(int[] numbers)
                               {
                                   if (numbers.Length > 0)
                                       numbers[0] = 1;

                                   return numbers;
                               }

                               public static T[] Structs<T>(T[] items, T item) where T : struct
                               {
                                   if (items.Length > 0)
                                       items[0] = item;

                                   return items;
                               }

                               public static System.Enum[] Enums(System.Enum[] days, System.Enum day)
                               {
                                   if (days.Length > 0)
                                       days[0] = day;

                                   return days;
                               }

                               public static object?[] Cleared(object?[] slots)
                               {
                                   if (slots.Length > 0)
                                       slots[0] = null;

                                   return slots;
                               }

                               public static object Read(object[] slots) => slots.Length > 0 ? slots[0] : 0;

                               public static bool InArgument(object[] slots) => slots.Length > 0 && Peek(in slots[0]);

                               public static object ReadOnlyReference(object[] slots)
                               {
                                   if (slots.Length == 0)
                                       return 0;

                                   ref readonly var first = ref slots[0];
                                   return first;
                               }

                               private static bool Peek(in object value) => value is string;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StoreIntoAReadonlyFieldCreatedWithItsType_NoReport()
    {
        // A readonly field receives values only in its initializer and in the constructors and init accessors of its
        // type; when each of them creates an array of exactly the field's type, so is the array behind the field. The
        // forms of 2026-12-05 in RefTrace's neighbours (TypeCache) and nami (DuckDbStore) are the first two.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public sealed class Cache
                           {
                               private readonly object?[] _cache;

                               public Cache(ushort size) => _cache = new object?[size];

                               public object? Set(int index, object value)
                               {
                                   if (index < 0 || index >= _cache.Length)
                                       return null;

                                   _cache[index] = value;
                                   return value;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Workers
                           {
                               private static readonly object[] Shared = new object[4];
                               private readonly Task[] _tasks;
                               private readonly IComparable[] _keys = [];
                               private readonly object[] _listed;
                               private readonly object[] _inited = new object[1];

                               public Workers(ushort count, IEnumerable<object> values, bool none)
                               {
                                   if (none)
                                       _tasks = [];
                                   else
                                       _tasks = new Task[count];

                                   for (var i = 0; i < _tasks.Length; i++)
                                       _tasks[i] = Task.CompletedTask;

                                   _listed = [.. values];
                                   if (_listed.Length > 0)
                                       _listed[0] = count;
                               }

                               public object Inited
                               {
                                   init => _inited = new object[] { value };
                               }

                               public IComparable[] Keys(IComparable key)
                               {
                                   if (_keys.Length > 0)
                                       _keys[0] = key;

                                   return _keys;
                               }

                               public static object[] Pool(object value)
                               {
                                   if (Shared.Length > 0)
                                       Shared[0] = value;

                                   return Shared;
                               }

                               public object[] Initialized(object value)
                               {
                                   if (_inited.Length > 0)
                                       _inited[0] = value;

                                   return _inited;
                               }

                               public Span<object> View() => new Span<object>(_listed);
                           }

                           [Ward.FunctionalCore]
                           public struct Row
                           {
                               private readonly object[] _cells;

                               public Row(ushort size) => _cells = new object[size];

                               public Row Replace(Row other)
                               {
                                   this = other;
                                   if (_cells.Length > 0)
                                       _cells[0] = other;

                                   return this;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Generic<T> where T : class
                           {
                               private readonly T[] _items;

                               public Generic(ushort size) => _items = new T[size];

                               public T[] Put(T item)
                               {
                                   if (_items.Length > 0)
                                       _items[0] = item;

                                   return _items;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StoreIntoAReadonlyFieldNotProvenCreatedWithItsType_Reports()
    {
        // A field that is not readonly, or a readonly field that receives a value from elsewhere, an array of another
        // type, a value through out, a deconstruction or a ref local can hold an array of a derived element type. The deconstruction from a tuple literal stores an exact array and still
        // reports: the fact reads plain assignments only.
        return VerifyAsync("""
                           #nullable enable
                           [Ward.FunctionalCore]
                           public sealed class Holders
                           {
                               private readonly object[] _given;
                               private readonly object[] _derived = new string[1];
                               private readonly object[] _twice = new object[1];
                               private readonly object[] _out;
                               private readonly object[] _pair;
                               private readonly object[] _aliased = new object[1];
                               private object[] _writable = new object[1];

                               public Holders(object[] given, object[] other)
                               {
                                   _given = given;
                                   if (given.Length > 0)
                                       _twice = other;

                                   Make(out _out);
                                   (_pair, _) = (new object[1], 0);
                                   ref var alias = ref _aliased;
                                   alias = other;
                               }

                               public object[] Given(object value)
                               {
                                   if (_given.Length > 0)
                                       {|WD8302:_given[0]|} = value;

                                   return _given;
                               }

                               public object[] Derived(object value)
                               {
                                   if (_derived.Length > 0)
                                       {|WD8302:_derived[0]|} = value;

                                   return _derived;
                               }

                               public object[] Twice(object value)
                               {
                                   if (_twice.Length > 0)
                                       {|WD8302:_twice[0]|} = value;

                                   return _twice;
                               }

                               public object[] Out(object value)
                               {
                                   if (_out.Length > 0)
                                       {|WD8302:_out[0]|} = value;

                                   return _out;
                               }

                               public object[] Pair(object value)
                               {
                                   if (_pair.Length > 0)
                                       {|WD8302:_pair[0]|} = value;

                                   return _pair;
                               }

                               public object[] Aliased(object value)
                               {
                                   if (_aliased.Length > 0)
                                       {|WD8302:_aliased[0]|} = value;

                                   return _aliased;
                               }

                               public object[] Writable(object value)
                               {
                                   var slots = _writable;
                                   if (slots.Length > 0)
                                       {|WD8302:slots[0]|} = value;

                                   return slots;
                               }

                               public System.Span<object> View() => new System.{|WD8302:Span|}<object>(_given);

                               private static void Make(out object[] made) => made = new object[1];
                           }
                           """);
    }

    [TestMethod]
    public async Task WD8302_ReadonlyFieldOfAPartialTypeOrAnotherAssembly_Reports()
    {
        // The fact reads every file that declares the field's type: Split assigns an exact array in its other file and
        // stays silent, Leaky assigns a parameter there and reports. A field of a referenced assembly has no
        // declarations to read and reports even when every value is a creation.
        await WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302", [
            ("Part1.cs", """
                         [Ward.FunctionalCore]
                         public sealed partial class Split
                         {
                             private readonly object[] _cells = new object[2];

                             public object[] Put(object value)
                             {
                                 if (_cells.Length > 0)
                                     _cells[0] = value;

                                 return _cells;
                             }
                         }

                         [Ward.FunctionalCore]
                         public sealed partial class Leaky
                         {
                             private readonly object[] _cells = new object[2];

                             public object[] Put(object value)
                             {
                                 if (_cells.Length > 0)
                                     {|WD8302:_cells[0]|} = value;

                                 return _cells;
                             }
                         }
                         """),
            ("Part2.cs", """
                         public sealed partial class Split
                         {
                             public Split(bool large) { if (large) _cells = new object[8]; }
                         }

                         public sealed partial class Leaky
                         {
                             public Leaky(object[] cells) => _cells = cells;
                         }
                         """)
        ], null, testContext.CancellationToken);

        await WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8302", """
            [Ward.FunctionalCore]
            public static class User
            {
                public static object[] Put(Library.Holder holder, object value)
                {
                    if (holder.Cells.Length > 0)
                        {|WD8302:holder.Cells[0]|} = value;

                    return holder.Cells;
                }
            }
            """, """
            namespace Library;

            public sealed class Holder
            {
                public readonly object[] Cells = new object[2];
            }
            """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8302_CovariantStoreMessage_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Slots
                           {
                               public static object[] Write(object[] slots, object value)
                               {
                                   if (slots.Length > 0)
                                       {|#0:slots[0]|} = value;

                                   return slots;
                               }
                           }
                           """,
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(0)
                .WithMessage("'this[]' fails for some inputs; instead of 'this[]': write into an array that this member creates with new T[n], an array initializer or a collection expression, or that a readonly field of its type receives only from such creations, or build an ImmutableArray<T>, since an array of a derived element type throws ArrayTypeMismatchException for a value of another type; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"));
    }

    [TestMethod]
    public Task WD8302_FloatingPointVectorDivision_NoReport()
    {
        // floating(T): Vector<float> and Vector<double> divide by zero to an infinity or NaN and throw nothing (measured
        // 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.VectorDivision_FloatingPointByZeroThrowsNothing).
        return VerifyAsync("""
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Scaling
                           {
                               public static Vector<double> Divided(Vector<double> values, double divisor) => Vector.Divide(values, divisor);

                               public static Vector<double> DividedByLanes(Vector<double> values, Vector<double> divisors) => Vector.Divide(values, divisors);

                               public static Vector<float> Operator(Vector<float> values, float divisor) => values / divisor;

                               public static Vector<float> OperatorByLanes(Vector<float> values, Vector<float> divisors) => values / divisors;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IntegerOrOpenVectorDivision_Reports()
    {
        return VerifyAsync("""
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Scaling
                           {
                               public static Vector<int> DividedByLanes(Vector<int> values, Vector<int> divisors) => Vector.{|WD8302:Divide|}(values, divisors);

                               public static Vector<long> OperatorByLanes(Vector<long> values, Vector<long> divisors) => values {|WD8302:/|} divisors;

                               public static Vector<T> Generic<T>(Vector<T> values, T divisor) where T : struct => Vector.{|WD8302:Divide|}(values, divisor);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DynamicCompoundElementWrite_Reports()
    {
        // A dynamic += or ++ binds its operator at run time, and a user-defined operator can change the list (measured
        // 2026-12-05 with SDK 11.0.100, PartialUseGuardsTests.DynamicCompoundRunsAUserOperatorThatShrinksTheList), so it
        // ends the size test as a user-defined compound operator does. The operator runs between the access and the
        // setter, so the write itself reports as well (MINOR T12 of the 0.13.0 review).
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class DynamicElementWrite
                           {
                               public static object Compound(List<dynamic> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} += 1;
                                       return {|WD8302:slots[1]|};
                                   }

                                   return 0;
                               }

                               public static object Increment(List<dynamic> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|}++;
                                       return {|WD8302:slots[1]|};
                                   }

                                   return 0;
                               }

                               public static object DynamicStep(List<int> slots, dynamic step)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} += step;
                                       return {|WD8302:slots[1]|};
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DynamicElementAssignment_NoReport()
    {
        // A plain = into a List<dynamic> runs the list's setter alone and leaves the size test standing.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class DynamicElementWrite
                           {
                               public static object Assigned(List<dynamic> slots, dynamic value)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = value;
                                       return slots[1];
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SpanOrMemoryOverAnArrayOfExactlyItsType_NoReport()
    {
        // exact(array): an array of a value type, of a sealed class or created by the member with its own type is no
        // array of a derived element type, so a span or memory over it throws no ArrayTypeMismatchException (measured
        // 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.WritableSpanOverACovariantArray_Measure).
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Views
                           {
                               public static Span<int> Numbers(int[] numbers) => new Span<int>(numbers);

                               public static Memory<string> Names(string[] names) => new Memory<string>(names);

                               public static int Created(object value)
                               {
                                   var cells = new object[2];
                                   var span = new Span<object>(cells);
                                   return span.Length;
                               }

                               public static int ConvertedFromCreated(object value)
                               {
                                   var created = new object[2];
                                   Span<object> cells = created;
                                   return cells.Length;
                               }

                               public static Span<string> NamesAsSpan(string[] names) => names.AsSpan();

                               public static Span<int> Tail(int[] numbers) => numbers.Length >= 1 ? numbers.AsSpan(1) : default;

                               public static Memory<int> Middle(int[] numbers) => numbers.Length >= 3 ? numbers.AsMemory(1, 1) : default;

                               public static Span<int> Whole(int[] numbers) => new Span<int>(numbers, 0, numbers.Length);

                               public static Memory<DayOfWeek> Days(DayOfWeek[] days) => new Memory<DayOfWeek>(days, 0, days.Length);

                               public static Span<int> Converted(int[] numbers)
                               {
                                   Span<int> span = numbers;
                                   return span;
                               }

                               public static Memory<string> ConvertedToMemory(string[] names)
                               {
                                   Memory<string> memory = names;
                                   return memory;
                               }

                               public static ReadOnlySpan<object> ReadOnly(object[] values)
                               {
                                   ReadOnlySpan<object> view = values;
                                   return view;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SpanOrMemoryOverAnArrayThatADerivedArrayCanStandFor_Reports()
    {
        // A writable span or memory over an object[] that is a string[] throws ArrayTypeMismatchException (measured
        // 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.WritableSpanOverACovariantArray_Measure).
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Views
                           {
                               public static Span<object> Constructed(object[] values) => new {|WD8302:Span|}<object>(values);

                               public static Memory<object> ConstructedMemory(object[] values) => new {|WD8302:Memory|}<object>(values);

                               public static Span<T> Generic<T>(T[] items) => new {|WD8302:Span|}<T>(items);

                               public static Span<object> Tail(object[] values) => values.Length >= 1 ? values.{|WD8302:AsSpan|}(1) : default;

                               public static Span<object> Whole(object[] values) => values.{|WD8302:AsSpan|}();

                               public static Memory<object> WholeMemory(object[] values) => values.{|WD8302:AsMemory|}();

                               public static Span<object> Converted(object[] values)
                               {
                                   Span<object> span = {|WD8302:values|};
                                   return span;
                               }

                               public static Memory<object> ConvertedToMemory(object[] values)
                               {
                                   Memory<object> memory = {|WD8302:values|};
                                   return memory;
                               }

                               public static Span<int> OutOfRange(int[] numbers, int start) => new {|WD8302:Span|}<int>(numbers, start, 1);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_HeldSizeWithAFractionalOffset_Reports()
    {
        // A decimal local that holds values.Length - 0.5m is -0.5m for an empty array, so Math.Clamp(0m, 0m, max)
        // throws ArgumentException (measured 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.Review013_Measure).
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class DecimalHeld
                           {
                               public static decimal ClampMinus(int[] values)
                               {
                                   decimal max = values.Length - 0.5m;
                                   return Math.{|WD8302:Clamp|}(0m, 0m, max);
                               }

                               public static decimal ClampPlus(int[] values)
                               {
                                   decimal max = values.Length + 0.5m;
                                   return Math.{|WD8302:Clamp|}(0m, 1m, max);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_HeldSizeWithAWholeDecimalOffset_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class DecimalHeld
                           {
                               public static decimal ClampPlus(int[] values)
                               {
                                   decimal max = values.Length + 1m;
                                   return Math.Clamp(0m, 1m, max);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConditionalReferenceToAnElement_Reports()
    {
        // A writable reference that a conditional ref expression picks is checked as the element itself is (measured
        // 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.Review013_Measure).
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class CovRefCond
                           {
                               private static void Touch(ref object slot) => slot = 1;

                               public static void Local(object[] slots, bool flag, object fallback)
                               {
                                   if (slots.Length >= 1)
                                   {
                                       ref object r = ref (flag ? ref {|WD8302:slots[0]|} : ref fallback);
                                       r = 1;
                                   }
                               }

                               public static void Assign(object[] slots, bool flag, object fallback)
                               {
                                   if (slots.Length >= 1)
                                       (flag ? ref {|WD8302:slots[0]|} : ref fallback) = 1;
                               }

                               public static ref object Return(object[] slots, object[] other, bool flag, ref object fallback)
                               {
                                   if (slots.Length >= 1 && other.Length >= 1)
                                       return ref (flag ? ref {|WD8302:slots[0]|} : ref {|WD8302:other[0]|});
                                   return ref fallback;
                               }

                               public static void Call(object[] slots, bool flag, object fallback)
                               {
                                   if (slots.Length >= 1)
                                       Touch(ref (flag ? ref {|WD8302:slots[0]|} : ref fallback));
                               }

                               public static void Rebind(object[] slots, bool flag, object fallback)
                               {
                                   if (slots.Length >= 1)
                                   {
                                       ref object r = ref fallback;
                                       r = ref (flag ? ref {|WD8302:slots[0]|} : ref fallback);
                                       r = 1;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReadOnlyConditionalReferenceToAnElement_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class CovRefCond
                           {
                               public static object Peek(object[] slots, bool flag, object fallback)
                               {
                                   if (slots.Length == 0)
                                       return fallback;

                                   ref readonly object r = ref (flag ? ref slots[0] : ref fallback);
                                   return r;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WriteThroughAConditionalReference_Reports()
    {
        // A conditional ref expression on the left or as a ref alias writes the local it picks.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class RefCondBypass
                           {
                               public static int[] WriteHeld(int[] values, bool flag)
                               {
                                   var n = values.Length;
                                   var m = 0;
                                   (flag ? ref n : ref m) = -1;
                                   return new int[{|WD8302:n|}];
                               }

                               public static int[] AliasHeld(int[] values, bool flag)
                               {
                                   var n = values.Length;
                                   var m = 0;
                                   ref var r = ref (flag ? ref n : ref m);
                                   r = -1;
                                   return new int[{|WD8302:n|}];
                               }

                               public static object[] OverwriteExact(object[] other, bool flag)
                               {
                                   object[] slots = new object[1];
                                   (flag ? ref slots : ref other) = other;
                                   if (slots.Length >= 1)
                                       {|WD8302:slots[0]|} = 1;

                                   return slots;
                               }

                               public static Span<object> AliasExact(object[] other, bool flag)
                               {
                                   object[] slots = new object[1];
                                   ref var r = ref (flag ? ref slots : ref other);
                                   r = other;
                                   return slots.{|WD8302:AsSpan|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StringBuilderPositions_Reports()
    {
        // A StringBuilder's indexer is positional: its setter checks the index after the right side, and sb[^1] takes
        // the length at the access (measured 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.Review013_Measure).
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class SbCases
                           {
                               public static StringBuilder Simple(StringBuilder sb)
                               {
                                   if (sb.Length >= 1)
                                       {|WD8302:sb[0]|} = sb.Clear().Length == 0 ? 'a' : 'b';

                                   return sb;
                               }

                               public static StringBuilder Compound(StringBuilder sb)
                               {
                                   if (sb.Length >= 1)
                                       {|WD8302:sb[0]|} += sb.Clear().Length == 0 ? '\0' : '\0';

                                   return sb;
                               }

                               public static StringBuilder Deconstruct(StringBuilder sb)
                               {
                                   if (sb.Length >= 2)
                                       ({|WD8302:sb[0]|}, {|WD8302:sb[1]|}) = ('a', sb.Clear().Length == 0 ? 'b' : 'c');

                                   return sb;
                               }

                               public static char HatRead(StringBuilder sb) => {|WD8302:sb[^1]|};

                               public static StringBuilder HatWrite(StringBuilder sb)
                               {
                                   {|WD8302:sb[^1]|} = 'a';
                                   return sb;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_GuardedStringBuilderPositions_NoReport()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class SbCases
                           {
                               public static StringBuilder Pair(StringBuilder sb)
                               {
                                   if (sb.Length >= 2)
                                   {
                                       sb[0] = 'a';
                                       sb[1] = 'b';
                                   }

                                   return sb;
                               }

                               public static char Last(StringBuilder sb) => sb.Length > 0 ? sb[^1] : ' ';

                               public static char First(StringBuilder sb) => sb.Length > 0 ? sb[0] : ' ';
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DeconstructionIntoAnEventingCollection_Reports()
    {
        // A deconstruction stores its targets one after the other, and an ObservableCollection<T> runs its handlers in
        // the first store (measured 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.Review013_Measure).
        return VerifyAsync("""
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public static class ObsDecon
                           {
                               public static ObservableCollection<int> Two(ObservableCollection<int> items)
                               {
                                   if (items.Count >= 2)
                                       (items[0], {|WD8302:items[1]|}) = (1, 2);

                                   return items;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MemberTableGapsOfTheReview_Reports()
    {
        // Vector<T> throws NotSupportedException for an element type it does not support, Array.Fill and a store
        // through an ArraySegment<T> check a covariant array, and AsMemory(string, Range) checks the range (measured
        // 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.Review013_Measure).
        return VerifyAsync("""
                           using System;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class TableGaps
                           {
                               public static Vector<decimal> Dec(Vector<decimal> values) => values {|WD8302:/|} 1m;

                               public static Vector<char> Chr(Vector<char> values) => Vector.{|WD8302:Divide|}(values, 'a');

                               public static object[] Fill(object[] slots)
                               {
                                   Array.{|WD8302:Fill|}(slots, (object)1);
                                   return slots;
                               }

                               public static int[] FillRange(int[] slots)
                               {
                                   Array.{|WD8302:Fill|}(slots, 1, 0, 5);
                                   return slots;
                               }

                               public static ArraySegment<object> Segment(ArraySegment<object> seg)
                               {
                                   if (seg.Count >= 1)
                                       {|WD8302:seg[0]|} = 1;

                                   return seg;
                               }

                               public static ReadOnlyMemory<char> Slice(string text) => text.{|WD8302:AsMemory|}(0..5);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MemberTableGapsOfTheReview_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class TableGaps
                           {
                               public static Vector<int> Halves(Vector<int> values) => values / 2;

                               public static Vector<long> Parts(Vector<long> values, long parts) => parts != 0 ? Vector.Divide(values, parts) : values;

                               public static int[] Filled(int[] numbers)
                               {
                                   Array.Fill(numbers, 1);
                                   Array.Fill(numbers, 2, 0, numbers.Length);
                                   return numbers;
                               }

                               public static string[] Names(string[] names)
                               {
                                   Array.Fill(names, "x");
                                   return names;
                               }

                               public static object[] Created(object value)
                               {
                                   var cells = new object[2];
                                   Array.Fill(cells, value);
                                   return cells;
                               }

                               public static ArraySegment<int> Segment(ArraySegment<int> seg)
                               {
                                   if (seg.Count >= 1)
                                       seg[0] = 1;

                                   return seg;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DynamicRefArgumentsAndUserCodeInAStore_Reports()
    {
        // A dynamic call writes its ref and out arguments, and an operator, a conversion or a Deconstruct method that
        // the store runs between the access and the setter can change the list (MINOR T10 to T12 of the 0.13.0 review).
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed record Box(int Value)
                           {
                               public static Box operator +(Box box, int amount) => new(box.Value + amount);
                           }

                           public sealed record Pair(int First, int Second)
                           {
                               public void Deconstruct(out int first, out int second) => (first, second) = (First, Second);
                           }

                           [Ward.FunctionalCore]
                           public static class UserCode
                           {
                               public static int[] Negated(int[] values, dynamic mutator)
                               {
                                   var n = values.Length;
                                   mutator.Negate(ref n);
                                   return new int[{|WD8302:n|}];
                               }

                               public static object[] Through(object[] slots, dynamic target)
                               {
                                   if (slots.Length >= 1)
                                       target.M(ref {|WD8302:slots[0]|});

                                   return slots;
                               }

                               public static object[] ThroughOut(object[] slots, dynamic target)
                               {
                                   if (slots.Length >= 1)
                                       target.O(out {|WD8302:slots[0]|});

                                   return slots;
                               }

                               public static List<dynamic> Added(List<dynamic> slots)
                               {
                                   if (slots.Count >= 1)
                                       {|WD8302:slots[0]|} += 1;

                                   return slots;
                               }

                               public static List<dynamic> Incremented(List<dynamic> slots)
                               {
                                   if (slots.Count >= 1)
                                       {|WD8302:slots[0]|}++;

                                   return slots;
                               }

                               public static int Converted(List<int> slots, dynamic value)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} = value;
                                       return {|WD8302:slots[1]|};
                                   }

                                   return 0;
                               }

                               public static List<Box> Boxed(List<Box> slots)
                               {
                                   if (slots.Count >= 1)
                                       {|WD8302:slots[0]|} += 1;

                                   return slots;
                               }

                               public static List<int> Deconstructed(List<int> slots, Pair pair)
                               {
                                   if (slots.Count >= 2)
                                       ({|WD8302:slots[0]|}, {|WD8302:slots[1]|}) = pair;

                                   return slots;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ExactArraysCreatedInPlaceOrNullStores_NoReport()
    {
        // MINOR T13 to T15 of the 0.13.0 review: an array created in place, a type parameter constrained to Enum, and a
        // store of null or default meet no element type check.
        return VerifyAsync("""
                           #nullable enable
                           using System;

                           [Ward.FunctionalCore]
                           public static class Exact
                           {
                               public static int InPlace()
                               {
                                   Span<object> a = new object[2];
                                   var b = new object[2].AsSpan();
                                   var c = new Span<object>(new object[2]);
                                   Memory<object> d = new object[2];
                                   return a.Length + b.Length + c.Length + d.Length;
                               }

                               public static T[] Enums<T>(T[] slots, T value) where T : Enum
                               {
                                   if (slots.Length >= 1)
                                       slots[0] = value;

                                   return slots;
                               }

                               public static object?[] Nulls(object?[] slots)
                               {
                                   if (slots.Length >= 1)
                                   {
                                       slots[0] ??= null;
                                       (slots[0], _) = (null, 1);
                                   }

                                   return slots;
                               }

                               public static T[] Defaults<T>(T[] slots)
                               {
                                   if (slots.Length >= 1)
                                       slots[0] = default!;

                                   return slots;
                               }

                               public static int Empty() => ((object[]?)null).AsSpan().Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReviewOf9d27154_Reports()
    {
        // From the review of 9d27154 by @prompt1: a default boxed into an object[] is a value that a string[] rejects, a
        // deconstruction of a tuple value into an eventing collection still stores one after the other, an operator of a
        // generic math interface runs the type argument's own operator, and a user-defined conversion of a compound
        // operand runs between the access and the setter (measured 2026-12-05 with SDK 11.0.100,
        // MemberTableRuntimeTests.Review013Followup_Measure).
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;
                           using System.Numerics;

                           public sealed class Box(int value)
                           {
                               public static implicit operator int(Box box) => box.Value;

                               private int Value { get; } = value;
                           }

                           [Ward.FunctionalCore]
                           public static class Review
                           {
                               public static object[] Boxed(object[] slots)
                               {
                                   if (slots.Length > 0)
                                       {|WD8302:slots[0]|} = default(int);

                                   return slots;
                               }

                               public static object[] BoxedOpen<T>(object[] slots)
                               {
                                   if (slots.Length > 0)
                                       {|WD8302:slots[0]|} = default(T)!;

                                   return slots;
                               }

                               public static ObservableCollection<int> Pair(ObservableCollection<int> items, (int, int) pair)
                               {
                                   if (items.Count >= 2)
                                       (items[0], {|WD8302:items[1]|}) = pair;

                                   return items;
                               }

                               public static List<T> GenericMath<T>(List<T> list) where T : INumber<T>
                               {
                                   if (list.Count >= 1)
                                       {|WD8302:list[0]|} += T.One;

                                   return list;
                               }

                               public static List<int> ConvertedOperand(List<int> items, Box box)
                               {
                                   if (items.Count >= 1)
                                       {|WD8302:items[0]|} += box;

                                   return items;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReviewOf9d27154_NoReport()
    {
        // A tuple value and a System Deconstruct run no user code, and the operators and conversions that a System type
        // declares, as TimeSpan + TimeSpan and int to BigInteger, run none either.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Review
                           {
                               public static List<int> Pair(List<int> list, (int, int) pair)
                               {
                                   if (list.Count >= 2)
                                       (list[0], list[1]) = pair;

                                   return list;
                               }

                               public static List<int> Entry(List<int> list, KeyValuePair<int, int> entry)
                               {
                                   if (list.Count >= 2)
                                       (list[0], list[1]) = entry;

                                   return list;
                               }

                               public static List<TimeSpan> Shifted(List<TimeSpan> list, int i, TimeSpan span)
                               {
                                   if (i >= 0 && i < list.Count)
                                       list[i] += span;

                                   return list;
                               }

                               public static TimeSpan ShiftedThenRead(List<TimeSpan> list, TimeSpan span)
                               {
                                   if (list.Count >= 2)
                                   {
                                       list[0] += span;
                                       return list[1];
                                   }

                                   return span;
                               }

                               public static List<BigInteger> Converted(List<BigInteger> list, int i)
                               {
                                   if (i >= 0 && i < list.Count)
                                       list[i] = 5;

                                   return list;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NewFalseReportsOf0140_NoReport()
    {
        // N1 to N3 of the 0.14.0 review: the Deconstruct the compiler writes for a positional record reads the record's
        // own backing fields, and a null store or an empty fill passes every array (measured 2026-12-05 with SDK 11.0.100,
        // MemberTableRuntimeTests.Review014_Measure).
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;

                           public readonly record struct Point(int X, int Y);

                           public sealed record Pair(int First, int Second);

                           [Ward.FunctionalCore]
                           public static class NullSafe
                           {
                               public static List<int> Points(List<int> list, Point point)
                               {
                                   if (list.Count >= 2)
                                       (list[0], list[1]) = point;

                                   return list;
                               }

                               public static List<int> Pairs(List<int> list, Pair pair)
                               {
                                   if (list.Count >= 2)
                                       (list[0], list[1]) = pair;

                                   return list;
                               }

                               public static ArraySegment<object?> SegmentNull(ArraySegment<object?> segment)
                               {
                                   if (segment.Count >= 1)
                                       segment[0] = null;

                                   return segment;
                               }

                               public static object?[] FillNull(object?[] slots)
                               {
                                   Array.Fill(slots, null);
                                   return slots;
                               }

                               public static object[] FillNone(object[] slots, object value)
                               {
                                   Array.Fill(slots, value, 0, 0);
                                   return slots;
                               }

                               public static object[] FillEmpty(object[] slots, object value)
                               {
                                   if (slots.Length == 0)
                                       Array.Fill(slots, value);

                                   return slots;
                               }

                               public static T[] FillDefault<T>(T[] slots)
                               {
                                   Array.Fill(slots, default!);
                                   return slots;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NeighboursOfTheNewFalseReportsOf0140_Reports()
    {
        // A positional record whose property has a getter of its own runs that getter in its Deconstruct, a value other
        // than null is checked, and default(int) boxed into an object[] is a value.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;

                           public readonly record struct Counted(int X, int Y)
                           {
                               private readonly int _x = X;

                               public int X { get => _x + 1; init => _x = value; }
                           }

                           [Ward.FunctionalCore]
                           public static class NotNull
                           {
                               public static List<int> Counts(List<int> list, Counted counted)
                               {
                                   if (list.Count >= 2)
                                       ({|WD8302:list[0]|}, {|WD8302:list[1]|}) = counted;

                                   return list;
                               }

                               public static ArraySegment<object> SegmentValue(ArraySegment<object> segment, object value)
                               {
                                   if (segment.Count >= 1)
                                       {|WD8302:segment[0]|} = value;

                                   return segment;
                               }

                               public static object[] FillValue(object[] slots, object value)
                               {
                                   Array.{|WD8302:Fill|}(slots, value);
                                   return slots;
                               }

                               public static object[] FillBoxedDefault(object[] slots)
                               {
                                   Array.{|WD8302:Fill|}(slots, default(int));
                                   return slots;
                               }

                               public static object[] FillSome(object[] slots, object value)
                               {
                                   if (slots.Length >= 1)
                                       Array.{|WD8302:Fill|}(slots, value, 0, 1);

                                   return slots;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizePreservingPositionalWrites_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Collections.Specialized;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class SizePreservingWrites
                           {
                               public static List<int> SequentialListWrites(List<int> slots, int a, int b)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = a;
                                       slots[1] = b;
                                   }

                                   return slots;
                               }

                               public static List<int> CompoundIncrementAndFromEnd(List<int> slots)
                               {
                                   if (slots.Count >= 3)
                                   {
                                       slots[0] += 1;
                                       slots[1]++;
                                       slots[^1] = 3;
                                   }

                                   return slots;
                               }

                               public static List<string?> CoalesceWrite(List<string?> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] ??= "a";
                                       slots[1] = "b";
                                   }

                                   return slots;
                               }

                               public static List<int> TupleDeconstructionThenWrite(List<int> slots, int a, int b, int c)
                               {
                                   if (slots.Count >= 3)
                                   {
                                       (slots[0], slots[1]) = (a, b);
                                       slots[2] = c;
                                   }

                                   return slots;
                               }

                               public static List<int> NestedTupleDeconstructionThenWrite(List<int> slots, int a, int b, int c, int d)
                               {
                                   if (slots.Count >= 4)
                                   {
                                       (slots[0], (slots[1], slots[2])) = (a, (b, c));
                                       slots[3] = d;
                                   }

                                   return slots;
                               }

                               public static List<int> LoopOverList(List<int> slots)
                               {
                                   for (var i = 0; i < slots.Count; i++)
                                       slots[i] *= 2;

                                   return slots;
                               }

                               public static void CopyListToParameterArray(List<int> source, int[] destination)
                               {
                                   for (var i = 0; i < source.Count && i < destination.Length; i++)
                                       destination[i] = source[i];
                               }

                               public static void CopyListToSpan(List<int> source, Span<int> destination)
                               {
                                   for (var i = 0; i < source.Count && i < destination.Length; i++)
                                       destination[i] = source[i];
                               }

                               public static void CopyAcrossLists(List<int> source, List<int> destination)
                               {
                                   for (var i = 0; i < source.Count && i < destination.Count; i++)
                                       destination[i] = source[i];
                               }

                               public static int WriteListThenIndexByOtherListCount(List<int> slots, List<int> other)
                               {
                                   if (other.Count < slots.Count && slots.Count > 0)
                                   {
                                       slots[0] = 1;
                                       return slots[other.Count];
                                   }

                                   return 0;
                               }

                               public static void ArrayBuilder(ImmutableArray<int>.Builder builder)
                               {
                                   if (builder.Count >= 2)
                                   {
                                       builder[0] = 1;
                                       builder[1] = 2;
                                   }
                               }

                               public static void ListBuilder(ImmutableList<int>.Builder builder)
                               {
                                   if (builder.Count >= 2)
                                   {
                                       builder[0] = 1;
                                       builder[1] = 2;
                                   }
                               }

                               public static void Bits(BitArray bits)
                               {
                                   if (bits.Length >= 2)
                                   {
                                       bits[0] = true;
                                       bits[1] = false;
                                   }
                               }

                               public static void Strings(StringCollection strings)
                               {
                                   if (strings.Count >= 2)
                                   {
                                       strings[0] = "a";
                                       strings[1] = "b";
                                   }
                               }

                               public static int StringBuilderWrite(StringBuilder text, List<int> slots)
                               {
                                   if (text.Length > 0 && slots.Count > 0)
                                   {
                                       text[0] = 'x';
                                       return slots[0];
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PositionalWriteThatMayChangeSize_Reports()
    {
        return VerifyAsync("""
                           using System.Collections;
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;
                           using System.Collections.Specialized;

                           public sealed class SubList : List<int>
                           {
                               public new int this[int index]
                               {
                                   get => base[index];
                                   set => Clear();
                               }
                           }

                           public sealed class Holder
                           {
                               private readonly List<int> _items = [1, 2];
                               public int Flag;
                               public List<int> Computed => _items.Count > 0 && _items[0] == 1 ? _items : [];
                           }

                           public readonly struct Counter(int value)
                           {
                               public int Value { get; } = value;
                               public static Counter operator +(Counter left, Counter right) => new(left.Value + right.Value);
                           }

                           public sealed class ByKey : KeyedCollection<char, string>
                           {
                               protected override char GetKeyForItem(string item) => item.Length > 0 ? item[0] : '\0';
                           }

                           [Ward.FunctionalCore]
                           public static class MayChangeSize
                           {
                               public static void InterfaceList(IList<int> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       {|WD8302:slots[1]|} = 2;
                                   }
                               }

                               public static void UntypedInterfaceList(IList slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       {|WD8302:slots[1]|} = 2;
                                   }
                               }

                               public static void CollectionWrapper(Collection<int> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       {|WD8302:slots[1]|} = 2;
                                   }
                               }

                               public static void Observable(ObservableCollection<int> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       {|WD8302:slots[1]|} = 2;
                                   }
                               }

                               public static void Keyed(ByKey slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = "a";
                                       {|WD8302:slots[1]|} = "b";
                                   }
                               }

                               public static void UntypedArrayList(ArrayList slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       {|WD8302:slots[1]|} = 2;
                                   }
                               }

                               public static void Ordered(OrderedDictionary slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       {|WD8302:slots[1]|} = 2;
                                   }
                               }

                               public static int ReadOnlyInterfaceAfterListWrite(IReadOnlyList<int> view, List<int> list)
                               {
                                   if (view.Count > 0 && list.Count > 0)
                                   {
                                       list[0] = 1;
                                       return {|WD8302:view[0]|};
                                   }

                                   return 0;
                               }

                               public static int ShadowedIndexer(SubList slots)
                               {
                                   List<int> baseView = slots;
                                   if (baseView.Count >= 2)
                                   {
                                       slots[0] = 1;
                                       return {|WD8302:baseView[1]|};
                                   }

                                   return 0;
                               }

                               public static void ComputedGetter(Holder holder)
                               {
                                   if (holder.Computed.Count >= 2)
                                   {
                                       holder.Computed[0] = 9;
                                       {|WD8302:holder.Computed[1]|} = 2;
                                   }
                               }

                               public static void DictionaryWrite(Dictionary<int, string> map, List<int> slots)
                               {
                                   if (slots.Count > 0)
                                   {
                                       map[0] = "a";
                                       {|WD8302:slots[0]|} = 1;
                                   }
                               }

                               public static void CustomCompoundOperator(List<Counter> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} += new Counter(1);
                                       {|WD8302:slots[1]|} = new Counter(2);
                                   }
                               }

                               public static void MixedDeconstruction(List<int> slots, Holder holder)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       (slots[0], holder.Flag) = (1, 2);
                                       {|WD8302:slots[1]|} = 3;
                                   }
                               }

                               public static int RefArrayElement(int[] buffer, List<int> slots)
                               {
                                   if (buffer.Length > 0 && slots.Count > 0)
                                   {
                                       Bump(ref buffer[0]);
                                       return {|WD8302:slots[0]|};
                                   }

                                   return 0;
                               }

                               private static void Bump(ref int value) => value++;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NestedDeconstructionWithDeconstructInvalidatesSizeGuard_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Pair(List<int> slots)
                           {
                               public void Deconstruct(out int first, out int second)
                               {
                                   slots.Clear();
                                   first = 1;
                                   second = 2;
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class NestedDeconstruction
                           {
                               public static int Write(List<int> slots)
                               {
                                   if (slots.Count >= 3)
                                   {
                                       ({|WD8302:slots[0]|}, ({|WD8302:slots[1]|}, {|WD8302:slots[2]|})) = (0, new Pair(slots));
                                       return {|WD8302:slots[0]|};
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NestedDeclarationWithDeconstructInvalidatesSizeGuard_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Pair(List<int> slots)
                           {
                               public void Deconstruct(out int first, out int second)
                               {
                                   slots.Clear();
                                   first = 1;
                                   second = 2;
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class NestedDeclaration
                           {
                               public static int Inferred(List<int> slots)
                               {
                                   if (slots.Count >= 1)
                                   {
                                       ({|WD8302:slots[0]|}, var (first, second)) = (0, new Pair(slots));
                                       return {|WD8302:slots[0]|} + first + second;
                                   }

                                   return 0;
                               }

                               public static int Typed(List<int> slots)
                               {
                                   if (slots.Count >= 1)
                                   {
                                       ({|WD8302:slots[0]|}, (int first, int second)) = (0, new Pair(slots));
                                       return {|WD8302:slots[0]|} + first + second;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NestedDeclarationFromTupleLiteralKeepsSizeGuard_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class NestedDeclarationLiteral
                           {
                               public static int Write(List<int> slots, int a, int b, int c)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       (slots[0], var (first, second)) = (a, (b, c));
                                       return slots[1] + first + second;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_CompoundAssignmentWithUserDefinedConversionInvalidatesSizeGuard_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public readonly struct Box(int value)
                           {
                               public int Value { get; } = value;
                               public static implicit operator int(Box box) => box.Value;
                               public static implicit operator Box(int value) => new(value);
                               public static implicit operator Box(string value) => new(value.Length);
                           }

                           [Ward.FunctionalCore]
                           public static class CompoundConversion
                           {
                               public static void BothConversions(List<Box> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} += 1;
                                       {|WD8302:slots[1]|} = new Box(2);
                                   }
                               }

                               public static void OutConversionOnly(List<Box> slots)
                               {
                                   if (slots.Count >= 2)
                                   {
                                       {|WD8302:slots[0]|} += "x";
                                       {|WD8302:slots[1]|} = new Box(2);
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImplicitIndexerWithShadowedCountInvalidatesSizeGuard_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class ShrinkingCountList : List<int>
                           {
                               public new int Count
                               {
                                   get
                                   {
                                       if (base.Count > 1)
                                           RemoveAt(base.Count - 1);
                                       return base.Count;
                                   }
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class ShadowedCount
                           {
                               public static int Write(ShrinkingCountList slots)
                               {
                                   List<int> baseView = slots;
                                   if (baseView.Count >= 2)
                                   {
                                       {|WD8302:slots[^1]|} = 1;
                                       return {|WD8302:baseView[1]|};
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NullableValueUnguarded_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Value(int? number) => number.{|WD8302:Value|};

                               public static int Wrong(int? number, int? other) => other.HasValue ? number.{|WD8302:Value|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NullableValueHasValueOrTestsAgainstNull_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int HasValue(int? x) => x.HasValue ? x.Value : 0;

                               public static int Equal(int? x) => x == null ? 0 : x.Value;

                               public static int NonNull(int? x) => x is not null ? x.Value : 0;

                               public static int Exists(int? x) => x is { } ? x.Value : 0;

                               public static int Present(int? x) => x is int ? x.Value : 0;

                               public static string MemberName(int? x) => nameof(x.Value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_IntegerAndDecimalDivisionRemainderAndCompoundForms_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int One(int a, int b) => a {|WD8302:/|} b;

                               public static decimal Two(decimal a, decimal b) => a {|WD8302:%|} b;

                               public static Int128 Three(Int128 a, Int128 b) => a {|WD8302:/|} b;

                               public static BigInteger Four(BigInteger a, BigInteger b) => a {|WD8302:%|} b;

                               public static int? Lifted(int? a, int? b) => a {|WD8302:/|} b;

                               public static int Update(int a, int b)
                               {
                                   a {|WD8302:/=|} b;
                                   a {|WD8302:%=|} b;
                                   return a;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_FloatingPointDivisionAndKnownNonzeroDivisors_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static double One(double a, double b) => a / b;

                               public static float Two(float a, float b) => a % b;

                               public static int WithConstant(int value)
                               {
                                   const int ten = 10;
                                   return value / ten;
                               }

                               public static decimal WithLiteral(decimal value) => value % 2.25m;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ExplicitDowncastAndUnboxingFromNamedSource_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public abstract class Root;

                           [Ward.FunctionalCore]
                           public sealed class Leaf(int key) : Root
                           {
                               public int Key { get; } = key;
                           }

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Down(Root value) => ({|WD8302:(Leaf)value|}).Key;

                               public static int Unbox(IFormattable number) => {|WD8302:(int)number|};

                               public static int UnboxValueType(ValueType number) => {|WD8302:(int)number|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SafeNamedCastsAndRuntimeTypeInspectionOwnedByWD8601_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract class Root;

                           [Ward.FunctionalCore]
                           public sealed class Leaf : Root;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static Root Up(Leaf value) => (Root)value;

                               public static Leaf? Down(Root value) => value as Leaf;

                               public static int Unbox(object number) => (int)number;

                               public static T Generic<T>(object value) => (T)value;

                               public static int Runtime(dynamic value) => (int)value;

                               public static long Widen(int number) => (long)number;

                               public static bool IsLeaf(Root value) => value is Leaf;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EnclosingIfAndElseGuardWithLengthAndCount_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Head(int[] values)
                               {
                                   if (values.Length > 0)
                                       return values[0];
                                   return 0;
                               }

                               public static int Head(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;
                                   else
                                       return values[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EnclosingWhileGuardWithIsEmpty_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Head(ReadOnlySpan<int> values)
                               {
                                   while (!values.IsEmpty)
                                       return values[0];
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EnclosingForGuardWithIndexComparison_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Last(int[] values)
                               {
                                   for (int index = values.Length - 1; index >= 0; index--)
                                       return values[index];
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConditionalIncludingListPatternAndIsDefaultOrEmpty_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Select(int[] values) => values is [_, ..] ? values[0] : 0;

                               public static int Select(ImmutableArray<int> values) => values.IsDefaultOrEmpty ? 0 : values[0];

                               public static int Select(string text) => text is { Length: > 0 } ? text[0] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WhenGuardsInSwitchAndCatch_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Divide(int mode, int divisor) => mode switch
                               {
                                   0 when divisor is not 0 => 10 / divisor,
                                   _ => 0
                               };

                               public static int First(int mode, int[] values)
                               {
                                   switch (mode)
                                   {
                                       case 0 when values.Length > 0: return values[0];
                                       default: return 0;
                                   }
                               }

                               public static int CatchFilter(System.Func<int> read, int divisor)
                               {
                                   try
                                   {
                                       return read();
                                   }
                                   catch (System.InvalidOperationException) when (divisor != 0)
                                   {
                                       return 10 / divisor;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_AndOrLeftGuardsWithAnyAndComparison_NoReport()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static bool Head(int[] values) => values.Any() && values[0] > 0;

                               public static bool Divide(int divisor) => divisor == 0 || 100 / divisor > 5;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PrecedingIfInSameOrEnclosingBlock_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Select(int[] values, int index, int divisor)
                               {
                                   if (index < 0 || index >= values.Length)
                                       return 0;

                                   {
                                       if (divisor == 0)
                                           return 0;

                                       return values[index] % divisor;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WrongSymbolLaterConditionAndDifferentReceiver_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Values(int[] Items, int? Number);

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Wrong(Values first, Values second)
                                   => first.Items.Length > 0 ? {|WD8302:second.Items[0]|} : 0;

                               public static int Nullable(Values first, Values second)
                                   => first.Number.HasValue ? second.Number.{|WD8302:Value|} : 0;

                               public static int Index(int[] values, int first, int second)
                                   => first > 0 ? {|WD8302:values[second]|} : 0;

                               public static bool Later(int[] values)
                                   => {|WD8302:values[0]|} > 0 && values.Length > 0;

                               public static int DifferentBlock(int[] values)
                               {
                                   {
                                       if (values.Length == 0) return 0;
                                   }

                                   return {|WD8302:values[0]|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ParseOfConfiguredPureTypesAndNamespaces_NoReport()
    {
        const string source = """
                              namespace Inputs.Trusted
                              {
                                  public static class Reader
                                  {
                                      public static int Parse(string input) => input.Length;
                                  }
                              }

                              namespace Inputs.Other
                              {
                                  public static class Exact
                                  {
                                      public static int ParseExact(string input) => input.Length;
                                  }

                                  public static class Reader
                                  {
                                      public static int Parse(string input) => input.Length;
                                  }
                              }

                              [Ward.FunctionalCore]
                              public static class Input
                              {
                                  public static int Read(string input)
                                      => Inputs.Trusted.Reader.Parse(input);

                                  public static System.Func<string, int> Exact() => Inputs.Other.Exact.ParseExact;

                                  public static int Other(string input) => Inputs.Other.Reader.Parse(input);
                              }
                              """;
        const string config = """
                              is_global = true
                              ward_pure_apis = Inputs.Trusted, Inputs.Other.Exact
                              """;
        return WardFunctionalTestHost.VerifyRuleAsync("WD8302", source, config, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8302_InheritedIndexerWithIndexAndRange_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           public sealed class Values : List<int>;

                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Last(Values values, Index index) => {|WD8302:values[index]|};
                               public static List<int> Cut(Values values, Range range) => {|WD8302:values[range]|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_FromEndRangeAndSharedCaseLabelGuards_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Last(int[] values, int fromEnd)
                                   => 0 < fromEnd && fromEnd <= values.Length ? values[^fromEnd] : 0;

                               public static int[] Slice(int[] values, int start)
                                   => 0 <= start && start <= values.Length ? values[start..] : [];

                               public static int Shared(int choice, int[] values)
                               {
                                   switch (choice)
                                   {
                                       case 0 when values.Length > 0:
                                       case 1 when values is [_, ..]:
                                           return values[0];
                                       default:
                                           return 0;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WhenOnOnlyOneLabelOfSharedSection_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reads
                           {
                               public static int Shared(int choice, int[] values)
                               {
                                   switch (choice)
                                   {
                                       case 0 when values.Length > 0:
                                       case 1:
                                           return {|WD8302:values[0]|};
                                       default:
                                           return 0;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DivisionOnTheBranchWhereTheDivisorIsZero_Reports()
    {
        // A1
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Share(int amount, int parts) => parts == 0 ? amount {|WD8302:/|} parts : 0;

                               public static int Rest(int amount, int parts) => parts != 0 ? 0 : amount {|WD8302:%|} parts;

                               public static int Below(int amount, int parts) => parts < 1 ? amount {|WD8302:/|} parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EarlierIfWhoseBodyFallsThrough_Reports()
    {
        // A2
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Empty(int amount, int parts)
                               {
                                   if (parts > 100) { }
                                   return amount {|WD8302:/|} parts;
                               }

                               public static int Sometimes(int amount, int parts)
                               {
                                   if (parts == 0)
                                   {
                                       if (amount > 0)
                                           return 0;
                                   }

                                   return amount {|WD8302:/|} parts;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReadOnTheOutOfRangeBranch_Reports()
    {
        // A3
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Beyond(ImmutableArray<int> values, int index)
                                   => index >= values.Length ? {|WD8302:values[index]|} : 0;

                               public static int Negative(int[] values, int index) => index < 0 ? {|WD8302:values[index]|} : 0;

                               public static int UpperOnly(int[] values, int index)
                                   => index < values.Length ? {|WD8302:values[index]|} : 0;

                               public static int OneTooFar(int[] values, int index)
                                   => index >= 0 && index <= values.Length ? {|WD8302:values[index]|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ElementReadOnTheEmptyBranch_Reports()
    {
        // A4
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int First(ImmutableArray<int> values) => values.IsEmpty ? {|WD8302:values[0]|} : 0;

                               public static int Last(int[] values) => values.Length == 0 ? {|WD8302:values[^1]|} : 0;

                               public static int Second(List<int> values) => values.Count > 0 ? {|WD8302:values[1]|} : 0;

                               public static int Pattern(int[] values) => values is [] ? {|WD8302:values[0]|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_TestOnAnotherSubject_Reports()
    {
        // A5
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int OtherIndex(ImmutableArray<int> values, int checkedIndex, int usedIndex)
                                   => checkedIndex >= 0 && checkedIndex < values.Length ? {|WD8302:values[usedIndex]|} : 0;

                               public static int OtherCollection(int[] values, int[] others, int index)
                                   => index >= 0 && index < others.Length ? {|WD8302:values[index]|} : 0;

                               public static int OtherDivisor(int amount, int parts, int count)
                                   => count != 0 ? amount {|WD8302:/|} parts : 0;

                               public static int OtherNullable(int? first, int? second) => first.HasValue ? second.{|WD8302:Value|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LiteralsConstantsAndShiftedTerms_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               private const int Margin = 2;

                               public static int Constant(int[] values) => values.Length > Margin ? values[Margin] : 0;

                               public static int Neighbours(int[] values, int index)
                                   => index >= 1 && index + 1 < values.Length ? values[index - 1] + values[index + 1] : 0;

                               public static int Last(int[] values) => values.Length - 1 >= 0 ? values[values.Length - 1] : 0;

                               public static int Shifted(int amount, int parts) => parts - 1 != -1 ? amount / parts : 0;

                               public static int Before(int[] values, int index) => 2 - index > 0 && index >= 0 && values.Length > 2 ? values[index] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EveryComparisonOperator_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Equal(int amount, int parts) => parts == 0 ? 0 : amount / parts;

                               public static int NotEqual(int amount, int parts) => parts != 0 ? amount / parts : 0;

                               public static int Less(int amount, int parts) => parts < 0 ? amount / parts : 0;

                               public static int LessOrEqual(int amount, int parts) => parts <= -1 ? amount / parts : 0;

                               public static int Greater(int amount, int parts) => parts > 0 ? amount / parts : 0;

                               public static int GreaterOrEqual(int amount, int parts) => parts >= 1 ? amount / parts : 0;

                               public static int Reversed(int[] values, int index) => 0 <= index && values.Length > index ? values[index] : 0;

                               public static long Widened(long amount, int parts) => parts > 0 ? amount / parts : 0;

                               public static decimal Money(decimal amount, decimal parts) => parts > 0.5m ? amount / parts : 0m;

                               public static System.Numerics.BigInteger Big(System.Numerics.BigInteger amount, System.Numerics.BigInteger parts)
                                   => parts != 0 ? amount / parts : 0;

                               public static System.Int128 Wide(System.Int128 amount, System.Int128 parts) => parts > 0 ? amount % parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizeAsLengthCountIsEmptyIsDefaultOrEmptyAndAny_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Length(int[] values) => values.Length > 0 ? values[0] : 0;

                               public static int Count(List<int> values) => values.Count >= 2 ? values[1] : 0;

                               public static int ReadOnlyCount(IReadOnlyList<int> values) => values.Count != 0 ? values[0] : 0;

                               public static int Empty(ImmutableArray<int> values) => values.IsEmpty ? 0 : values[0];

                               public static int SpanEmpty(ReadOnlySpan<int> values) => !values.IsEmpty ? values[0] : 0;

                               public static int DefaultOrEmpty(ImmutableArray<int> values) => values.IsDefaultOrEmpty ? 0 : values[^1];

                               public static int Any(int[] values) => values.Any() ? values[0] : 0;

                               public static int AnyImmutable(ImmutableArray<int> values) => values.Any() ? values[0] : 0;

                               public static char Text(string text) => text.Length > 0 ? text[0] : ' ';

                               public static int Conditional(int[]? values) => values?.Length > 0 ? values[0] : 0;

                               public static int Compared(ImmutableArray<int> values) => values.IsEmpty == false ? values[0] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ListPatternsAsLengthTests_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Empty(int[] values) => values is [] ? 0 : values[0];

                               public static int Pair(int[] values) => values is [_, _] ? values[1] : 0;

                               public static int AtLeastTwo(int[] values) => values is [_, _, ..] ? values[1] + values[^2] : 0;

                               public static int Ends(int[] values) => values is [.., _] ? values[^1] : 0;

                               public static int Bound(ImmutableArray<int> values) => values is [var first, ..] ? first + values[0] : 0;

                               public static int NotEmpty(List<int> values) => values is not [] ? values[0] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PatternsOnTheSubject_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Constant(int amount, int parts) => parts is 0 ? 0 : amount / parts;

                               public static int Relational(int[] values, int index)
                                   => index is >= 0 and < 3 && values.Length > 3 ? values[index] : 0;

                               public static int Either(int amount, int parts) => parts is < 0 or > 0 ? amount / parts : 0;

                               public static int Negated(int amount, int parts) => parts is not 0 ? amount / parts : 0;

                               public static int Property(int[] values) => values is { Length: > 1 } ? values[1] : 0;

                               public static int Count(System.Collections.Generic.List<int> values) => values is { Count: not 0 } ? values[0] : 0;

                               public static int Filled(System.Collections.Immutable.ImmutableArray<int> values)
                                   => values is { IsDefaultOrEmpty: false } ? values[0] : 0;

                               public static int Blank(System.Collections.Immutable.ImmutableArray<int> values)
                                   => values is { IsEmpty: true } ? 0 : values[0];

                               public static int OnSize(int[] values) => values.Length is not 0 ? values[0] : 0;

                               public static int Type(int? number) => number is int ? number.Value : 0;

                               public static int Declaration(int? number) => number is int value ? number.Value + value : 0;

                               public static int NotNull(int? number) => number is not null ? number.Value : 0;

                               public static int Empty(int? number) => number is { } ? number.Value : 0;

                               public static int Null(int? number) => number is null ? 0 : number.Value;

                               public static int Range(int? number) => number is > 0 ? number.Value : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NullTestsHasValueAndLiftedComparisons_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Missing(int? number) => !number.HasValue ? 0 : number.Value;

                               public static int Unequal(int? number) => number != null && number.Value > 0 ? number.Value : 0;

                               public static int Lifted(int? number) => number > 0 ? number.Value : 0;

                               public static int Matches(int? number) => number == 3 ? number.Value : 0;

                               public static int Lifted(int amount, int? parts) => parts.HasValue && parts != 0 ? amount / parts.Value : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NotAndOrWithUnknownOperands_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Not(int amount, int parts) => !(parts == 0) ? amount / parts : 0;

                               public static int And(int[] values, int index) => index >= 0 && index < values.Length ? values[index] : 0;

                               public static int Or(int[] values, int index) => index < 0 || index >= values.Length ? 0 : values[index];

                               public static int Nested(int[] values, int index, bool flag)
                                   => (flag || index > 0) && index < values.Length && !(index < 0) ? values[index] : 0;

                               public static int UnknownAnd(int amount, int parts, bool flag) => flag && parts != 0 ? amount / parts : 0;

                               public static int UnknownOr(int amount, int parts, bool flag) => parts == 0 || flag ? 0 : amount / parts;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SwitchArmsAndSectionsOverTheSubject_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Expression(int amount, int parts) => parts switch { 0 => 0, _ => amount / parts };

                               public static int OnSize(int[] values) => values.Length switch { 0 => 0, 1 => values[0], _ => values[0] + values[1] };

                               public static int Guarded(int[] values, int index)
                                   => index switch { < 0 => 0, _ when index >= values.Length => 0, _ => values[index] };

                               public static int Statement(int amount, int parts)
                               {
                                   switch (parts)
                                   {
                                       case 0:
                                           return 0;
                                       default:
                                           return amount / parts;
                                   }
                               }

                               public static int DefaultFirst(int amount, int parts)
                               {
                                   switch (parts)
                                   {
                                       default:
                                           return amount / parts;
                                       case 0:
                                           return 0;
                                   }
                               }

                               public static int Sections(int[] values)
                               {
                                   switch (values.Length)
                                   {
                                       case 0:
                                           return 0;
                                       case > 2:
                                           return values[2];
                                       case 1 or 2:
                                           return values[0];
                                       default:
                                           return 0;
                                   }
                               }

                               public static int PrecedingIfInSection(int choice, int amount, int parts)
                               {
                                   switch (choice)
                                   {
                                       case 0:
                                           if (parts == 0)
                                               return 0;

                                           return amount / parts;
                                       default:
                                           return 0;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EarlierIfThatLeavesOnEitherBranch_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Else(int amount, int parts)
                               {
                                   if (parts != 0) { }
                                   else return 0;

                                   return amount / parts;
                               }

                               public static int Thrown(int[] values, int index)
                               {
                                   if (index < 0 || index >= values.Length)
                                       throw new System.ArgumentOutOfRangeException(nameof(index));

                                   return values[index];
                               }

                               public static int Skipped(int[] values, int[] indices)
                               {
                                   var sum = 0;
                                   foreach (var index in indices)
                                   {
                                       if (index < 0)
                                           continue;

                                       if (index >= values.Length)
                                           break;

                                       sum += values[index];
                                   }

                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_KnownFacts_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int SizeIsNotNegative(int[] values) => values.Length != 0 ? values[0] : 0;

                               public static int Unsigned(int[] values, uint index) => index < values.Length ? values[index] : 0;

                               public static int Byte(int[] values, byte index) => index < values.Length ? values[index] : 0;

                               public static int Ascending(int[] values)
                               {
                                   var sum = 0;
                                   for (var index = 0; index < values.Length; index++)
                                       sum += values[index];
                                   return sum;
                               }

                               public static int Stride(int[] values)
                               {
                                   var sum = 0;
                                   for (var index = 1; index < values.Length; index += 2)
                                       sum += values[index - 1];
                                   return sum;
                               }

                               public static int Descending(int[] values)
                               {
                                   var sum = 0;
                                   for (var index = values.Length - 1; index >= 0; index--)
                                       sum += values[index];
                                   return sum;
                               }

                               public static int DescendingStride(ImmutableArray<int> values)
                               {
                                   var sum = 0;
                                   for (var index = values.Length - 2; index >= 0; index -= 2)
                                       sum += values[index + 1];
                                   return sum;
                               }

                               public static int ConstantIndex(int[] values)
                               {
                                   const int last = 3;
                                   return values.Length > last ? values[last] : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LoopVariableWithoutTheKnownForm_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int FromParameter(int[] values, int start)
                               {
                                   var sum = 0;
                                   for (var index = start; index < values.Length; index++)
                                       sum += {|WD8302:values[index]|};
                                   return sum;
                               }

                               public static int WrongDirection(int[] values)
                               {
                                   var sum = 0;
                                   for (var index = 0; index < values.Length; index--)
                                       sum += {|WD8302:values[index]|};
                                   return sum;
                               }

                               public static int OtherWrite(int[] values)
                               {
                                   var sum = 0;
                                   for (var index = 0; index < values.Length; index++)
                                   {
                                       sum += {|WD8302:values[index]|};
                                       index = sum;
                                   }

                                   return sum;
                               }

                               public static int FromLength(int[] values)
                               {
                                   var sum = 0;
                                   for (var index = values.Length; index >= 0; index--)
                                       sum += {|WD8302:values[index]|};
                                   return sum;
                               }

                               public static int Shrinking(List<int> values)
                               {
                                   var sum = 0;
                                   for (var index = values.Count - 1; index >= 0; index--)
                                   {
                                       sum += {|WD8302:values[index]|};
                                       values.{|WD8302:RemoveAt|}(0);
                                   }

                                   return sum;
                               }

                               public static int DoWhile(int[] values)
                               {
                                   var sum = 0;
                                   var index = 0;
                                   do
                                   {
                                       sum += {|WD8302:values[index]|};
                                       index++;
                                   } while (index < values.Length);

                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SubjectChangedBetweenTestAndUse_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Assigned(int amount, int parts)
                               {
                                   if (parts == 0)
                                       return 0;

                                   parts = parts - 1;
                                   return amount {|WD8302:/|} parts;
                               }

                               public static int Incremented(int[] values, int index)
                               {
                                   if (index < 0 || index >= values.Length)
                                       return 0;

                                   index++;
                                   return {|WD8302:values[index]|};
                               }

                               public static int Reassigned(int[] values, int[] others)
                               {
                                   if (values.Length == 0)
                                       return 0;

                                   values = others;
                                   return {|WD8302:values[0]|};
                               }

                               public static int Cleared(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   values.Clear();
                                   return {|WD8302:values[0]|};
                               }

                               public static int ClearedThroughAlias(List<int> values)
                               {
                                   var alias = values;
                                   if (values.Count == 0)
                                       return 0;

                                   alias.Clear();
                                   return {|WD8302:values[0]|};
                               }

                               public static int ClearedByCall(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var cleared = Empty(values);
                                   return {|WD8302:values[cleared]|};
                               }

                               public static int InLoop(int[] values, int index)
                               {
                                   var sum = 0;
                                   if (index < 0 || index >= values.Length)
                                       return 0;

                                   while (sum < 10)
                                   {
                                       sum += {|WD8302:values[index]|};
                                       index++;
                                   }

                                   return sum;
                               }

                               public static int Captured(int amount, int parts)
                               {
                                   Func<int> next = () => parts++;
                                   if (parts == 0)
                                       return 0;

                                   return next() + amount {|WD8302:/|} parts;
                               }

                               public static int OutArgument(int amount, int parts)
                               {
                                   if (parts == 0)
                                       return 0;

                                   Reset(out parts);
                                   return amount {|WD8302:/|} parts;
                               }

                               public static int RefLocal(int amount, int parts)
                               {
                                   ref var alias = ref parts;
                                   if (parts == 0)
                                       return 0;

                                   alias = 0;
                                   return amount {|WD8302:/|} parts;
                               }

                               public static int Deferred(int amount, int parts)
                               {
                                   if (parts == 0)
                                       return 0;

                                   Func<int> share = () => amount {|WD8302:/|} parts;
                                   parts = 0;
                                   return share();
                               }

                               public static int NullAgain(int? number)
                               {
                                   if (!number.HasValue)
                                       return 0;

                                   number = null;
                                   return number.{|WD8302:Value|};
                               }

                               private static int Empty(List<int> values)
                               {
                                   values.Clear();
                                   return 0;
                               }

                               private static int Reset(out int value)
                               {
                                   value = 0;
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WritesBeforeTheTestOrAfterTheUse_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Before(int amount, int parts)
                               {
                                   parts = parts * 2;
                                   if (parts == 0)
                                       return 0;

                                   return amount / parts;
                               }

                               public static int After(int[] values)
                               {
                                   var sum = 0;
                                   var index = 0;
                                   while (index >= 0 && index < values.Length)
                                   {
                                       sum += values[index];
                                       index++;
                                   }

                                   return sum;
                               }

                               public static int InClosure(int[] values, int index)
                                   => index >= 0 && index < values.Length ? Use(() => values[index]) : 0;

                               public static int FixedSize(ImmutableArray<int> values, int index)
                               {
                                   if (index < 0 || index >= values.Length)
                                       return 0;

                                   var longer = values.Add(1);
                                   return values[index] + longer.Length;
                               }

                               public static int FrameworkQuery(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var found = values.Contains(3);
                                   return found ? 1 : values[0];
                               }

                               private static int Use(Func<int> read) => read();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConditionOutsideTheFragment_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int OtherBound(int[] values, int fromEnd, int length)
                                   => 0 < fromEnd && fromEnd <= length ? {|WD8302:values[^fromEnd]|} : 0;

                               public static int[] OtherSliceBound(int[] values, int start, int length)
                                   => 0 <= start && start <= length ? {|WD8302:values[start..]|} : [];

                               public static int Call(int amount, int parts) => IsPositive(parts) ? amount {|WD8302:/|} parts : 0;

                               public static int NonShortCircuit(int[] values, int index)
                                   => index >= 0 & index < values.Length ? {|WD8302:values[index]|} : 0;

                               public static int PatternVariable(int amount, int parts)
                                   => parts switch { var p when p != 0 => amount {|WD8302:/|} parts, _ => 0 };

                               public static int Multiplied(int amount, int parts) => parts * 2 != 0 ? amount {|WD8302:/|} parts : 0;

                               public static int Copy(int[] values, int index)
                               {
                                   var copy = index;
                                   return copy >= 0 && copy < values.Length ? {|WD8302:values[index]|} : 0;
                               }

                               public static int Unsigned(int[] values, uint index)
                                   => index >= 1 && index - 1 < values.Length ? {|WD8302:values[index - 1]|} : 0;

                               public static int Narrowed(int amount, long parts) => parts != 0 ? amount {|WD8302:/|} (int)parts : 0;

                               public static int TwoPointers(int[] values)
                               {
                                   var sum = 0;
                                   for (int low = 0, high = values.Length - 1; low < high; low++, high--)
                                       sum += {|WD8302:values[low]|} - {|WD8302:values[high]|};
                                   return sum;
                               }

                               public static int Jagged(int[][] grid, int row, int column)
                                   => row >= 0 && row < grid.Length && column >= 0 && column < grid[row].Length
                                       ? {|WD8302:grid[row][column]|}
                                       : 0;

                               public static int VariableStep(int[] values, int step)
                               {
                                   var sum = 0;
                                   if (step <= 0)
                                       return 0;

                                   for (var index = 0; index < values.Length; index += step)
                                       sum += {|WD8302:values[index]|};
                                   return sum;
                               }

                               public static int WhileCounter(int[] values)
                               {
                                   var sum = 0;
                                   var index = 0;
                                   while (true)
                                   {
                                       if (index >= values.Length)
                                           break;

                                       sum += {|WD8302:values[index]|};
                                       index++;
                                   }

                                   return sum;
                               }

                               public static int OtherCount(int[] values) => System.Linq.Enumerable.Count(values) > 0 ? {|WD8302:values[0]|} : 0;

                               private static bool IsPositive(int value) => value > 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EarlierArmWithWhenClauseExcludesNothing_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Arm(int amount, int parts, bool flag)
                                   => parts switch { 0 when flag => 0, _ => amount {|WD8302:/|} parts };

                               public static int Label(int amount, int parts, bool flag)
                               {
                                   switch (parts)
                                   {
                                       case 0 when flag:
                                           return 0;
                                       default:
                                           return amount {|WD8302:/|} parts;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_GotoInTheMember_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Again(int amount, int parts)
                               {
                                   if (parts == 0)
                                       return 0;

                                   again:
                                   var share = amount {|WD8302:/|} parts;
                                   parts = 0;
                                   if (share > 1)
                                       goto again;

                                   return share;
                               }

                               public static int GotoCase(int amount, int parts)
                               {
                                   switch (parts)
                                   {
                                       case 0:
                                           goto default;
                                       default:
                                           return amount {|WD8302:/|} parts;
                                   }
                               }

                               public static int GotoCaseLabel(int amount, int parts)
                               {
                                   switch (parts)
                                   {
                                       case 0:
                                           goto case 1;
                                       case 1:
                                           return amount {|WD8302:/|} parts;
                                       default:
                                           return 0;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_RangesAndFromEndIndices_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int[] Window(int[] values, int start, int end)
                                   => 0 <= start && start <= end && end <= values.Length ? values[start..end] : [];

                               public static string Trim(string text) => text.Length >= 2 ? text[1..^1] : text;

                               public static int[] Tail(int[] values) => values is [_, ..] ? values[1..] : [];

                               public static int[] Head(int[] values, int count) => count >= 0 && count <= values.Length ? values[..count] : [];

                               public static int FromEnd(System.Collections.Generic.List<int> values) => values.Count > 1 ? values[^2] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_RangeEndpointsThatCanCross_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int[] Window(int[] values, int start, int end)
                                   => 0 <= start && end <= values.Length ? {|WD8302:values[start..end]|} : [];

                               public static string Trim(string text) => text.Length >= 1 ? {|WD8302:text[1..^1]|} : text;

                               public static int FromEnd(int[] values, int fromEnd)
                                   => fromEnd <= values.Length ? {|WD8302:values[^fromEnd]|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LocalFunctionCalledBeforeTheTest_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Early(int amount, int parts)
                               {
                                   var early = Share();
                                   if (parts == 0)
                                       return 0;

                                   return early + Share();

                                   int Share() => amount {|WD8302:/|} parts;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LocalFunctionInsideTheGuardedBranch_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Inside(int amount, int parts)
                               {
                                   if (parts != 0)
                                   {
                                       return Share();

                                       int Share() => amount / parts;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SearchBeyondTheSplitLimit_Reports()
    {
        // Both conditions rule out every bad state. In the first, the two halves of the chain each take 2^16 ways
        // through their disjunctions before the test in the middle decides, whichever end the search starts from,
        // which passes the limit of 4096 splits; the second needs two splits.
        var bounds = Enumerable.Range(5, 16).Select(bound => $"(index <= {bound} || values.Length <= {bound})").ToList();
        var descending = string.Join(" && ", Enumerable.Reverse(bounds));
        var ascending = string.Join(" && ", bounds);
        return VerifyAsync($$"""
                             [Ward.FunctionalCore]
                             public static class Guards
                             {
                                 public static int Hard(int[] values, int index)
                                     => {{descending}}
                                        && ((index >= 21 && values.Length >= 21) || (index >= 22 && values.Length >= 22))
                                        && {{ascending}}
                                         ? {|WD8302:values[index]|}
                                         : 0;

                                 public static int Easy(int[] values, int index)
                                     => ((index >= 21 && values.Length >= 21) || (index >= 22 && values.Length >= 22))
                                        && (index <= 20 || values.Length <= 20)
                                         ? values[index]
                                         : 0;
                             }
                             """);
    }

    [TestMethod]
    public Task WD8302_ManyDisjunctionsClosedByPlainBounds_NoReport()
    {
        var disjunctions = string.Join(" && ", Enumerable.Range(0, 200)
            .Select(bound => $"(index != {bound} || values.Length > {bound})"));
        return VerifyAsync($$"""
                             [Ward.FunctionalCore]
                             public static class Guards
                             {
                                 public static int Many(int[] values, int index)
                                     => index >= 0 && {{disjunctions}} && index < values.Length ? values[index] : 0;
                             }
                             """);
    }

    [TestMethod]
    public Task WD8302_UnknownOperandWeakensTheGuard_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int MaybeDivide(int amount, int parts, bool enabled)
                                   => parts != 0 || enabled ? amount {|WD8302:/|} parts : 0;

                               public static int PartialExit(int value, int divisor, bool stop)
                               {
                                   if (divisor == 0 && stop)
                                       return 0;

                                   return value {|WD8302:/|} divisor;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DecimalDivisorWithFractionalOffset_Reports()
    {
        // parts - 0.5m is zero for parts = 0.5 and parts + 0.25m for parts = -0.25, so the unguarded divisions report,
        // and parts > 0.25m still admits parts = 0.5.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static decimal Half(decimal amount, decimal parts) => amount {|WD8302:/|} (parts - 0.5m);

                               public static decimal Quarter(decimal amount, decimal parts) => amount {|WD8302:%|} (parts + 0.25m);

                               public static decimal GuardedTooLoosely(decimal amount, decimal parts)
                                   => parts > 0.25m ? amount {|WD8302:/|} (parts - 0.5m) : 0m;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DecimalDivisorWithFractionalOffsetGuarded_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static decimal Guarded(decimal amount, decimal parts)
                                   => parts > 1m ? amount / (parts - 0.5m) : 0m;

                               public static decimal Excluded(decimal amount, decimal parts)
                                   => parts != 0.5m ? amount % (parts - 0.5m) : 0m;

                               public static decimal HeldAboveHalf(int[] values)
                               {
                                   decimal max = values.Length + 0.5m;
                                   return System.Math.Clamp(0m, 0.5m, max);
                               }

                               public static decimal HeldFromMinusHalf(int[] values)
                               {
                                   decimal max = values.Length - 0.5m;
                                   return System.Math.Clamp(0m, -0.5m, max);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DecimalDivisorComparedWithFractionalConstants_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static decimal Outside(decimal amount, decimal parts)
                                   => parts >= 0.5m || parts <= -0.5m ? amount / parts : 0m;

                               public static decimal Exactly(decimal amount, decimal parts) => parts == 0.5m ? amount / parts : 0m;

                               public static decimal WholeOffset(decimal amount, decimal parts) => parts != 1m ? amount / (parts - 1m) : 0m;

                               public static decimal FromInteger(decimal amount, int count) => amount / (count - 0.5m);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizeOfAResizedCollectionAsSubject_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Cleared(List<int> values, int sum)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   values.Clear();
                                   return sum {|WD8302:/|} values.Count;
                               }

                               public static int Filtered(List<int> values, int sum)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   values.RemoveAll(value => value < 0);
                                   return sum {|WD8302:/|} values.Count;
                               }

                               public static int LastOfOther(int[] values, List<int> marks)
                               {
                                   if (marks.Count < 1 || marks.Count > values.Length)
                                       return 0;

                                   marks.Clear();
                                   return {|WD8302:values[marks.Count - 1]|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizeOfAnUnchangedCollectionAsSubject_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Average(IReadOnlyList<int> values, int sum) => values.Count == 0 ? 0 : sum / values.Count;

                               public static int LastOfOther(int[] values, List<int> marks)
                                   => marks.Count >= 1 && marks.Count <= values.Length ? values[marks.Count - 1] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizePropertyAssignedBetweenTestAndUse_Reports()
    {
        return VerifyAsync("""
                           using System.Collections;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static bool Truncated(BitArray bits, int index)
                               {
                                   if (index < 0 || index >= bits.Length)
                                       return false;

                                   bits.Length = 0;
                                   return {|WD8302:bits[index]|};
                               }

                               public static bool Shortened(BitArray bits, int index)
                               {
                                   if (index < 0 || index >= bits.Length)
                                       return false;

                                   bits.{|WD8302:Length|}--;
                                   return {|WD8302:bits[index]|};
                               }

                               public static int Emptied(ImmutableArray<int>.Builder builder, int index)
                               {
                                   if (index < 0 || index >= builder.Count)
                                       return 0;

                                   builder.Count = 0;
                                   return {|WD8302:builder[index]|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PathConditionWithinTheAtomLimit_NoReport()
    {
        // The default section is reached when none of the labels case 0 to case 1023 matches: 1024 atoms.
        return VerifyAsync(SwitchWithLabels(1024, "/"));
    }

    [TestMethod]
    public Task WD8302_PathConditionBeyondTheAtomLimit_Reports()
    {
        // 1025 atoms: the rule gives up, although case 0 alone keeps the zero divisor away.
        return VerifyAsync(SwitchWithLabels(1025, "{|WD8302:/|}"));
    }

    [TestMethod]
    public Task WD8302_SectionWithManyLabels_NoReport()
    {
        // One section with 600 labels after case 0: 601 atoms, one for each label.
        var labels = string.Join("\n", Enumerable.Range(1, 600).Select(label => $"            case {label}:"));
        return VerifyAsync($$"""
                             [Ward.FunctionalCore]
                             public static class Guards
                             {
                                 public static int Many(int amount, int parts)
                                 {
                                     switch (parts)
                                     {
                                         case 0:
                                             return 0;
                             {{labels}}
                                             return amount / parts;
                                         default:
                                             return 1;
                                     }
                                 }
                             }
                             """);
    }

    private static string SwitchWithLabels(int count, string divide)
    {
        var labels = string.Join("\n", Enumerable.Range(0, count).Select(label => $"            case {label}: return {label};"));
        return $$"""
                 [Ward.FunctionalCore]
                 public static class Guards
                 {
                     public static int Many(int amount, int parts)
                     {
                         switch (parts)
                         {
                 {{labels}}
                             default:
                                 return amount {{divide}} parts;
                         }
                     }
                 }
                 """;
    }

    [TestMethod]
    public Task WD8302_StateChangesThatCannotResizeTheCollection_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed record Point(int X, int Y);

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static ImmutableArray<int> FreshBuilder(IReadOnlyList<int> values)
                               {
                                   var builder = ImmutableArray.CreateBuilder<int>();
                                   for (var index = 0; index < values.Count; index++)
                                   {
                                       builder.Add(values[index]);
                                       builder.Add(values[index] * 2);
                                   }

                                   return builder.ToImmutable();
                               }

                               public static int FreshCopy(List<int> values)
                               {
                                   var copy = ImmutableList.Create(1).ToBuilder();
                                   var other = new List<int> { 1 };
                                   if (values.Count == 0)
                                       return 0;

                                   copy.Add(2);
                                   other.Clear();
                                   return values[0] + copy.Count;
                               }

                               public static int DelegateCall(IReadOnlyList<int> values, Func<int, int> map)
                               {
                                   var sum = 0;
                                   for (var index = 0; index < values.Count; index++)
                                   {
                                       sum += map(values[index]);
                                       sum += values[index];
                                   }

                                   return sum;
                               }

                               public static int CoreCallWithoutTheCollection(IReadOnlyList<int> values, int index)
                               {
                                   if (index < 0 || index >= values.Count)
                                       return 0;

                                   var weight = Weight(index);
                                   var point = new Point(1, 2);
                                   return values[index] * weight + point.X;
                               }

                               public static string UnrelatedBuilder(List<string> names)
                               {
                                   var text = new StringBuilder();
                                   if (names.Count == 0)
                                       return "";

                                   text.Append('x');
                                   return names[0] + text.Length;
                               }

                               public static int OrdinalSet(List<string> names)
                               {
                                   var seen = new HashSet<string>(StringComparer.Ordinal);
                                   if (names.Count == 0)
                                       return 0;

                                   seen.Add("x");
                                   return names[0].Length + seen.Count;
                               }

                               public static List<int> ReturnedAtTheEnd(List<int> values)
                               {
                                   var result = new List<int>();
                                   for (var index = 0; index < values.Count; index++)
                                   {
                                       result.Add(1);
                                       result.Add(values[index]);
                                   }

                                   return result;
                               }

                               public static int WrittenByKey(List<string> names)
                               {
                                   var counts = new Dictionary<string, int>();
                                   if (names.Count == 0)
                                       return 0;

                                   counts["x"] = 1;
                                   return names[0].Length + counts.Count;
                               }

                               public static int OwnEnumerator(List<int> values, List<int> other)
                               {
                                   var cursor = other.GetEnumerator();
                                   if (values.Count == 0)
                                       return 0;

                                   cursor.MoveNext();
                                   return values[0] + cursor.Current;
                               }

                               public static int InitializersBetween(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var other = new List<int> { 1, 2 };
                                   var byName = new Dictionary<string, int> { ["a"] = 1 };
                                   Func<List<int>> make = () => new List<int> { 3 };
                                   return values[0] + other.Count + byName.Count + make().Count;
                               }

                               public static int StructLocal(List<int> values)
                               {
                                   var pair = (Left: 1, Right: 2);
                                   if (values.Count == 0)
                                       return 0;

                                   pair.Left = 5;
                                   return values[0] + pair.Left;
                               }

                               private static int Weight(int index) => index + 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ChangesThatMayResizeTheCollection_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int SameType(List<int> values, List<int> other)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   other.Clear();
                                   return {|WD8302:values[0]|};
                               }

                               public static int Grown(List<int> values, int index)
                               {
                                   if (index < 0 || index >= values.Count)
                                       return 0;

                                   values.Add(1);
                                   return {|WD8302:values[index]|};
                               }

                               public static int ThroughInterface(IList<int> values, List<int> other)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   other.Clear();
                                   return {|WD8302:values[0]|};
                               }

                               public static int FreshButShared()
                               {
                                   var created = new List<int> { 1 };
                                   var values = created;
                                   if (values.Count == 0)
                                       return 0;

                                   created.Clear();
                                   return {|WD8302:values[0]|};
                               }

                               public static int AnyOtherCollection(List<int> values, HashSet<string> names)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   names.Clear();
                                   return {|WD8302:values[0]|};
                               }

                               public static int AnyStorageWrite(IReadOnlyList<int> values, int[] marks)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   {|WD8302:marks[0]|} = 1;
                                   return {|WD8302:values[0]|};
                               }

                               public static int ClosureOutlivesItsReturn()
                               {
                                   Action clear = () => { };
                                   var items = Make();
                                   if (items.Count == 0)
                                       return 0;

                                   clear();
                                   return {|WD8302:items[0]|};

                                   List<int> Make()
                                   {
                                       var made = new List<int>();
                                       made.Add(1);
                                       clear = () => made.Clear();
                                       return made;
                                   }
                               }

                               public static int LocalFunctionThatClears(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var cleared = Clear();
                                   return {|WD8302:values[0]|} + cleared;

                                   int Clear()
                                   {
                                       values.Clear();
                                       return 0;
                                   }
                               }

                               public static int LambdaThatClears(List<int> values, List<int> others)
                               {
                                   Action<int> clear = _ => values.Clear();
                                   if (values.Count == 0)
                                       return 0;

                                   others.ForEach(clear);
                                   return {|WD8302:values[0]|};
                               }

                               public static int TestOutsideTheLambda(IReadOnlyList<int> values)
                                   => values.Count > 0 ? Use(() => {|WD8302:values[0]|}) : 0;

                               public static IEnumerable<int> AfterYield(List<int> values)
                               {
                                   if (values.Count > 0)
                                   {
                                       yield return 0;
                                       yield return {|WD8302:values[0]|};
                                   }
                               }

                               public static async Task<int> AfterAwait(List<int> values, Task gate)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   await gate;
                                   return {|WD8302:values[0]|};
                               }

                               private static int Use(Func<int> read) => read();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_CallsBetweenTestAndUse_NoReport()
    {
        // WD8302 checks what the member itself does. The code it calls is held to the other core rules: WD8105
        // reports the clear in Drained (WD8105_ChangesThatCalledCoreCodeMakes_Reports), and WD8201 and WD8202
        // report the storage that Reset writes (WD8201_StorageThatCalledCoreCodeWrites_Reports,
        // WD8202_SettablePropertyThatCalledCoreCodeWrites_Reports). Delegate, interface and virtual calls on Pure
        // types are trusted.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Store
                           {
                               private readonly List<int> _values = [1];

                               private int Drained
                               {
                                   get
                                   {
                                       _values.Clear();
                                       return 0;
                                   }
                               }

                               public int Getter()
                               {
                                   if (_values.Count == 0)
                                       return 0;

                                   var drained = Drained;
                                   return _values[0] + drained;
                               }

                               public int AnyCoreCall()
                               {
                                   if (_values.Count == 0)
                                       return 0;

                                   var one = One();
                                   return _values[0] + one;
                               }

                               public int NothingBetween() => _values.Count > 0 ? _values[0] : 0;

                               private static int One() => 1;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Box(int parts, int[] items)
                           {
                               private int _mutable = parts;
                               private readonly List<int> _list = [1, 2];

                               private int Total => _list.Count;

                               public int Settable { get; set; } = parts;

                               public int CapturedParameter(int amount)
                               {
                                   if (parts == 0)
                                       return 0;

                                   Reset();
                                   return amount / parts;
                               }

                               public int CapturedArray(int index)
                               {
                                   if (index < 0 || index >= items.Length)
                                       return 0;

                                   Reset();
                                   return items[index];
                               }

                               public int MutableField(int amount)
                               {
                                   if (_mutable == 0)
                                       return 0;

                                   Reset();
                                   return amount / _mutable;
                               }

                               public int SettableProperty(int amount)
                               {
                                   if (Settable == 0)
                                       return 0;

                                   Reset();
                                   return amount / Settable;
                               }

                               public int ComputedProperty(int amount)
                               {
                                   if (Total == 0)
                                       return 0;

                                   var one = One();
                                   return amount / Total + one;
                               }

                               private static int One() => 1;

                               private void Reset()
                               {
                                   _mutable = 0;
                                   Settable = 0;
                                   parts = 0;
                                   items = [];
                                   _list.Clear();
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int HandedOver(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var counted = Count(values);
                                   return values[0] + counted;
                               }

                               public static int InsideATuple(List<int> values)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var kind = KindOf((values, 1));
                                   return values[0] + kind;
                               }

                               public static int AsObject(List<int> values, object other)
                               {
                                   if (values.Count == 0)
                                       return 0;

                                   var seen = Inspect(other);
                                   return values[0] + seen;
                               }

                               public static int ByComparer(List<int> items, IComparer<int> order)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   var compared = order.Compare(1, 2);
                                   return items[0] + compared;
                               }

                               public static int ByDelegate(List<int> items, Func<int> step)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   var stepped = step();
                                   return items[0] + stepped;
                               }

                               public static int ByVirtualCall(List<int> items, object other)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   var same = other.Equals(items);
                                   return same ? items[0] : 0;
                               }

                               private static int Count(List<int> values) => values.Count;

                               private static int KindOf((List<int> Values, int Kind) pair) => pair.Kind;

                               private static int Inspect(object value) => 0;
                           }

                           [Ward.FunctionalCore]
                           public struct Money(decimal amount, int parts)
                           {
                               private readonly decimal _amount = amount;
                               private readonly int _parts = parts;

                               public decimal Share()
                               {
                                   if (_parts == 0)
                                       return 0m;

                                   var weight = Weight();
                                   return _amount / _parts * weight;
                               }

                               private int Weight() => 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SystemStructMethodBetween_Reports()
    {
        // A System struct method that is not readonly can change its receiver.
        return VerifyAsync("""
                           using System;
                           using System.Text.Json;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Depth(ReadOnlySpan<byte> json, int total)
                               {
                                   var reader = new Utf8JsonReader(json);
                                   if (reader.CurrentDepth == 0)
                                       return 0;

                                   reader.Read();
                                   return total {|WD8302:/|} reader.CurrentDepth;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_InAndRefReadonlyParameters_Reports()
    {
        // A reference parameter shares its storage with the caller's variable, so a test on it proves nothing,
        // also for a collection whose size is fixed.
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int InCollection(in ImmutableArray<int> values, int index)
                                   => index >= 0 && index < values.Length ? {|WD8302:values[index]|} : 0;

                               public static int InIndex(int[] values, in int index)
                                   => index >= 0 && index < values.Length ? {|WD8302:values[index]|} : 0;

                               public static int ReadonlyReference(ref readonly int[] values) => values.Length > 0 ? {|WD8302:values[0]|} : 0;

                               public static int InDivisor(int amount, in int parts) => parts != 0 ? amount {|WD8302:/|} parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_UnsignedBoundsIdiom_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Below(int[] values, int index) => (uint)index < (uint)values.Length ? values[index] : 0;

                               public static int EarlyExit(List<int> values, int index)
                               {
                                   if ((uint)index >= (uint)values.Count)
                                       return 0;

                                   return values[index];
                               }

                               public static int[] Tail(int[] values, int start) => (uint)start <= (uint)values.Length ? values[start..] : [];

                               public static int Mirrored(int[] values, int index) => (uint)values.Length > (uint)index ? values[index] : 0;

                               public static int Shifted(int[] values, int index) => (uint)(index - 1) < (uint)values.Length ? values[index - 1] : 0;

                               public static int Constant(int[] values, int index) => (uint)index < 3u && values.Length > 3 ? values[index] : 0;

                               public static int Long(int[] values, long index)
                               {
                                   long length = values.Length;
                                   return (ulong)index < (ulong)length ? values[index] : 0;
                               }

                               public static int Native(int[] values, nint index)
                               {
                                   nint length = values.Length;
                                   return (nuint)index < (nuint)length ? values[index] : 0;
                               }

                               public static int Equality(int amount, int parts) => (uint)parts != 0u ? amount / parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_UnsignedComparisonThatLetsABadIndexThrough_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int OneTooFar(int[] values, int index) => (uint)index <= (uint)values.Length ? {|WD8302:values[index]|} : 0;

                               public static int OtherBound(int[] values, int index, int bound)
                                   => (uint)index < (uint)bound ? {|WD8302:values[index]|} : 0;

                               public static int Reversed(int[] values, int index) => (uint)index > (uint)values.Length ? {|WD8302:values[index]|} : 0;

                               public static int Huge(int[] values, int index) => (uint)index < 3_000_000_000u ? {|WD8302:values[index]|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_HoistedSize_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Ascending(int[] values)
                               {
                                   var length = values.Length;
                                   var sum = 0;
                                   for (var index = 0; index < length; index++)
                                       sum += values[index];
                                   return sum;
                               }

                               public static int Descending(int[] values)
                               {
                                   var length = values.Length;
                                   var sum = 0;
                                   for (var index = length - 1; index >= 0; index--)
                                       sum += values[index];
                                   return sum;
                               }

                               public static int Last(int[] values)
                               {
                                   var last = values.Length - 1;
                                   return last >= 0 ? values[last] : 0;
                               }

                               public static int Unchanged(List<int> values)
                               {
                                   var count = values.Count;
                                   return count > 0 ? values[count - 1] : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_HoistedSizeThatNoLongerHolds_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Written(int[] values)
                               {
                                   var length = values.Length;
                                   length++;
                                   var sum = 0;
                                   for (var index = 0; index < length; index++)
                                       sum += {|WD8302:values[index]|};
                                   return sum;
                               }

                               public static int Reassigned(int[] values, int[] others)
                               {
                                   var length = values.Length;
                                   values = others;
                                   var sum = 0;
                                   for (var index = 0; index < length; index++)
                                       sum += {|WD8302:values[index]|};
                                   return sum;
                               }

                               public static int Resized(List<int> values)
                               {
                                   var count = values.Count;
                                   values.Clear();
                                   return count > 0 ? {|WD8302:values[count - 1]|} : 0;
                               }

                               public static int GrowsInTheLoop(List<int> values)
                               {
                                   var count = values.Count;
                                   var sum = 0;
                                   for (var index = 0; index < count; index++)
                                   {
                                       sum += {|WD8302:values[index]|};
                                       values.{|WD8302:RemoveAt|}(0);
                                   }

                                   return sum;
                               }

                               public static int OtherCollection(int[] values, int[] others)
                               {
                                   var length = others.Length;
                                   return length > 0 ? {|WD8302:values[length - 1]|} : 0;
                               }

                               public static int InALambda(List<int> values)
                               {
                                   var count = values.Count;
                                   Func<int> last = () => count > 0 ? {|WD8302:values[count - 1]|} : 0;
                                   return last();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WriteInsideTheOperationBeforeItFails_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int AssignedInTheLeftOperand(int parts)
                               {
                                   if (parts != 0)
                                       return (parts = 0) {|WD8302:/|} parts;

                                   return 0;
                               }

                               public static int DecrementedInTheLeftOperand(int parts)
                               {
                                   if (parts != 0)
                                       return parts-- {|WD8302:/|} parts;

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_FinallyBetweenCatchFilterAndHandler_Reports()
    {
        // The filter runs before the inner finally; the handler runs after it.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Divisor(int amount, int parts)
                               {
                                   try
                                   {
                                       try
                                       {
                                           return Fail();
                                       }
                                       finally
                                       {
                                           parts = 0;
                                       }
                                   }
                                   catch (InvalidOperationException) when (parts != 0)
                                   {
                                       return amount {|WD8302:/|} parts;
                                   }
                               }

                               public static int Element(List<int> values)
                               {
                                   try
                                   {
                                       try
                                       {
                                           return Fail();
                                       }
                                       finally
                                       {
                                           values.Clear();
                                       }
                                   }
                                   catch (InvalidOperationException) when (values.Count > 0)
                                   {
                                       return {|WD8302:values[0]|};
                                   }
                               }

                               private static int Fail() => throw new InvalidOperationException();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StateBehindAGetterChangedBetween_Reports()
    {
        // A computed property or a System property of an object reads state that a write or a mutating call in the
        // member can change, whichever reference the member writes it through.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               private readonly List<int> _list = [1, 2];
                               private readonly int[] _cells = [1];

                               private int Total => _list.Count;

                               private int First => _cells.Length > 0 ? _cells[0] : 0;

                               public int ComputedProperty(int amount)
                               {
                                   if (Total == 0)
                                       return 0;

                                   _list.Clear();
                                   return amount {|WD8302:/|} Total;
                               }

                               public int ComputedOverAnElement(int amount)
                               {
                                   if (First == 0)
                                       return 0;

                                   {|WD8302:_cells[0]|} = 0;
                                   return amount {|WD8302:/|} First;
                               }

                               public static int Clock(int amount)
                                   => System.DateTime.Now.Second != 0 ? amount {|WD8302:/|} System.DateTime.Now.Second : 0;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Window(List<int> source)
                           {
                               public int Size => source.Count;
                           }

                           [Ward.FunctionalCore]
                           public static class Views
                           {
                               public static int CorePropertyOverAClearedList(int total)
                               {
                                   var list = new List<int> { 1 };
                                   var window = new Window(list);
                                   if (window.Size == 0)
                                       return 0;

                                   list.Clear();
                                   return total {|WD8302:/|} window.Size;
                               }

                               public static int KeysOfAClearedDictionary(int total)
                               {
                                   var byId = new Dictionary<int, int> { [1] = 1 };
                                   var keys = byId.Keys;
                                   if (keys.Count == 0)
                                       return 0;

                                   byId.Clear();
                                   return total {|WD8302:/|} keys.Count;
                               }

                               public static int KeysOfAClearedSortedList()
                               {
                                   var sorted = new SortedList<int, int> { [1] = 1 };
                                   var keys = sorted.Keys;
                                   if (keys.Count == 0)
                                       return 0;

                                   sorted.Clear();
                                   return {|WD8302:keys[0]|};
                               }

                               public static int ReadOnlyViewOfAClearedList(int total)
                               {
                                   var list = new List<int> { 1 };
                                   var view = list.AsReadOnly();
                                   if (view.Count == 0)
                                       return 0;

                                   list.Clear();
                                   return total {|WD8302:/|} view.Count;
                               }

                               public static int WrapperClearsTheParameter(IList<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   var view = new System.Collections.ObjectModel.Collection<int>(items);
                                   view.{|WD8302:Clear|}();
                                   return {|WD8302:items[0]|};
                               }

                               public static int InitializerFillsAWrapper(List<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   var view = new System.Collections.ObjectModel.Collection<int>(items) { {|WD8302:1|} };
                                   return {|WD8302:items[0]|} + view.Count;
                               }

                               public static int WrapperClearsAFreshList()
                               {
                                   var list = new List<int> { 1 };
                                   var view = new System.Collections.ObjectModel.Collection<int>(list);
                                   if (list.Count == 0)
                                       return 0;

                                   view.{|WD8302:Clear|}();
                                   return {|WD8302:list[0]|};
                               }

                               public static int MovedEnumerator(IEnumerator<int> cursor, int total)
                               {
                                   if (cursor.Current == 0)
                                       return 0;

                                   cursor.MoveNext();
                                   return total {|WD8302:/|} cursor.Current;
                               }
                           }

                           public class Base
                           {
                               public virtual int Divisor { get; } = 1;
                           }

                           public sealed class Derived : Base
                           {
                               public int Current = 1;
                               public override int Divisor => Current;
                           }

                           [Ward.FunctionalCore]
                           public static class Overrides
                           {
                               public static int VirtualAutomaticProperty(Base shape, Derived other, int total)
                               {
                                   if (shape.Divisor == 0)
                                       return 0;

                                   other.Current = 0;
                                   return total {|WD8302:/|} shape.Divisor;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SharedStorageOrGetterWhileOtherCodeRuns_Reports()
    {
        // Other code runs across an await or a yield return, and a lambda can run after the test.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public sealed class Box(int parts)
                           {
                               private int _mutable = parts;
                               private readonly List<int> _list = [1];

                               private int Total => _list.Count;

                               public int Settable { get; set; } = parts;

                               public async Task<int> MutableFieldAcrossAwait(int amount, Task gate)
                               {
                                   if (_mutable == 0)
                                       return 0;

                                   await gate;
                                   return amount {|WD8302:/|} _mutable;
                               }

                               public IEnumerable<int> SettablePropertyAcrossYield(int amount)
                               {
                                   if (Settable == 0)
                                       yield break;

                                   yield return 0;
                                   yield return amount {|WD8302:/|} Settable;
                               }

                               public async Task<int> CapturedParameterAcrossAwait(int amount, Task gate)
                               {
                                   if (parts == 0)
                                       return 0;

                                   await gate;
                                   return amount {|WD8302:/|} parts;
                               }

                               public int GetterReadInALambda(int amount) => Total != 0 ? Apply(() => amount {|WD8302:/|} Total) : 0;

                               public int MutableFieldReadInALambda(int amount) => _mutable != 0 ? Apply(() => amount {|WD8302:/|} _mutable) : 0;

                               private static int Apply(Func<int> read) => read();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StorageThatNothingBetweenChanges_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Box(int parts)
                           {
                               private readonly int _parts = parts;
                               private readonly List<int> _list = [1, 2];

                               private int Total => _list.Count;

                               public int Fixed { get; } = parts;

                               public int ReadonlyField(int amount)
                               {
                                   if (_parts == 0)
                                       return 0;

                                   var one = One();
                                   return amount / _parts + one;
                               }

                               public int AutomaticProperty(int amount)
                               {
                                   if (Fixed == 0)
                                       return 0;

                                   var one = One();
                                   return amount / Fixed + one;
                               }

                               public int ComputedProperty(int amount) => Total != 0 ? amount / Total : 0;

                               public int CapturedParameter(int amount) => parts != 0 ? amount / parts : 0;

                               private static int One() => 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReferenceHandedBackByACall_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int RefResult(int amount, int parts)
                               {
                                   ref var alias = ref Same(ref parts);
                                   if (parts == 0)
                                       return 0;

                                   alias = 0;
                                   return amount {|WD8302:/|} parts;
                               }

                               public static int SpanOverTheDivisor(int amount, int parts)
                               {
                                   var view = new Span<int>(ref parts);
                                   if (parts == 0)
                                       return 0;

                                   view.Clear();
                                   return amount {|WD8302:/|} parts;
                               }

                               private static ref int Same(ref int value) => ref value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReferencePassedToACallThatKeepsNone_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Swapped(int amount, int parts, int other)
                               {
                                   Swap(ref parts, ref other);
                                   if (parts == 0)
                                       return 0;

                                   return amount / parts;
                               }

                               private static int Swap(ref int first, ref int second)
                               {
                                   (first, second) = (second, first);
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NarrowLoopVariableWraps_Reports()
    {
        // A byte counts 250, ..., 255, 0, 1, ... while the array has more than 255 elements.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int FromOffset(int[] values)
                               {
                                   var sum = 0;
                                   for (byte index = 250; index < values.Length; index++)
                                       sum += {|WD8302:values[index - 250]|};
                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WideOrUnsignedLoopVariable_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Long(int[] values)
                               {
                                   var sum = 0;
                                   for (long index = 1; index < values.Length; index++)
                                       sum += values[index - 1];
                                   return sum;
                               }

                               public static int Byte(int[] values)
                               {
                                   var sum = 0;
                                   for (byte index = 0; index < values.Length; index++)
                                       sum += values[index];
                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_AsConversionAsTheNullableSubject_Reports()
    {
        // value as int? is null for a value of another type, so a null test on value says nothing about it.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Read(System.IComparable value) => value is not null ? (value as int?).{|WD8302:Value|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizeFromAnExtensionOrHidingProperty_Reports()
    {
        // Only the collection's own System property is its size.
        return VerifyAsync("""
                           public static class SizeExtensions
                           {
                               extension(int[] values)
                               {
                                   public int Count => values.Length + 1;
                                   public bool IsEmpty => false;
                               }
                           }

                           public sealed class Padded : System.Collections.Generic.List<int>
                           {
                               public new int Count => base.Count + 1;
                           }

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Extension(int[] values, int i) => i >= 0 && i < values.Count ? {|WD8302:values[i]|} : 0;

                               public static int ExtensionIsEmpty(int[] values) => !values.IsEmpty ? {|WD8302:values[0]|} : 0;

                               public static int Hidden(Padded list, int i) => i >= 0 && i < list.Count ? {|WD8302:list[i]|} : 0;

                               public static int HiddenInAPattern(Padded list) => list is { Count: > 0 } ? {|WD8302:list[0]|} : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SizeFromTheOwnSystemProperty_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Numbers : List<int>;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int Inherited(Numbers list, int i) => i >= 0 && i < list.Count ? list[i] : 0;

                               public static int InAPattern(Numbers list) => list is { Count: > 0 } ? list[0] : 0;

                               public static int ThroughAnInterface(IReadOnlyList<int> list) => list.Count > 0 ? list[0] : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StructReplacedThroughThis_Reports()
    {
        return VerifyAsync("""
                           public static class Resetter
                           {
                               public static void Reset(ref Split value) => value = default;
                           }

                           [Ward.FunctionalCore]
                           public struct Split
                           {
                               private readonly int _divisor;

                               public Split(int divisor) => _divisor = divisor;

                               public int Assigned(int total)
                               {
                                   if (_divisor == 0)
                                       return 0;

                                   this = default;
                                   return total {|WD8302:/|} _divisor;
                               }

                               public int HandedByReference(int total)
                               {
                                   if (_divisor == 0)
                                       return 0;

                                   Resetter.Reset(ref this);
                                   return total {|WD8302:/|} _divisor;
                               }

                               public int Aliased(int total)
                               {
                                   ref var self = ref this;
                                   if (_divisor == 0)
                                       return 0;

                                   self = default;
                                   return total {|WD8302:/|} _divisor;
                               }
                           }

                           [Ward.FunctionalCore]
                           public struct Kept(int divisor)
                           {
                               public int Assigned(int total)
                               {
                                   if (divisor == 0)
                                       return 0;

                                   this = default;
                                   return total {|WD8302:/|} divisor;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_AwaitForeachAndAwaitUsingBetween_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static async Task<int> AfterAwaitForeach(List<int> items, IAsyncEnumerable<int> ticks)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   await foreach (var tick in ticks)
                                   {
                                   }

                                   return {|WD8302:items[0]|};
                               }

                               public static async Task<int> InsideAwaitForeach(List<int> items, IAsyncEnumerable<int> ticks)
                               {
                                   var sum = 0;
                                   if (items.Count == 0)
                                       return 0;

                                   await foreach (var tick in ticks)
                                       sum += {|WD8302:items[0]|} + tick;

                                   return sum;
                               }

                               public static async Task<int> AfterAwaitUsing(List<int> items, IAsyncDisposable resource)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   await using (resource)
                                   {
                                   }

                                   return {|WD8302:items[0]|};
                               }

                               public static async Task<int> AfterAwaitUsingDeclaration(List<int> items, IAsyncDisposable resource)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   {
                                       await using var held = resource;
                                   }

                                   return {|WD8302:items[0]|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_MutatingMethodGroupInTheMember_Reports()
    {
        // A delegate made from a mutating method group runs whenever it is invoked.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int HandedToACall(List<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   Run(items.Clear);
                                   return {|WD8302:items[0]|};
                               }

                               public static int MadeBeforeTheTest(List<int> items)
                               {
                                   Action clear = items.Clear;
                                   if (items.Count == 0)
                                       return 0;

                                   clear();
                                   return {|WD8302:items[0]|};
                               }

                               private static int Run(Action action) => 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_CollectionsMarshalSetCountBetween_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Runtime.InteropServices;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int First(List<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   CollectionsMarshal.SetCount(items, 0);
                                   return {|WD8302:items[0]|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ChangeThroughTheSubjectsOwnFreshObject_Reports()
    {
        // A fresh local is apart from every other object, not from a change made through itself.
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int ClearedList()
                               {
                                   var list = new List<int> { 7 };
                                   if (list.Count > 0)
                                   {
                                       list.Clear();
                                       return {|WD8302:list[0]|};
                                   }

                                   return -1;
                               }

                               public static int ClearedText()
                               {
                                   var text = new StringBuilder();
                                   text.Append('a');
                                   if (text.Length != 0)
                                   {
                                       text.Clear();
                                       return 10 {|WD8302:/|} text.Length;
                                   }

                                   return 0;
                               }

                               public static int ShrunkBuilder()
                               {
                                   var builder = ImmutableArray.CreateBuilder<int>();
                                   builder.Add(3);
                                   if (builder.Count > 0)
                                   {
                                       builder.RemoveAt(0);
                                       return {|WD8302:builder[0]|};
                                   }

                                   return -1;
                               }

                               public static int EmptiedBuilder()
                               {
                                   var builder = ImmutableArray.CreateBuilder<int>();
                                   builder.Add(3);
                                   if (builder.Count > 0)
                                   {
                                       builder.Count = 0;
                                       return {|WD8302:builder[0]|};
                                   }

                                   return -1;
                               }

                               public static int MovedCursor()
                               {
                                   IEnumerator<int> cursor = new List<int> { 5 }.GetEnumerator();
                                   _ = cursor.MoveNext();
                                   if (cursor.Current != 0)
                                   {
                                       _ = cursor.MoveNext();
                                       return 10 {|WD8302:/|} cursor.Current;
                                   }

                                   return 0;
                               }

                               public static int MovedNullableCursor()
                               {
                                   IEnumerator<int?> cursor = new List<int?> { 5 }.GetEnumerator();
                                   _ = cursor.MoveNext();
                                   if (cursor.Current.HasValue)
                                   {
                                       _ = cursor.MoveNext();
                                       return cursor.Current.{|WD8302:Value|};
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ChangeThroughAnotherFreshObject_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int OtherListChanged()
                               {
                                   var list = new List<int> { 7 };
                                   var log = new List<int>();
                                   if (list.Count > 0)
                                   {
                                       log.Add(1);
                                       return list[0] + log.Count;
                                   }

                                   return -1;
                               }

                               public static int OtherTextChanged()
                               {
                                   var text = new StringBuilder("a");
                                   var note = new StringBuilder();
                                   if (text.Length != 0)
                                   {
                                       note.Append('b');
                                       return 10 / text.Length + note.Length;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    private const string ReferencedHolder = """
                                            using System.Collections.Generic;
                                            using System.Runtime.CompilerServices;

                                            [Ward.FunctionalCore]
                                            public sealed class Holder(List<int> items)
                                            {
                                                public int Size { [CompilerGenerated] get => items.Count; }

                                                public int Fixed { get; } = items.Count;
                                            }
                                            """;

    [TestMethod]
    public Task WD8302_ReferencedPropertyChangedBetween_Reports()
    {
        // From metadata, a getter that carries the compiler's mark by hand is still a computed getter. A build sees no
        // private member of a referenced assembly, so an automatic property counts as computed there too.
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8302", """
            using System.Collections.Generic;

            [Ward.FunctionalCore]
            public static class Use
            {
                public static int MarkedGetter()
                {
                    var list = new List<int> { 1 };
                    var holder = new Holder(list);
                    if (holder.Size != 0)
                    {
                        list.Clear();
                        return 10 {|WD8302:/|} holder.Size;
                    }

                    return 0;
                }

                public static int AutomaticProperty()
                {
                    var list = new List<int> { 1 };
                    var holder = new Holder(list);
                    if (holder.Fixed != 0)
                    {
                        list.Clear();
                        return 10 {|WD8302:/|} holder.Fixed;
                    }

                    return 0;
                }
            }
            """, ReferencedHolder, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8302_ReferencedPropertyWithNothingBetween_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8302", """
            using System.Collections.Generic;

            [Ward.FunctionalCore]
            public static class Use
            {
                public static int MarkedGetter(Holder holder) => holder.Size != 0 ? 10 / holder.Size : 0;

                public static int AutomaticProperty(Holder holder)
                {
                    if (holder.Fixed == 0)
                        return 0;

                    var list = new List<int> { 1 };
                    return 10 / holder.Fixed + list.Count;
                }
            }
            """, ReferencedHolder, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8302_TableRowsWithoutPrecondition_Reports()
    {
        // B5, B7, B8, B9 and B13 of the 2026-11-28 review: partial rows of the member table without a precondition
        // report at every use, constructors at the written type name or at the new keyword.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Rows
                           {
                               public static ImmutableDictionary<string, int> Scores(ImmutableArray<(string Name, int Score)> entries)
                                   => entries.{|WD8302:ToImmutableDictionary|}(static entry => entry.Name, static entry => entry.Score);

                               public static ImmutableDictionary<string, int> Register(ImmutableDictionary<string, int> prices, string name)
                                   => prices.{|WD8302:Add|}(name, 1);

                               public static DateTime Day(int year, int month, int day) => new {|WD8302:DateTime|}(year, month, day);

                               public static DateTime Target(int year) => {|WD8302:new|}(year, 1, 1);

                               public static DateTime Qualified(int year) => new System.{|WD8302:DateTime|}(year, 1, 1);

                               public static string Fill(string format, int value) => string.{|WD8302:Format|}(CultureInfo.InvariantCulture, format, value);

                               public static Func<string, IFormatProvider, int> Group() => int.{|WD8302:Parse|};

                               public static int Keyed(string key) => new Dictionary<string, int> { {|WD8302:{ key, 1 }|} }.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PreconditionsLeftOpen_Reports()
    {
        // B2, B3, B4, B6 and B12: a precondition that the constants and the path condition leave open reports.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Open
                           {
                               public static int Limit(int value, int low, int high) => Math.{|WD8302:Clamp|}(value, low, high);

                               public static int Swapped(int value) => Math.{|WD8302:Clamp|}(value, 10, 1);

                               public static (int, int) Share(int total, int parts) => Math.{|WD8302:DivRem|}(total, parts);

                               public static string Tail(string text, int start) => text.{|WD8302:Substring|}(start);

                               public static string Head(string text, int length) => text.{|WD8302:Substring|}(0, length);

                               public static string Window(string text, int start, int length)
                                   => start >= 0 && length >= 0 ? text.{|WD8302:Substring|}(start, length) : text;

                               public static ImmutableArray<int> Without(ImmutableArray<int> values, int index) => values.{|WD8302:RemoveAt|}(index);

                               public static IEnumerable<int> FirstNumbers(int count) => Enumerable.{|WD8302:Range|}(0, count);

                               public static IEnumerable<int> Negative() => Enumerable.{|WD8302:Range|}(0, -1);

                               public static List<int> Sized(int capacity) => new {|WD8302:List|}<int>(capacity);

                               public static decimal Rounded(decimal value, int decimals) => Math.{|WD8302:Round|}(value, decimals);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PreconditionsMetByConstantsAndGuards_NoReport()
    {
        // Everyday calls whose constant arguments or enclosing tests leave no failing value.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Met
                           {
                               public static int Percent(int value) => Math.Clamp(value, 0, 100);

                               public static double Ratio(double value) => Math.Clamp(value, 0.0, 1.0);

                               public static decimal Cents(decimal value) => Math.Round(value, 2);

                               public static IEnumerable<int> Indices(int[] values) => Enumerable.Range(0, values.Length);

                               public static IEnumerable<int> Ten() => Enumerable.Range(1, 10);

                               public static string Prefix(string text) => text.Length >= 3 ? text.Substring(0, 3) : text;

                               public static string Head(string text, int length)
                                   => length >= 0 && length <= text.Length ? text.Substring(0, length) : text;

                               public static string Tail(string text, int start)
                               {
                                   if (start < 0 || start > text.Length)
                                       return "";

                                   return text.Substring(start) + text.Substring(start, text.Length - start);
                               }

                               public static (int, int) Share(int total, int parts) => parts != 0 ? Math.DivRem(total, parts) : (0, 0);

                               public static ImmutableArray<int> Without(ImmutableArray<int> values, int index)
                                   => index >= 0 && index < values.Length ? values.RemoveAt(index) : values;

                               public static ReadOnlySpan<char> Last(ReadOnlySpan<char> text) => text.Length > 0 ? text.Slice(text.Length - 1, 1) : text;

                               public static string[] Pair(string text) => text.Split(',', 2, StringSplitOptions.TrimEntries);

                               public static bool Same(string left, string right) => string.Equals(left, right, StringComparison.Ordinal);

                               public static List<int> Buffer() => new List<int>(16);

                               public static string Padded(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(4, '0');
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PartialRowsThatLookTotal_Reports()
    {
        // Measured for the member table: an invalid style combination or a single-character format that is no standard
        // format throws in TryParseExact, two matches throw in SingleOrDefault, values without IComparable throw in Min
        // and MinBy, and the range arguments of ToBase64CharArray can lie outside the arrays.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Globalization;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class LookTotal
                           {
                               public static DateTime? When(string text)
                                   => DateTime.{|WD8302:TryParseExact|}(text, "yyyy", CultureInfo.InvariantCulture,
                                       DateTimeStyles.AssumeLocal | DateTimeStyles.AssumeUniversal, out var value)
                                       ? value
                                       : null;

                               public static int Only(IEnumerable<int> xs) => xs.{|WD8302:SingleOrDefault|}(x => x > 0);

                               public static int OnlyOne(ImmutableArray<int> xs) => xs.{|WD8302:SingleOrDefault|}();

                               public static object? Minimum(IEnumerable<object> items) => items.{|WD8302:Min|}();

                               public static string? Shortest(IEnumerable<string> names) => names.{|WD8302:MinBy|}(name => (object)name.Length);

                               public static int EncodeTo(byte[] value, char[] output) => Convert.{|WD8302:ToBase64CharArray|}(value, 0, value.Length, output, 0);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_TotalAndLimitRows_NoReport()
    {
        // B1, B10 and B11: limit rows fail only at the edge of a numeric range. Members without a row are trusted.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Silent
                           {
                               public static int Magnitude(int value) => Math.Abs(value);

                               public static int Sum(int a, int b) => checked(a + b);

                               public static decimal Product(decimal a, decimal b) => a * b;

                               public static DateTime Later(DateTime day) => day.AddDays(1);

                               public static ImmutableArray<int> More(ImmutableArray<int> values) => values.Add(1);

                               public static string Text(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PartialOperatorsConversionsAndSetters_Reports()
    {
        return VerifyAsync("""
                           using System.Collections;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Operators
                           {
                               public static byte Low(BigInteger value) => {|WD8302:(byte)value|};

                               public static BitArray Resize(int length)
                               {
                                   var bits = new BitArray(8);
                                   bits.{|WD8302:Length|} = length;
                                   return bits;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PredefinedDecimalConversion_NoReport()
    {
        // C# counts the conversions between decimal and the integral types as predefined, so the operation carries no
        // operator method and the rows of decimal's op_Explicit are not consulted. (int)amount throws outside the int
        // range all the same; this test pins the boundary.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Money
                           {
                               public static int Whole(decimal amount) => (int)amount;

                               public static int Bounded(decimal amount) => amount > -1000m && amount < 1000m ? (int)amount : 0;

                               public static int Constant() => (int)12.5m;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SetterWithItsPreconditionMet_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections;

                           [Ward.FunctionalCore]
                           public static class Setters
                           {
                               public static BitArray Cleared()
                               {
                                   var bits = new BitArray(8);
                                   bits.Length = 0;
                                   return bits;
                               }

                               public static BitArray Resized(int length)
                               {
                                   var bits = new BitArray(8);
                                   if (length >= 0)
                                       bits.Length = length;

                                   return bits;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DefaultComparerOverComparableTypes_NoReport()
    {
        // comparable(T): the element or key type converts to IComparable<T> or IComparable, by its own interface, a
        // constraint or the contravariance of IComparable<in T>; Nullable<T> and tuples of comparable parts count too.
        // nullable(T): Min and MinBy give null for an empty source of a reference type. comparer(comparer): a comparer
        // that is not null and not Comparer<T>.Default orders the values itself.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public abstract class Rank : IComparable<Rank>
                           {
                               public int CompareTo(Rank? other) => 0;
                           }

                           public sealed class Square : Rank;

                           public sealed class Shape;

                           [Ward.FunctionalCore]
                           public static class Ordered
                           {
                               public static int[] Numbers(ImmutableArray<int> values)
                               {
                                   var copy = values.ToArray();
                                   Array.Sort(copy);
                                   Array.Sort(copy, 0, copy.Length);
                                   copy.AsSpan().Sort();
                                   return copy;
                               }

                               public static List<string> Names(IEnumerable<string> names)
                               {
                                   var list = new List<string>(names);
                                   list.Sort();
                                   list.Sort(StringComparer.Ordinal);
                                   return list;
                               }

                               public static List<Shape> Shapes(IEnumerable<Shape> shapes, IComparer<Shape> order)
                               {
                                   var list = new List<Shape>(shapes);
                                   list.Sort(order);
                                   return list;
                               }

                               public static ImmutableArray<DayOfWeek> Days(ImmutableArray<DayOfWeek> days) => days.Sort();

                               public static ImmutableList<(int, string)> Pairs(ImmutableList<(int, string)> pairs) => pairs.Sort();

                               public static ImmutableArray<int?> Optional(ImmutableArray<int?> values) => values.Sort();

                               public static ImmutableArray<Square> Squares(ImmutableArray<Square> squares) => squares.Sort();

                               public static int Find(int[] sorted, int value) => Array.BinarySearch(sorted, value);

                               public static int FindName(List<string> sorted, string name) => sorted.BinarySearch(name);

                               public static int FindDay(ImmutableArray<DateTime> sorted, DateTime day) => sorted.BinarySearch(day);

                               public static string? First(IEnumerable<string> names) => names.Min();

                               public static string? Last(IEnumerable<string> names) => names.Max(StringComparer.Ordinal);

                               public static string? Shortest(IEnumerable<string> names) => names.MinBy(name => name.Length);

                               public static string? Longest(IEnumerable<string> names) => names.MaxBy(name => name.Length);

                               public static string? Initial(IEnumerable<string> names) => names.Min(name => name.Trim());

                               public static DateTime Earliest(DateTime[] days) => days.Length > 0 ? days.Min() : DateTime.UnixEpoch;

                               public static DayOfWeek Latest(DayOfWeek[] days) => days.Length > 0 ? days.Max() : DayOfWeek.Sunday;

                               public static T Smallest<T>(ImmutableArray<T> values) where T : IComparable<T> => values.Length > 0 ? values.Min()! : default!;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DefaultComparerOverTypesWithoutOrder_Reports()
    {
        // The default comparer throws for two values without IComparable, and Min and MinBy throw for an empty source
        // of a value type. An interface or object can hold values of unrelated types; a tuple compares its parts.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed class Shape;

                           // Only the generic interface: Tuple compares its parts through Comparer<object>, which needs IComparable.
                           public sealed class Rank : IComparable<Rank>
                           {
                               public int CompareTo(Rank? other) => 0;
                           }

                           [Ward.FunctionalCore]
                           public static class Unordered
                           {
                               public static Shape[] Shapes(ImmutableArray<Shape> shapes)
                               {
                                   var copy = shapes.ToArray();
                                   Array.{|WD8302:Sort|}(copy);
                                   return copy;
                               }

                               public static List<object> Items(IEnumerable<object> items)
                               {
                                   var list = new List<object>(items);
                                   list.{|WD8302:Sort|}();
                                   return list;
                               }

                               public static List<Shape> Maybe(IEnumerable<Shape> shapes, IComparer<Shape>? order)
                               {
                                   var list = new List<Shape>(shapes);
                                   list.{|WD8302:Sort|}(order);
                                   return list;
                               }

                               public static ImmutableArray<IComparable> Mixed(ImmutableArray<IComparable> values) => values.{|WD8302:Sort|}();

                               public static ImmutableArray<KeyValuePair<int, int>> Pairs(ImmutableArray<KeyValuePair<int, int>> pairs) => pairs.{|WD8302:Sort|}();

                               public static ImmutableArray<(int, Shape)> Tuples(ImmutableArray<(int, Shape)> pairs) => pairs.{|WD8302:Sort|}();

                               public static Shape? Smallest(IEnumerable<Shape> shapes) => shapes.{|WD8302:Min|}();

                               public static string? ByShape(IEnumerable<string> names, Func<string, Shape> shape) => names.{|WD8302:MinBy|}(shape);

                               public static DateTime Earliest(DateTime[] days) => days.{|WD8302:Min|}();

                               public static (int, int) Lowest(IEnumerable<(int, int)> pairs) => pairs.{|WD8302:MinBy|}(pair => pair.Item1);

                               public static T Smallest<T>(ImmutableArray<T> values) => values.{|WD8302:Min|}()!;

                               public static int Find(Shape[] sorted, Shape value) => Array.{|WD8302:BinarySearch|}(sorted, value);

                               public static ImmutableArray<Tuple<Rank>> Ranked(ImmutableArray<Tuple<Rank>> ranks) => ranks.{|WD8302:Sort|}();

                               public static ImmutableArray<Enum> Kinds(ImmutableArray<Enum> kinds) => kinds.{|WD8302:Sort|}();

                               public static ImmutableArray<Shape> Defaulted(ImmutableArray<Shape> shapes) => shapes.{|WD8302:Sort|}(Comparer<Shape>.Default);

                               public static T Lowest<T>(ImmutableArray<T> values) where T : IComparable => values.Length > 0 ? values.{|WD8302:Min|}()! : default!;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OrderingByKeysWithoutOrder_Reports()
    {
        // Order, OrderBy, ThenBy and their Descending forms sort with Comparer<T>.Default unless a comparer orders the
        // keys, and that comparer throws for two values without IComparable when the sequence is enumerated. Measured
        // 2026-12-04 with SDK 11.0.100 on linux-x64 and osx-arm64: over two plain objects each of the twelve overloads
        // threw InvalidOperationException from ToList; the call alone, which sorts nothing yet, did not throw.
        // An orderby clause of a query reports at its key, a method group at its name.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed class Shape;

                           [Ward.FunctionalCore]
                           public static class Unordered
                           {
                               public static ImmutableArray<Shape> Plain(IEnumerable<Shape> shapes) => [.. shapes.{|WD8302:Order|}()];

                               public static ImmutableArray<Shape> PlainDescending(IEnumerable<Shape> shapes) => [.. shapes.{|WD8302:OrderDescending|}()];

                               public static ImmutableArray<Shape> Defaulted(IEnumerable<Shape> shapes) => [.. shapes.{|WD8302:Order|}(Comparer<Shape>.Default)];

                               public static ImmutableArray<Shape> Maybe(IEnumerable<Shape> shapes, IComparer<Shape>? order)
                                   => [.. shapes.{|WD8302:OrderDescending|}(order)];

                               public static ImmutableArray<string> ByShape(IEnumerable<string> names, Func<string, Shape> shape)
                                   => [.. names.{|WD8302:OrderBy|}(shape)];

                               public static ImmutableArray<string> ByShapeDescending(IEnumerable<string> names, Func<string, Shape> shape)
                                   => [.. names.{|WD8302:OrderByDescending|}(shape)];

                               public static ImmutableArray<string> ByObject(IEnumerable<string> names, Func<string, object> key)
                                   => [.. names.{|WD8302:OrderBy|}(key, null)];

                               public static ImmutableArray<string> ByMaybe(IEnumerable<string> names, Func<string, Shape> shape, IComparer<Shape>? order)
                                   => [.. names.{|WD8302:OrderByDescending|}(shape, order)];

                               public static ImmutableArray<string> Then(IEnumerable<string> names, Func<string, Shape> shape)
                                   => [.. names.OrderBy(name => name.Length).{|WD8302:ThenBy|}(shape)];

                               public static ImmutableArray<string> ThenDescending(IEnumerable<string> names, Func<string, Shape> shape)
                                   => [.. names.OrderBy(name => name.Length).{|WD8302:ThenByDescending|}(shape)];

                               public static ImmutableArray<string> ThenDefaulted(IEnumerable<string> names, Func<string, Shape> shape)
                                   => [.. names.OrderBy(name => name.Length).{|WD8302:ThenBy|}(shape, Comparer<Shape>.Default)];

                               public static ImmutableArray<string> ThenInterface(IEnumerable<string> names, Func<string, IComparable> key)
                                   => [.. names.OrderBy(name => name.Length).{|WD8302:ThenByDescending|}(key, null)];

                               public static ImmutableArray<T> Any<T>(IEnumerable<T> values) => [.. values.{|WD8302:Order|}()];

                               public static ImmutableArray<(int, Shape)> Tuples(IEnumerable<(int, Shape)> pairs) => [.. pairs.{|WD8302:OrderDescending|}()];

                               public static ImmutableArray<Shape> Query(IEnumerable<Shape> shapes) => [.. from shape in shapes orderby {|WD8302:shape|} select shape];

                               public static ImmutableArray<string> QueryThen(IEnumerable<string> names, Func<string, Shape> shape)
                                   => [.. from name in names orderby name.Length, {|WD8302:shape(name)|} descending select name];

                               public static Func<IEnumerable<Shape>, IOrderedEnumerable<Shape>> Group() => Enumerable.{|WD8302:Order|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OrderingByComparableKeysOrWithAComparer_NoReport()
    {
        // comparable(TKey) holds for the key type, or comparer(comparer) for a comparer that is not null and not the
        // default one: the twelve ordering overloads of Enumerable then compare without failing.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed class Shape;

                           public sealed record Entry(string Name, int Rank, DateTime Day, DayOfWeek Weekday);

                           [Ward.FunctionalCore]
                           public static class Ordered
                           {
                               public static ImmutableArray<int> Numbers(IEnumerable<int> values) => [.. values.Order()];

                               public static ImmutableArray<DateTime> Days(IEnumerable<DateTime> days) => [.. days.OrderDescending()];

                               public static ImmutableArray<string> Names(IEnumerable<string> names) => [.. names.Order(StringComparer.Ordinal)];

                               public static ImmutableArray<Shape> Shapes(IEnumerable<Shape> shapes, IComparer<Shape> order) => [.. shapes.OrderDescending(order)];

                               public static ImmutableArray<Entry> ByRank(IEnumerable<Entry> entries) => [.. entries.OrderBy(entry => entry.Rank)];

                               public static ImmutableArray<Entry> ByDay(IEnumerable<Entry> entries) => [.. entries.OrderByDescending(entry => entry.Day)];

                               public static ImmutableArray<Entry> ByName(IEnumerable<Entry> entries)
                                   => [.. entries.OrderBy(entry => entry.Name, StringComparer.Ordinal)];

                               public static ImmutableArray<string> ByShape(IEnumerable<string> names, Func<string, Shape> shape, IComparer<Shape> order)
                                   => [.. names.OrderByDescending(shape, order)];

                               public static ImmutableArray<Entry> ByRankThenDay(IEnumerable<Entry> entries)
                                   => [.. entries.OrderBy(entry => entry.Rank).ThenBy(entry => entry.Day).ThenByDescending(entry => entry.Weekday)];

                               public static ImmutableArray<Entry> ByRankThenPair(IEnumerable<Entry> entries)
                                   => [.. entries.OrderBy(entry => entry.Rank).ThenByDescending(entry => (entry.Day, entry.Rank))];

                               public static ImmutableArray<Entry> ByRankThenName(IEnumerable<Entry> entries)
                                   => [.. entries.OrderBy(entry => entry.Rank).ThenBy(entry => entry.Name, StringComparer.Ordinal)];

                               public static ImmutableArray<string> ByLengthThenShape(IEnumerable<string> names, Func<string, Shape> shape, IComparer<Shape> order)
                                   => [.. names.OrderBy(name => name.Length).ThenByDescending(shape, order)];

                               public static ImmutableArray<T> Any<T>(IEnumerable<T> values) where T : IComparable<T> => [.. values.Order()];

                               public static ImmutableArray<int?> Optional(IEnumerable<int?> values) => [.. values.OrderDescending()];

                               public static ImmutableArray<Entry> Query(IEnumerable<Entry> entries)
                                   => [.. from entry in entries orderby entry.Rank, entry.Day descending select entry];

                               public static Func<IEnumerable<int>, IOrderedEnumerable<int>> Group() => Enumerable.Order;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SpanBinarySearchWithAComparerThatNeedsComparableValues_Reports()
    {
        // BinarySearch<T, TComparer> of a span calls the comparer it gets. Comparer<T>.Default throws for values
        // without IComparable. Measured 2026-12-04 with SDK 11.0.100 on osx-arm64: over three plain objects both the
        // Span and the ReadOnlySpan overload threw ArgumentException; with a comparer that orders them they gave 1.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;

                           public sealed class Shape;

                           [Ward.FunctionalCore]
                           public static class Unordered
                           {
                               public static int Find(Span<Shape> sorted, Shape value) => sorted.{|WD8302:BinarySearch|}(value, Comparer<Shape>.Default);

                               public static int FindReadOnly(ReadOnlySpan<Shape> sorted, Shape value) => sorted.{|WD8302:BinarySearch|}(value, Comparer<Shape>.Default);

                               public static int FindObject(ReadOnlySpan<object> sorted, object value) => sorted.{|WD8302:BinarySearch|}(value, Comparer<object>.Default);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SpanBinarySearchOverComparableValuesOrWithAComparer_NoReport()
    {
        // comparable(T) || comparer(comparer): the element type compares, or the comparer orders the values itself.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;

                           public sealed class Shape;

                           [Ward.FunctionalCore]
                           public static class Ordered
                           {
                               public static int Find(Span<int> sorted, int value) => sorted.BinarySearch(value, Comparer<int>.Default);

                               public static int FindReadOnly(ReadOnlySpan<DateTime> sorted, DateTime day) => sorted.BinarySearch(day, Comparer<DateTime>.Default);

                               public static int FindShape(Span<Shape> sorted, Shape value, IComparer<Shape> order) => sorted.BinarySearch(value, order);

                               public static int FindName(ReadOnlySpan<string> sorted, string name) => sorted.BinarySearch(name, StringComparer.Ordinal);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ToFourDigitYearOutsideTheCalendarsYears_Reports()
    {
        // ToFourDigitYear throws ArgumentOutOfRangeException for a year the calendar does not have. Measured 2026-12-04
        // with SDK 11.0.100 on linux-x64 and osx-arm64, every year from -3 to 13006: GregorianCalendar and
        // JulianCalendar accept 0..9999, KoreanCalendar 0..99 and 2334..12332, ThaiBuddhistCalendar 0..99 and
        // 544..10542. Year -1 is an ordinary int, so the rows are partial with these ranges as preconditions.
        return VerifyAsync("""
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Years
                           {
                               public static int Gregorian(GregorianCalendar calendar, int year) => calendar.{|WD8302:ToFourDigitYear|}(year);

                               public static int GregorianFromZero(GregorianCalendar calendar, int year) => year >= 0 ? calendar.{|WD8302:ToFourDigitYear|}(year) : 0;

                               public static int Julian(JulianCalendar calendar, int year) => calendar.{|WD8302:ToFourDigitYear|}(year);

                               public static int JulianBeyond(JulianCalendar calendar) => calendar.{|WD8302:ToFourDigitYear|}(10000);

                               public static int Korean(KoreanCalendar calendar, int year) => year >= 0 && year <= 12332 ? calendar.{|WD8302:ToFourDigitYear|}(year) : 0;

                               public static int KoreanGregorianYear(KoreanCalendar calendar) => calendar.{|WD8302:ToFourDigitYear|}(2000);

                               public static int Thai(ThaiBuddhistCalendar calendar, int year) => calendar.{|WD8302:ToFourDigitYear|}(year);

                               public static int ThaiBetween(ThaiBuddhistCalendar calendar) => calendar.{|WD8302:ToFourDigitYear|}(500);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ToFourDigitYearInsideTheCalendarsYears_NoReport()
    {
        // A constant year or a test that keeps the year inside the calendar's range meets the precondition.
        return VerifyAsync("""
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Years
                           {
                               public static int Gregorian(GregorianCalendar calendar, int year) => year >= 0 && year <= 9999 ? calendar.ToFourDigitYear(year) : 0;

                               public static int GregorianShort(GregorianCalendar calendar) => calendar.ToFourDigitYear(99);

                               public static int Julian(JulianCalendar calendar, int year) => year is >= 0 and <= 9999 ? calendar.ToFourDigitYear(year) : 0;

                               public static int Korean(KoreanCalendar calendar, int year) => year >= 2334 && year <= 12332 ? calendar.ToFourDigitYear(year) : 0;

                               public static int KoreanShort(KoreanCalendar calendar, int year) => year >= 0 && year <= 99 ? calendar.ToFourDigitYear(year) : 0;

                               public static int Thai(ThaiBuddhistCalendar calendar) => calendar.ToFourDigitYear(2543);

                               public static int ThaiLong(ThaiBuddhistCalendar calendar, int year) => year >= 544 && year <= 10542 ? calendar.ToFourDigitYear(year) : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_PinningAReadOnlyMemory_Reports()
    {
        // ReadOnlyMemory<T>.Pin throws ArgumentException for an element type that holds references, as Memory<T>.Pin
        // does. Measured 2026-12-04 with SDK 11.0.100 on linux-x64 and osx-arm64: new ReadOnlyMemory<string>(new
        // string[4]).Pin() threw, the same call over int[] pinned.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Pinned
                           {
                               public static int Length(ReadOnlyMemory<string> names)
                               {
                                   using var handle = names.{|WD8302:Pin|}();
                                   return names.Length;
                               }

                               public static int LengthOfAny<T>(ReadOnlyMemory<T> values)
                               {
                                   using var handle = values.{|WD8302:Pin|}();
                                   return values.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ReadingAReadOnlyMemoryThroughItsSpan_NoReport()
    {
        // The span of a ReadOnlyMemory<T> reads the same elements without pinning them.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Read
                           {
                               public static int Length(ReadOnlyMemory<string> names) => names.Span.Length;

                               public static bool Any(ReadOnlyMemory<string> names) => !names.IsEmpty;

                               public static string[] Copy(ReadOnlyMemory<string> names) => names.ToArray();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArgumentsInsideAMeasuredRange_NoReport()
    {
        // Rows that had no precondition, or one that left a failing argument out, state the measured range since
        // 2026-12-04 (SDK 11.0.100, linux-x64 and osx-arm64): the range of an index and a count, the defined values of
        // an options enum, the years of a calendar, the number styles of a hexadecimal float, the range of a checked
        // conversion and a divisor other than zero. A constant or a tested argument inside the range stays silent.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Globalization;
                           using System.Numerics;
                           using System.Text.Unicode;

                           [Ward.FunctionalCore]
                           public static class InRange
                           {
                               public static int Whole(int[] values, int value) => Array.IndexOf(values, value, 0, values.Length);

                               public static int Head(List<int> values, int value) => values.Count >= 2 ? values.IndexOf(value, 0, 2) : -1;

                               public static ImmutableArray<int> Pair(ImmutableArray<int> values) => values.Length >= 2 ? ImmutableArray.Create(values, 0, 2) : values;

                               public static char[] Prefix(string text) => text.Length >= 3 ? text.ToCharArray(0, 3) : [];

                               public static string Encoded(byte[] bytes) => Convert.ToBase64String(bytes, 0, bytes.Length);

                               public static int Scheme(string address) => address.IndexOf("://", 0, address.Length, StringComparison.Ordinal);

                               public static bool Starts(CompareInfo compare, string text, string prefix) => compare.IsPrefix(text, prefix, CompareOptions.IgnoreCase);

                               public static int Days(GregorianCalendar calendar, int year) => year >= 1 && year <= 9999 ? calendar.GetDaysInYear(year, 0) : 0;

                               public static bool Leap(ThaiBuddhistCalendar calendar) => calendar.IsLeapYear(2567, 0);

                               public static bool Half(string text) => System.Half.TryParse(text, NumberStyles.HexFloat, CultureInfo.InvariantCulture, out _);

                               public static bool Double(string text) => double.TryParse(text, NumberStyles.HexFloat, CultureInfo.InvariantCulture, out _);

                               public static short Narrow(int value) => value >= short.MinValue && value <= short.MaxValue ? short.CreateChecked(value) : (short)0;

                               public static int Whole(long value) => value > int.MinValue && value < int.MaxValue ? int.CreateChecked(value) : 0;

                               public static sbyte Signed(int value) => value > -129 && value < 128 ? sbyte.CreateChecked(value) : (sbyte)0;

                               public static ushort Unsigned(int value) => value >= 0 && value <= ushort.MaxValue ? ushort.CreateChecked(value) : (ushort)0;

                               public static uint Word(long value) => value > -1 && value < 4294967296 ? uint.CreateChecked(value) : 0;

                               public static sbyte Five() => sbyte.CreateChecked(5);

                               public static Vector<int> Halves(Vector<int> values) => Vector.Divide(values, 2);

                               public static Vector<int> Parts(Vector<int> values, int parts) => parts != 0 ? values / parts : values;

                               public static string Short(Version version) => version.ToString(2);

                               public static UnicodeRange Latin() => new UnicodeRange(0, 128);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_VectorHashAndTextOfAnUnsupportedElementType_Reports()
    {
        // Vector<decimal>.GetHashCode and ToString throw NotSupportedException (measured 2026-12-05 with SDK 11.0.100,
        // MemberTableRuntimeTests.VectorOfAnUnsupportedElementType_Measure); WD8102 excuses the hash inside an override,
        // so WD8302 reports them by vector(T) (finding v014-F6-vec-gethashcode). Vector<int> is supported and stays silent.
        return VerifyAsync("""
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public readonly struct Prices
                           {
                               private readonly Vector<decimal> _lanes;

                               public override int GetHashCode() => _lanes.{|WD8302:GetHashCode|}();

                               public override string ToString() => _lanes.{|WD8302:ToString|}();
                           }

                           [Ward.FunctionalCore]
                           public readonly struct Counts
                           {
                               private readonly Vector<int> _lanes;

                               public override int GetHashCode() => _lanes.GetHashCode();

                               public override string ToString() => _lanes.ToString();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_RowsTheJudgeReopened_Reports()
    {
        // judge-b.md, 2026-12-05 (MemberTableRuntimeTests.DoubleFromComplex_Measure): a Japanese year past 7981, a
        // Complex<float> or Complex<Half> into double, and a read-only span or memory over unchecked bounds.
        return VerifyAsync("""
                           using System;
                           using System.Globalization;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Reopened
                           {
                               public static int Year(JapaneseCalendar calendar, int year) => year >= 1 ? calendar.{|WD8302:ToFourDigitYear|}(year) : 0;

                               public static double Narrow(Complex<float> value) => double.{|WD8302:CreateChecked|}(value);

                               public static double Half(Complex<System.Half> value) => double.{|WD8302:CreateChecked|}(value);

                               public static int View(int[] values, int start) => new {|WD8302:ReadOnlySpan|}<int>(values, start, 1).Length;

                               public static int Memory(int[] values, int length) => new {|WD8302:ReadOnlyMemory|}<int>(values, 0, length).Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_RowsTheJudgeReopened_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Reopened
                           {
                               public static int Year(JapaneseCalendar calendar, int year) => year >= 1 && year <= 7981 ? calendar.ToFourDigitYear(year) : 0;

                               public static double Whole(int value) => double.CreateChecked(value);

                               public static double Wide(Complex<double> value) => double.CreateChecked(value);

                               public static double Plain(Complex value) => double.CreateChecked(value);

                               public static double Generic<T>(T value) where T : INumberBase<T> => double.CreateChecked(value);

                               public static int View(int[] values, int start) => start >= 0 && start < values.Length ? new ReadOnlySpan<int>(values, start, 1).Length : 0;

                               public static int Memory(int[] values) => new ReadOnlyMemory<int>(values, 0, values.Length).Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArgumentsOutsideAMeasuredRange_Reports()
    {
        // The same members with an argument that no constant and no test keeps inside the range. The calendar rows
        // reported no year before: GregorianCalendar.GetDaysInYear(0, 0) and ThaiBuddhistCalendar.IsLeapYear(500, 0)
        // throw ArgumentOutOfRangeException, since the calendars' years start at 1 and at 544.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Globalization;
                           using System.Numerics;
                           using System.Text.Unicode;

                           [Ward.FunctionalCore]
                           public static class OutOfRange
                           {
                               public static int From(int[] values, int value, int start, int count) => Array.{|WD8302:IndexOf|}(values, value, start, count);

                               public static int Head(List<int> values, int value) => values.{|WD8302:IndexOf|}(value, 0, 2);

                               public static ImmutableArray<int> Pair(ImmutableArray<int> values) => ImmutableArray.{|WD8302:Create|}(values, 0, 2);

                               public static char[] Prefix(string text) => text.{|WD8302:ToCharArray|}(0, 3);

                               public static string Encoded(byte[] bytes, int length) => Convert.{|WD8302:ToBase64String|}(bytes, 0, length);

                               public static int Scheme(string address, StringComparison comparison)
                                   => address.{|WD8302:IndexOf|}("://", 0, address.Length, comparison);

                               public static bool Starts(CompareInfo compare, string text, string prefix, CompareOptions options)
                                   => compare.{|WD8302:IsPrefix|}(text, prefix, options);

                               public static bool StartsSorted(CompareInfo compare, string text, string prefix)
                                   => compare.{|WD8302:IsPrefix|}(text, prefix, CompareOptions.StringSort);

                               public static int Days(GregorianCalendar calendar, int year) => calendar.{|WD8302:GetDaysInYear|}(year, 0);

                               public static bool Leap(ThaiBuddhistCalendar calendar) => calendar.{|WD8302:IsLeapYear|}(500, 0);

                               public static bool Half(string text) => System.Half.{|WD8302:TryParse|}(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);

                               public static short Narrow(int value) => short.{|WD8302:CreateChecked|}(value);

                               public static short Wide() => short.{|WD8302:CreateChecked|}(40000);

                               public static sbyte Signed(double value) => sbyte.{|WD8302:CreateChecked|}(value);

                               public static ushort Negative() => ushort.{|WD8302:CreateChecked|}(-1);

                               public static uint Word(long value) => value >= 0 && value <= 4294967296 ? uint.{|WD8302:CreateChecked|}(value) : 0;

                               public static Vector<int> Parts(Vector<int> values, int parts) => Vector.{|WD8302:Divide|}(values, parts);

                               public static Vector<int> PartsByOperator(Vector<int> values, int parts) => values {|WD8302:/|} parts;

                               public static string Long(Version version) => version.{|WD8302:ToString|}(3);

                               public static UnicodeRange Beyond() => new {|WD8302:UnicodeRange|}(65535, 2);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConstantFormatsTheTypeAccepts_NoReport()
    {
        // format(format): the constant format succeeds on a sample of the type with the invariant culture. composite:
        // string.Format succeeds on samples of the arguments; char, bool and text ignore an item's format, and a value of
        // another type formats without one. Exact parsing follows the format, and its styles are a valid combination.
        return VerifyAsync("""
                           using System;
                           using System.Globalization;
                           using System.Numerics;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Formats
                           {
                               public static string Padded(int value) => value.ToString("D4", CultureInfo.InvariantCulture);

                               public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);

                               public static string Hex(long value) => value.ToString("X8", CultureInfo.InvariantCulture);

                               public static string Big(BigInteger value) => value.ToString("N0", NumberFormatInfo.InvariantInfo);

                               public static string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                               public static string Stamp(DateTimeOffset at) => at.ToString("O", CultureInfo.InvariantCulture);

                               public static string Span(TimeSpan duration) => duration.ToString("c", CultureInfo.InvariantCulture);

                               public static string Id(Guid id) => id.ToString("N");

                               public static string Name(DayOfWeek day) => day.ToString("G");

                               public static string Line(decimal amount) => string.Format(CultureInfo.InvariantCulture, "{0:N2}", amount);

                               public static string Pair(int count, string name) => string.Format(CultureInfo.InvariantCulture, "{0} of {1}", count, name);

                               public static string Ignored(int a, char b, bool c) => string.Format(CultureInfo.InvariantCulture, "{0,-3:X}|{1:Q}|{2}", a, b, c);

                               public static string Braced(object item) => string.Format(CultureInfo.InvariantCulture, "{{{0}}}", item);

                               public static string Four(int a, int b) => string.Format(CultureInfo.InvariantCulture, "{0}{1}{2}{3}", new object[] { a, b, a, b });

                               public static string Built(int count) => new StringBuilder().AppendFormat(CultureInfo.InvariantCulture, "{0,5}", count).ToString();

                               public static DateTime? Parsed(string text)
                                   => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTime? Either(string text)
                                   => DateTime.TryParseExact(text, new[] { "yyyy-MM-dd", "yyyyMMdd" }, CultureInfo.InvariantCulture,
                                       DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day) ? day : null;

                               public static DateTime? FromSpan(ReadOnlySpan<char> text)
                                   => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTimeOffset? Offset(string text)
                                   => DateTimeOffset.TryParseExact(text, "yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_FormatsOutsideTheFact_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Formats
                           {
                               public static string Letter(int value) => value.{|WD8302:ToString|}("Q", CultureInfo.InvariantCulture);

                               public static string Wide(int value) => value.{|WD8302:ToString|}("D1000", CultureInfo.InvariantCulture);

                               public static string Given(int value, string format) => value.{|WD8302:ToString|}(format, CultureInfo.InvariantCulture);

                               public static string Calendar(DateTime day, CultureInfo culture) => day.{|WD8302:ToString|}("yyyy-MM-dd", culture);

                               public static string NumberInfo(DateTimeOffset at) => at.{|WD8302:ToString|}("O", NumberFormatInfo.InvariantInfo);

                               public static string NumberInfoItem(DateTime day) => string.{|WD8302:Format|}(NumberFormatInfo.InvariantInfo, "{0}", day);

                               public static string Quote(DateTime day) => day.{|WD8302:ToString|}("yyyy'", CultureInfo.InvariantCulture);

                               public static string Id(Guid id) => id.{|WD8302:ToString|}("Z");

                               public static string Name(DayOfWeek day) => day.{|WD8302:ToString|}("N");

                               public static string Missing(int value) => string.{|WD8302:Format|}(CultureInfo.InvariantCulture, "{0} {1}", value);

                               public static string BadItem(int value) => string.{|WD8302:Format|}(CultureInfo.InvariantCulture, "{0:Q}", value);

                               public static string Unknown(object item) => string.{|WD8302:Format|}(CultureInfo.InvariantCulture, "{0:N2}", item);

                               public static string Dated(DateTime day, CultureInfo culture) => string.{|WD8302:Format|}(culture, "{0}", day);

                               public static string Aligned(int value) => string.{|WD8302:Format|}(CultureInfo.InvariantCulture, "{0,10000}", value);

                               public static string Passed(object[] items) => string.{|WD8302:Format|}(CultureInfo.InvariantCulture, "{0}", items);

                               public static DateTime? ParsedLetter(string text)
                                   => DateTime.{|WD8302:TryParseExact|}(text, "Q", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTime? OneBad(string text)
                                   => DateTime.{|WD8302:TryParseExact|}(text, new[] { "yyyy", "Q" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTimeOffset? NoDefault(string text)
                                   => DateTimeOffset.{|WD8302:TryParseExact|}(text, "yyyy", CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out var at) ? at : null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConstantArgumentsThatSucceed_NoReport()
    {
        // Shared/ConstantMembers.cs runs these members at analysis time; a use that succeeds is a constant.
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Constants
                           {
                               private const string Origin = "https://example.com";

                               public static DateTime NewYear() => new DateTime(2026, 1, 1);

                               public static DateTime Noon() => new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

                               public static DateTime Leap() => new(2024, 2, 29);

                               public static DateTimeOffset Epoch() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

                               public static Uri Home() => new Uri("https://example.com/docs?page=1");

                               public static Uri Named() => new Uri(Origin);

                               public static Uri Mail() => new Uri("mailto:team@example.com");

                               public static Uri Relative() => new Uri("docs/index.html", UriKind.Relative);

                               public static Guid Known() => Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

                               public static Guid KnownText() => new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

                               public static Guid Compact() => Guid.ParseExact("3f2504e04f8911d39a0c0305e82c3301", "N");

                               public static Version Minimum() => Version.Parse("1.2.3");

                               public static Version MinimumText() => new Version("1.2.3.4");

                               public static int Answer() => int.Parse("42", CultureInfo.InvariantCulture);

                               public static decimal Tenth() => decimal.Parse("0.1", CultureInfo.InvariantCulture);

                               public static double Half() => double.Parse("0.5", NumberStyles.Float, CultureInfo.InvariantCulture);

                               public static TimeSpan Timeout() => TimeSpan.Parse("00:00:30", CultureInfo.InvariantCulture);

                               public static TimeSpan Window() => TimeSpan.ParseExact("01:30", @"hh\:mm", CultureInfo.InvariantCulture);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ConstantArgumentsThatFailOrDepend_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Constants
                           {
                               public static DateTime Missing() => new {|WD8302:DateTime|}(2026, 2, 30);

                               public static DateTime Given(int year) => new {|WD8302:DateTime|}(year, 1, 1);

                               public static DateTimeOffset Odd() => new {|WD8302:DateTimeOffset|}(2026, 1, 1, 0, 0, 0, TimeSpan.FromMinutes(1.5));

                               public static Uri Text() => new {|WD8302:Uri|}("not a uri");

                               public static Uri Path() => new {|WD8302:Uri|}("/etc/hosts");

                               public static Uri File() => new {|WD8302:Uri|}("file:///etc/hosts");

                               public static Uri Custom() => new {|WD8302:Uri|}("myapp://open");

                               public static Uri International() => new {|WD8302:Uri|}("https://bücher.example");

                               public static Guid Broken() => Guid.{|WD8302:Parse|}("not a guid");

                               public static Version Negative() => Version.{|WD8302:Parse|}("1.-2");

                               public static int Culture(CultureInfo culture) => int.{|WD8302:Parse|}("42", culture);

                               public static int Overflow() => int.{|WD8302:Parse|}("99999999999", CultureInfo.InvariantCulture);

                               public static int Current() => int.{|WD8302:Parse|}("42");

                               public static decimal DateInfo() => decimal.{|WD8302:Parse|}("0.1", DateTimeFormatInfo.InvariantInfo);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DistinctConstantKeys_NoReport()
    {
        // distinct(key): each Add of an initializer or of a chain from an empty dictionary adds a constant key that no
        // earlier Add added. distinct(source, …): the pairs of an array, collection expression or initializer have
        // pairwise distinct constant keys. An index initializer overwrites, so a repeated key there fails nothing.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Frozen;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public enum Color { Red, Green }

                           [Ward.FunctionalCore]
                           public static class Keys
                           {
                               private const string Blue = "blue";

                               public static Dictionary<string, int> Added() => new Dictionary<string, int> { { "a", 1 }, { "b", 2 }, { Blue, 3 } };

                               public static Dictionary<string, int> Indexed() => new Dictionary<string, int> { ["a"] = 1, ["a"] = 2 };

                               public static Dictionary<string, int> IgnoringCase() => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { "a", 1 }, { "b", 2 } };

                               public static Dictionary<Color, string> ByColor() => new() { { Color.Red, "r" }, { Color.Green, "g" } };

                               public static Dictionary<int, string> Sized() => new Dictionary<int, string>(4) { { 1, "one" }, { 2, "two" } };

                               public static SortedDictionary<int, string> Sorted() => new SortedDictionary<int, string> { { 2, "two" }, { 1, "one" } };

                               public static ImmutableDictionary<string, int> Chain() => ImmutableDictionary<string, int>.Empty.Add("a", 1).Add("b", 2);

                               public static ImmutableDictionary<string, int> Created()
                                   => ImmutableDictionary.Create<string, int>(StringComparer.Ordinal).Add("a", 1).Add("b", 2);

                               public static ImmutableDictionary<string, int> FromPairs()
                                   => new[] { KeyValuePair.Create("a", 1), new KeyValuePair<string, int>("b", 2) }.ToImmutableDictionary();

                               public static ImmutableDictionary<string, int> Range() => ImmutableDictionary.CreateRange([KeyValuePair.Create("a", 1), KeyValuePair.Create("b", 2)]);

                               public static ImmutableDictionary<string, int> FromTuples() => new[] { ("a", 1), ("b", 2) }.ToImmutableDictionary(pair => pair.Item1, pair => pair.Item2);

                               public static Dictionary<string, int> Named()
                                   => new[] { (Name: "a", Value: 1), (Name: "b", Value: 2) }.ToDictionary(pair => pair.Name, pair => pair.Value);

                               public static Dictionary<string, int> Tuples() => new[] { ("a", 1), ("b", 2) }.ToDictionary();

                               public static Dictionary<string, int> Anonymous()
                                   => new[] { new { Name = "a", Size = 1 }, new { Name = "b", Size = 2 } }.ToDictionary(item => item.Name, item => item.Size);

                               public static Dictionary<string, string> Identity() => new[] { "a", "b" }.ToDictionary(name => name, name => name + name);

                               public static FrozenDictionary<string, int> Frozen()
                                   => new List<(string, int)> { ("a", 1), ("b", 2) }.ToFrozenDictionary(pair => pair.Item1, pair => pair.Item2);

                               public static ImmutableSortedDictionary<int, string> SortedRange()
                                   => new[] { KeyValuePair.Create(2, "two"), KeyValuePair.Create(1, "one") }.ToImmutableSortedDictionary();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_RepeatedOrUnknownKeys_Reports()
    {
        // The Add that repeats a key throws; so does a range with a repeated key. A key, comparer or entry the analyzer
        // cannot read leaves the fact unknown, and a sorted dictionary orders text by the current culture by default.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed class Seeded : Dictionary<string, int>
                           {
                               public Seeded() => Add("a", 0);
                           }

                           [Ward.FunctionalCore]
                           public static class Keys
                           {
                               public static Seeded Derived() => new Seeded { {|WD8302:{ "a", 1 }|} };

                               public static Dictionary<string, int> FromDerived() => new DerivedList { new("a", 1) }.{|WD8302:ToDictionary|}();

                               public static Dictionary<string, int> Twice() => new Dictionary<string, int> { { "a", 1 }, {|WD8302:{ "a", 2 }|} };

                               public static Dictionary<string, int> IgnoringCase()
                                   => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { "a", 1 }, {|WD8302:{ "A", 2 }|} };

                               public static Dictionary<string, int> Given(string key) => new Dictionary<string, int> { {|WD8302:{ key, 1 }|} };

                               public static Dictionary<string, int> Copied(Dictionary<string, int> other) => new {|WD8302:Dictionary|}<string, int>(other) { {|WD8302:{ "a", 1 }|} };

                               public static Dictionary<string, int> Compared(StringComparer comparer) => new Dictionary<string, int>(comparer) { {|WD8302:{ "a", 1 }|} };

                               public static SortedDictionary<string, int> Sorted() => new SortedDictionary<string, int> { {|WD8302:{ "a", 1 }|} };

                               public static ImmutableDictionary<string, int> Chain() => ImmutableDictionary<string, int>.Empty.Add("a", 1).{|WD8302:Add|}("a", 2);

                               public static ImmutableDictionary<string, int> Onto(ImmutableDictionary<string, int> prices) => prices.{|WD8302:Add|}("a", 1);

                               public static ImmutableDictionary<string, int> Pairs()
                                   => new[] { KeyValuePair.Create("a", 1), KeyValuePair.Create("a", 2) }.{|WD8302:ToImmutableDictionary|}();

                               public static Dictionary<string, int> Spread((string, int)[] more) => ((ImmutableArray<(string, int)>)[("a", 1), .. more]).{|WD8302:ToDictionary|}();

                               public static Dictionary<string, int> Selected(string[] names) => names.{|WD8302:ToDictionary|}(name => name, name => name.Length);

                               public static Dictionary<string, int> Computed() => new[] { ("a", 1), ("b", 2) }.{|WD8302:ToDictionary|}(pair => pair.Item1 + "x", pair => pair.Item2);
                           }

                           public sealed class DerivedList : List<KeyValuePair<string, int>>;
                           """);
    }

    [TestMethod]
    public Task WD8302_SameValueImmutableDictionary_NoReport()
    {
        // samevalue(...): ImmutableDictionary and ImmutableSortedDictionary throw on a repeated key only when the value
        // comparer rejects the new value (measured 2026-12-04 with SDK 11.0.100).
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           public sealed record User(int Id, string Name);

                           [Ward.FunctionalCore]
                           public static class SameValues
                           {
                               public static ImmutableDictionary<string, int> Lengths(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(static name => name, static name => name.Length);

                               public static ImmutableDictionary<string, string> Identity(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(static name => name);

                               public static ImmutableDictionary<string, string> Upper(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(static name => name, static name => name.ToUpperInvariant());

                               public static ImmutableDictionary<string, int> ConstantInt(ImmutableArray<string> names, IEqualityComparer<string> comparer)
                                   => names.ToImmutableDictionary(static name => name, static _ => 1, comparer);

                               public static ImmutableDictionary<decimal, double> ConstantNaN(ImmutableArray<decimal> values)
                                   => values.ToImmutableDictionary(static value => value, static _ => double.NaN);

                               public static ImmutableDictionary<string, object?> ConstantNull(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(static name => name, static _ => (object?)null);

                               public static ImmutableDictionary<string, string> MatchingIgnoreCase(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(
                                       static name => name,
                                       static name => name,
                                       StringComparer.OrdinalIgnoreCase,
                                       StringComparer.OrdinalIgnoreCase);

                               public static ImmutableSortedDictionary<string, int> SortedOrdinal(ImmutableArray<string> names)
                                   => names.ToImmutableSortedDictionary(static name => name, static name => name.Length, StringComparer.Ordinal);

                               public static ImmutableSortedDictionary<int, int> SortedInts(ImmutableArray<int> ids)
                                   => ids.ToImmutableSortedDictionary(static id => id, static id => id * 2);

                               public static ImmutableDictionary<string, int> FromTupleKey(ImmutableArray<(string Name, int Extra)> pairs)
                                   => pairs.ToImmutableDictionary(static pair => pair.Name, static pair => pair.Item1.Length);

                               public static ImmutableDictionary<int, (int, int)> FromRecordKey(ImmutableArray<User> users)
                                   => users.ToImmutableDictionary(static user => user.Id, static user => (user.Id, user.Id + 1));

                               public static ImmutableDictionary<int, int> FromLengthKey(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(static name => name.Length, static name => name.Length * 2);

                               public static ImmutableDictionary<string, bool> OrdinalStartsWith(ImmutableArray<string> names)
                                   => names.ToImmutableDictionary(static name => name, static name => name.StartsWith("a", StringComparison.Ordinal));
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SameValueImmutableDictionary_Reports()
    {
        // Refutation cases: distinct values per equal key, non-canonical key types (decimal 1.0m vs 1.00m, double
        // -0.0 vs 0.0, DateTime.Kind, DateTimeOffset.Offset), narrowing key conversion, reference identity, custom
        // value types or comparers, culture-based sorted text, mutable/computed key properties, and dictionary
        // builders that throw on every repeated key (ToDictionary, ToFrozenDictionary).
        return VerifyAsync("""
                           using System;
                           using System.Collections.Frozen;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Globalization;
                           using System.Linq;

                           public readonly struct BadValue : IEquatable<BadValue>
                           {
                               public bool Equals(BadValue other) => false;
                               public override bool Equals(object? obj) => false;
                               public override int GetHashCode() => 0;
                           }

                           public sealed class MutableItem
                           {
                               public string Name { get; set; } = "";
                               public string Computed => Name;
                           }

                           [Ward.FunctionalCore]
                           public static class DifferentValues
                           {
                               public static ImmutableDictionary<string, int> DifferentMember(ImmutableArray<(string Name, int Price)> items)
                                   => items.{|WD8302:ToImmutableDictionary|}(static item => item.Name, static item => item.Price);

                               public static ImmutableDictionary<string, string> IgnoreCaseIdentity(ImmutableArray<string> names)
                                   => names.{|WD8302:ToImmutableDictionary|}(static name => name, StringComparer.OrdinalIgnoreCase);

                               public static ImmutableDictionary<string, string> IgnoreCaseDefaultValueComparer(ImmutableArray<string> names)
                                   => names.{|WD8302:ToImmutableDictionary|}(static name => name, static name => name, StringComparer.OrdinalIgnoreCase);

                               public static ImmutableSortedDictionary<string, int> SortedDefaultText(ImmutableArray<string> names)
                                   => names.{|WD8302:ToImmutableSortedDictionary|}(static name => name, static name => name.Length);

                               public static ImmutableSortedDictionary<(string, int), int> SortedTupleWithText(ImmutableArray<(string, int)> pairs)
                                   => pairs.{|WD8302:ToImmutableSortedDictionary|}(static pair => pair, static pair => pair.Item1.Length);

                               public static ImmutableDictionary<decimal, string> DecimalScale(ImmutableArray<decimal> values)
                                   => values.{|WD8302:ToImmutableDictionary|}(static d => d, static d => d.ToString(CultureInfo.InvariantCulture));

                               public static ImmutableDictionary<double, double> NegativeZero(ImmutableArray<double> values)
                                   => values.{|WD8302:ToImmutableDictionary|}(static d => d, static d => 1.0 / d);

                               public static ImmutableDictionary<DateTime, DateTimeKind> DateKind(ImmutableArray<DateTime> values)
                                   => values.{|WD8302:ToImmutableDictionary|}(static d => d, static d => d.Kind);

                               public static ImmutableDictionary<DateTimeOffset, TimeSpan> DateOffset(ImmutableArray<DateTimeOffset> values)
                                   => values.{|WD8302:ToImmutableDictionary|}(static d => d, static d => d.Offset);

                               public static ImmutableDictionary<byte, int> NarrowingKey(ImmutableArray<int> values)
                                   => values.{|WD8302:ToImmutableDictionary|}(static x => (byte)x, static x => x);

                               public static ImmutableDictionary<string, bool> ReferenceIdentityCall(ImmutableArray<string> names)
                                   => names.{|WD8302:ToImmutableDictionary|}(static name => name, static name => object.ReferenceEquals(name, "a"));

                               public static ImmutableDictionary<string, bool> ReferenceIdentityOp(ImmutableArray<string> names)
                                   => names.{|WD8302:ToImmutableDictionary|}(static name => name, static name => (object)name == (object)"a");

                               public static ImmutableDictionary<string, BadValue> NonReflexiveConstant(ImmutableArray<string> names)
                                   => names.{|WD8302:ToImmutableDictionary|}(static name => name, static _ => default(BadValue));

                               public static ImmutableDictionary<string, int> CustomValueComparer(ImmutableArray<string> names, IEqualityComparer<int> valueComparer)
                                   => names.{|WD8302:ToImmutableDictionary|}(static name => name, static name => name.Length, null, valueComparer);

                               public static ImmutableDictionary<string, int> TwoArgConstantKey(ImmutableArray<int> values)
                                   => values.{|WD8302:ToImmutableDictionary|}(static _ => "k");

                               public static ImmutableDictionary<string, int> MutableKeyProperty(ImmutableArray<MutableItem> items)
                                   => items.{|WD8302:ToImmutableDictionary|}(static item => item.Name, static item => item.Name.Length);

                               public static ImmutableDictionary<string, int> ComputedKeyProperty(ImmutableArray<MutableItem> items)
                                   => items.{|WD8302:ToImmutableDictionary|}(static item => item.Computed, static item => item.Computed.Length);

                               public static ImmutableDictionary<string, string> DelegateVariable(ImmutableArray<string> names, Func<string, string> selector)
                                   => names.{|WD8302:ToImmutableDictionary|}(selector, selector);

                               public static Dictionary<string, int> PlainDictionaryStillReports(string[] names)
                                   => names.{|WD8302:ToDictionary|}(static name => name, static name => name.Length);

                               public static FrozenDictionary<string, int> FrozenDictionaryStillReports(ImmutableArray<string> names)
                                   => names.{|WD8302:ToFrozenDictionary|}(static name => name, static name => name.Length);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WithComparersOnTheEmptyInstance_NoReport()
    {
        // empty(this): WithComparers fails for keys that collide under the new comparer, and the static Empty holds none.
        // Measured 2026-12-01: on Empty, with one or two comparers, ordinal or throwing on every call, it called no comparer.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Lookups
                           {
                               public static ImmutableSortedDictionary<string, int> Sorted() => ImmutableSortedDictionary<string, int>.Empty.WithComparers(StringComparer.Ordinal);

                               public static ImmutableSortedDictionary<string, int> SortedWithValues()
                                   => ImmutableSortedDictionary<string, int>.Empty.WithComparers(StringComparer.Ordinal, EqualityComparer<int>.Default);

                               public static ImmutableDictionary<string, int> Hashed() => ImmutableDictionary<string, int>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

                               public static ImmutableDictionary<string, int> HashedWithValues()
                                   => ImmutableDictionary<string, int>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase, EqualityComparer<int>.Default);

                               public static ImmutableSortedDictionary<string, int> Filled(IEnumerable<KeyValuePair<string, int>> pairs)
                                   => ImmutableSortedDictionary<string, int>.Empty.WithComparers(StringComparer.Ordinal).SetItems(pairs);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_WithComparersOnADictionaryThatCanHoldKeys_Reports()
    {
        // Measured 2026-12-01: { "a": 1, "A": 2 }.WithComparers(StringComparer.OrdinalIgnoreCase) throws ArgumentException
        // on both dictionaries. A dictionary from a parameter, a field, a local or an Add can hold keys.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Lookups
                           {
                               private static readonly ImmutableDictionary<string, int> Shared = ImmutableDictionary<string, int>.Empty;

                               public static ImmutableSortedDictionary<string, int> Given(ImmutableSortedDictionary<string, int> prices)
                                   => prices.{|WD8302:WithComparers|}(StringComparer.OrdinalIgnoreCase);

                               public static ImmutableDictionary<string, int> Added()
                                   => ImmutableDictionary<string, int>.Empty.Add("a", 1).Add("A", 2).{|WD8302:WithComparers|}(StringComparer.OrdinalIgnoreCase);

                               public static ImmutableDictionary<string, int> Field() => Shared.{|WD8302:WithComparers|}(StringComparer.Ordinal, EqualityComparer<int>.Default);

                               public static ImmutableSortedDictionary<string, int> Local()
                               {
                                   var empty = ImmutableSortedDictionary<string, int>.Empty;
                                   return empty.{|WD8302:WithComparers|}(StringComparer.Ordinal, EqualityComparer<int>.Default);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NonEmptyConstantSearchText_NoReport()
    {
        // nonempty(oldValue): Replace throws for an empty search text; a constant that is not empty finds none.
        return VerifyAsync("""
                           using System;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static string Lines(string text) => text.Replace("\r\n", "\n");

                               public static string Ordinal(string text) => text.Replace("a", "b", StringComparison.OrdinalIgnoreCase);

                               public static string Built(string text) => new StringBuilder(text).Replace("a", "b").ToString();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EmptyOrUnknownSearchText_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static string Given(string text, string oldValue) => text.{|WD8302:Replace|}(oldValue, "x");

                               public static string Empty(string text) => text.{|WD8302:Replace|}("", "x");

                               public static string Undefined(string text) => text.{|WD8302:Replace|}("a", "b", (StringComparison)9);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_StaticEncodingsThatReplaceInvalidInput_NoReport()
    {
        // replacing(this): the six static encodings are read-only and replace invalid bytes, unpaired surrogates and
        // unmappable characters (measured 2026-12-01: no exception in 1,028,202 calls each).
        return VerifyAsync("""
                           using System.Buffers;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes);

                               public static byte[] Encode(string text) => Encoding.UTF8.GetBytes(text);

                               public static byte[] Wide(string text) => Encoding.Unicode.GetBytes(text);

                               public static string Big(byte[] bytes) => Encoding.BigEndianUnicode.GetString(bytes);

                               public static char[] Chars(byte[] bytes) => Encoding.UTF32.GetChars(bytes);

                               public static int Count(char[] chars) => Encoding.ASCII.GetByteCount(chars);

                               public static byte[] Letters(char[] chars) => Encoding.ASCII.GetBytes(chars);

                               public static int Characters(byte[] bytes) => Encoding.Latin1.GetCharCount(bytes);

                               public static int Size(string text) => (Encoding.Latin1).GetByteCount(text);

                               public static byte[] Converted(byte[] bytes) => Encoding.Convert(Encoding.UTF8, Encoding.Unicode, bytes);

                               public static string Sequence(ReadOnlySequence<byte> bytes) => Encoding.UTF8.GetString(bytes);

                               public static byte[] SequenceBytes(ReadOnlySequence<char> chars) => EncodingExtensions.GetBytes(Encoding.UTF32, chars);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EncodingThatCanThrow_Reports()
    {
        // An encoding created with an exception fallback, held in a variable, or of a type the use does not show throws
        // for invalid input; replacing(this) reads the receiver at the call.
        return VerifyAsync("""
                           using System.Buffers;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               private static readonly Encoding Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);

                               public static string Created(byte[] bytes) => new UTF8Encoding(false, throwOnInvalidBytes: true).{|WD8302:GetString|}(bytes);

                               public static string Field(byte[] bytes) => Strict.{|WD8302:GetString|}(bytes);

                               public static byte[] Given(Encoding encoding, string text) => encoding.{|WD8302:GetBytes|}(text);

                               public static string Local(byte[] bytes)
                               {
                                   var utf8 = Encoding.UTF8;
                                   return utf8.{|WD8302:GetString|}(bytes);
                               }

                               public static byte[] Half(Encoding target, byte[] bytes) => Encoding.{|WD8302:Convert|}(Encoding.UTF8, target, bytes);

                               public static string Sequence(Encoding encoding, ReadOnlySequence<byte> bytes) => encoding.{|WD8302:GetString|}(bytes);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EncodingSpanOverloadsOnStaticEncodings_NoReport()
    {
        // replacing(this) on the span overloads: measured 2026-12-01, no exception in 85,793 byte spans and 85,537 char
        // spans through Encoding.UTF8, Unicode, BigEndianUnicode, UTF32, ASCII and Latin1, and none in 256,608
        // TryGetBytes and 257,376 TryGetChars calls on each of them; a short destination gives false.
        return VerifyAsync("""
                           using System;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static string Decode(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes);

                               public static int Characters(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetCharCount(bytes);

                               public static int Size(ReadOnlySpan<char> chars) => Encoding.UTF8.GetByteCount(chars);

                               public static string Letters(byte[] bytes) => Encoding.ASCII.GetString(bytes.AsSpan());

                               public static int Wide(string text) => Encoding.Unicode.GetByteCount(text.AsSpan());

                               public static bool Encode(ReadOnlySpan<char> chars, Span<byte> bytes) => Encoding.UTF8.TryGetBytes(chars, bytes, out _);

                               public static bool Decode(ReadOnlySpan<byte> bytes, Span<char> chars) => Encoding.Latin1.TryGetChars(bytes, chars, out _);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EncodingSpanOverloadsWithThrowingEncoding_Reports()
    {
        // With an exception fallback the span overloads throw as their array siblings do: measured 2026-12-01,
        // new UTF8Encoding(false, true) threw DecoderFallbackException in GetString and GetCharCount for 65,898 of 85,793
        // byte spans and EncoderFallbackException in GetByteCount for 19,069 of 85,537 char spans, and in TryGetBytes
        // for 35,446 of 256,608 calls and TryGetChars for 166,221 of 257,376. A receiver typed as UTF8Encoding or
        // ASCIIEncoding binds their overrides.
        return VerifyAsync("""
                           using System;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               private static readonly Encoding Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);

                               public static string Created(ReadOnlySpan<byte> bytes) => new UTF8Encoding(false, throwOnInvalidBytes: true).{|WD8302:GetString|}(bytes);

                               public static string Decode(ReadOnlySpan<byte> bytes) => Strict.{|WD8302:GetString|}(bytes);

                               public static int Characters(ReadOnlySpan<byte> bytes) => Strict.{|WD8302:GetCharCount|}(bytes);

                               public static int Size(ReadOnlySpan<char> chars) => Strict.{|WD8302:GetByteCount|}(chars);

                               public static int Utf8Characters(UTF8Encoding encoding, ReadOnlySpan<byte> bytes) => encoding.{|WD8302:GetCharCount|}(bytes);

                               public static int AsciiSize(ASCIIEncoding encoding, ReadOnlySpan<char> chars) => encoding.{|WD8302:GetByteCount|}(chars);

                               public static int AsciiCharacters(ASCIIEncoding encoding, ReadOnlySpan<byte> bytes) => encoding.{|WD8302:GetCharCount|}(bytes);

                               public static int Utf8Size(UTF8Encoding encoding, ReadOnlySpan<char> chars) => encoding.{|WD8302:GetByteCount|}(chars);

                               public static bool Encode(ReadOnlySpan<char> chars, Span<byte> bytes) => Strict.{|WD8302:TryGetBytes|}(chars, bytes, out _);

                               public static bool Decode(ReadOnlySpan<byte> bytes, Span<char> chars) => Strict.{|WD8302:TryGetChars|}(bytes, chars, out _);

                               public static bool Utf8Encode(UTF8Encoding encoding, ReadOnlySpan<char> chars, Span<byte> bytes) => encoding.{|WD8302:TryGetBytes|}(chars, bytes, out _);

                               public static bool AsciiDecode(ASCIIEncoding encoding, ReadOnlySpan<byte> bytes, Span<char> chars) => encoding.{|WD8302:TryGetChars|}(bytes, chars, out _);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EncodingBufferWriterFormsOnStaticEncodings_NoReport()
    {
        // replacing(encoding) on the IBufferWriter forms of EncodingExtensions: measured 2026-12-04 with SDK 11.0.100 on
        // linux-x64 and osx-arm64, no exception in 342,656 calls on each of the six static encodings, over spans and
        // sequences of 85,536 char arrays and 85,792 byte arrays. A writer grows, so no destination size can fail.
        return VerifyAsync("""
                           using System;
                           using System.Buffers;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static long Encode(ReadOnlySpan<char> chars, IBufferWriter<byte> writer) => Encoding.UTF8.GetBytes(chars, writer);

                               public static long EncodeSequence(ReadOnlySequence<char> chars, IBufferWriter<byte> writer) => Encoding.Unicode.GetBytes(chars, writer);

                               public static long Decode(ReadOnlySpan<byte> bytes, IBufferWriter<char> writer) => Encoding.UTF8.GetChars(bytes, writer);

                               public static long DecodeSequence(ReadOnlySequence<byte> bytes, IBufferWriter<char> writer) => Encoding.Latin1.GetChars(bytes, writer);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_EncodingBufferWriterFormsWithThrowingEncoding_Reports()
    {
        // With an exception fallback the same four forms throw: measured 2026-12-04, new UTF8Encoding(false, true) threw
        // in 164,754 of the 342,656 calls (33,960 EncoderFallbackException, 130,794 DecoderFallbackException). The
        // message leads with validating the input, as on every row with a replacing precondition.
        return VerifyAsync("""
                           using System;
                           using System.Buffers;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               private static readonly Encoding Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);

                               public static long Encode(Encoding encoding, ReadOnlySpan<char> chars, IBufferWriter<byte> writer)
                                   => encoding.{|#0:GetBytes|}(chars, writer);

                               public static long EncodeSequence(ReadOnlySequence<char> chars, IBufferWriter<byte> writer) => Strict.{|WD8302:GetBytes|}(chars, writer);

                               public static long Decode(ReadOnlySpan<byte> bytes, IBufferWriter<char> writer) => Strict.{|WD8302:GetChars|}(bytes, writer);

                               public static long DecodeSequence(Encoding encoding, ReadOnlySequence<byte> bytes, IBufferWriter<char> writer)
                                   => encoding.{|WD8302:GetChars|}(bytes, writer);
                           }
                           """,
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(0)
                .WithMessage(
                    "'GetBytes' fails for some inputs; instead of 'GetBytes': validate the input first, as Utf8.IsValid does for bytes, Utf16.IsValid for text and Ascii.IsValid for ASCII, return the failure for invalid input and convert valid input with a static encoding such as Encoding.UTF8; where a replacement character is the result you want, call the static encoding without the check, since it replaces invalid input; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"));
    }

    [TestMethod]
    public Task WD8302_StrictEncodingMessage_Reports()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static string Decode(byte[] bytes)
                               {
                                   var strict = new UTF8Encoding(false, true);
                                   return strict.{|#0:GetString|}(bytes);
                               }

                               public static byte[] Encode(Encoding encoding, string text) => encoding.{|#1:GetBytes|}(text);
                           }
                           """,
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(0)
                .WithMessage(
                    "'GetString' fails for some inputs; instead of 'GetString': validate the input first, as Utf8.IsValid does for bytes, Utf16.IsValid for text and Ascii.IsValid for ASCII, return the failure for invalid input and convert valid input with a static encoding such as Encoding.UTF8; where a replacement character is the result you want, call the static encoding without the check, since it replaces invalid input; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"),
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(1)
                .WithMessage(
                    "'GetBytes' fails for some inputs; instead of 'GetBytes': validate the input first, as Utf8.IsValid does for bytes, Utf16.IsValid for text and Ascii.IsValid for ASCII, return the failure for invalid input and convert valid input with a static encoding such as Encoding.UTF8; where a replacement character is the result you want, call the static encoding without the check, since it replaces invalid input; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"));
    }

    [TestMethod]
    public Task WD8302_ConstructedEncodingGetByteCountMessage_AdvisesStaticEncoding_Reports()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static int Utf8(string text) => new UTF8Encoding().{|#0:GetByteCount|}(text);
                               public static int Utf16(string text) => new UnicodeEncoding().{|#1:GetByteCount|}(text);
                               public static int Utf32(string text) => new UTF32Encoding().{|#2:GetByteCount|}(text);
                               public static int StaticUtf8(string text) => Encoding.UTF8.GetByteCount(text);
                           }
                           """,
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(0)
                .WithMessage(
                    "'GetByteCount' fails for some inputs; instead of 'GetByteCount': use Encoding.UTF8.GetByteCount(s) (replacement fallback), or validate the text first; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"),
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(1)
                .WithMessage(
                    "'GetByteCount' fails for some inputs; instead of 'GetByteCount': use Encoding.Unicode.GetByteCount(s) (replacement fallback), or validate the text first; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"),
            new DiagnosticResult("WD8302", DiagnosticSeverity.Error)
                .WithLocation(2)
                .WithMessage(
                    "'GetByteCount' fails for some inputs; instead of 'GetByteCount': use Encoding.UTF32.GetByteCount(s) (replacement fallback), or validate the text first; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element (ward explain WD8302)"));
    }

    [TestMethod]
    public Task WD8302_SearchResultWithinTheSearchedCollection_NoReport()
    {
        // IndexOf and LastIndexOf give -1 or a position: one element at most n - 1, so + 1 lands in 0 .. n; a sequence or
        // a culture-sensitive search at most n, so a test on -1 leaves 0 .. n.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Paths
                           {
                               public static string FileName(string path) => path.Substring(path.LastIndexOf('/') + 1);

                               public static string AfterSeparator(string path) => path.Substring(path.LastIndexOfAny(['/', '\\']) + 1);

                               public static string AfterEquals(string text) => text.Substring(text.IndexOf('=', StringComparison.Ordinal) + 1);

                               public static string AfterRune(string text) => text.Substring(text.IndexOf(new System.Text.Rune('x')) + 1);

                               public static ReadOnlySpan<char> Tail(ReadOnlySpan<char> path) => path.Slice(path.LastIndexOf('/') + 1);

                               public static ReadOnlySpan<char> Rest(string text) => text.AsSpan(text.IndexOf(':') + 1);

                               public static string Extension(string path)
                               {
                                   var dot = path.LastIndexOf('.');
                                   return dot >= 0 ? path.Substring(dot) : "";
                               }

                               public static string Head(string path)
                               {
                                   var slash = path.IndexOf('/');
                                   return slash >= 0 ? path.Substring(0, slash) : path;
                               }

                               public static long Wide(string path)
                               {
                                   long slash = path.IndexOf('/');
                                   return slash >= 0 ? path[0] + slash : -1;
                               }

                               public static string Remainder(string text)
                               {
                                   var start = text.IndexOf(':') + 1;
                                   return text.Substring(start);
                               }

                               public static string Scheme(string address)
                               {
                                   var end = address.IndexOf("://", StringComparison.Ordinal);
                                   return end >= 0 ? address.Substring(end) : address;
                               }

                               public static char Separator(string text)
                               {
                                   var at = text.IndexOf(':');
                                   return at >= 0 ? text[at] : ' ';
                               }

                               public static char First(string text) => text.IndexOf(':') >= 0 ? text[0] : ' ';

                               public static int Found(int[] values, int value)
                               {
                                   var at = Array.IndexOf(values, value);
                                   return at >= 0 ? values[at] : 0;
                               }

                               public static int Spread(int[] values) => 100 / (Array.IndexOf(values, 0) + 2);

                               public static char Copied(string text)
                               {
                                   var at = text.IndexOf(':');
                                   var copy = at;
                                   return copy >= 0 ? text[copy] : ' ';
                               }

                               public static int Slashes(string text)
                               {
                                   var count = 0;
                                   for (var i = text.LastIndexOf('/'); i >= 0; i--)
                                       if (text[i] == '/')
                                           count++;

                                   return count;
                               }

                               public static int AfterColon(string text)
                               {
                                   var sum = 0;
                                   for (var i = text.IndexOf(':') + 1; i < text.Length; i++)
                                       sum += text[i];

                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_NullableLocalFromSearch_NoReport()
    {
        // The subject of Nullable<T>.Value keeps its own variable; a search in its initializer does not replace it.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Paths
                           {
                               public static int Found(string text)
                               {
                                   int? at = text.IndexOf(':');
                                   return at.HasValue ? at.Value : -1;
                               }

                               public static int Tested(string text)
                               {
                                   int? at = text.IndexOf(':');
                                   if (at is null)
                                       return -1;

                                   return at.Value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SearchWhoseArgumentReplacesTheCollection_Reports()
    {
        // The search reads its receiver before its argument replaces it; the use reads the replacement. A span receiver
        // is passed by reference, so the use's own call sees the replacement too.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Paths
                           {
                               private static char Colon(string _) => ':';

                               private static char Slash(ReadOnlySpan<char> _) => '/';

                               public static char First(string text) => text.IndexOf(Colon(text = "")) >= 0 ? {|WD8302:text[0]|} : ' ';

                               public static string After(string text)
                               {
                                   var at = text.IndexOf(Colon(text = ""));
                                   return text.{|WD8302:Substring|}(at + 1);
                               }

                               public static ReadOnlySpan<char> Tail(ReadOnlySpan<char> path)
                                   => path.{|WD8302:Slice|}(path.LastIndexOf(Slash(path = default)) + 1);

                               public static int FromAMiss(string text)
                               {
                                   var sum = 0;
                                   for (var i = text.IndexOf(':'); i < text.Length; i++)
                                       sum += {|WD8302:text[i]|};

                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_SearchResultOutsideTheRange_Reports()
    {
        // A miss gives -1, an empty or ignorable needle matches at n, another collection has another size, and a
        // collection or local written after the search no longer holds the range.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Paths
                           {
                               public static string Missing(string path) => path.{|WD8302:Substring|}(path.LastIndexOf('/'));

                               public static string TwoPast(string text) => text.{|WD8302:Substring|}(text.IndexOf(':') + 2);

                               public static string Empty(string path) => path.{|WD8302:Substring|}(path.LastIndexOf("", StringComparison.Ordinal) + 1);

                               public static string Ignorable(string text)
                                   => text.{|WD8302:Substring|}(text.IndexOf('­', StringComparison.InvariantCulture) + 1);

                               public static string Other(string path, string other) => path.{|WD8302:Substring|}(other.LastIndexOf('/') + 1);

                               public static char Unchecked(string text) => {|WD8302:text[text.IndexOf(':')]|};

                               public static string Replaced(string path)
                               {
                                   var slash = path.LastIndexOf('/');
                                   path = path.Trim();
                                   return path.{|WD8302:Substring|}(slash + 1);
                               }

                               public static string Moved(string path)
                               {
                                   var slash = path.LastIndexOf('/');
                                   slash++;
                                   return path.{|WD8302:Substring|}(slash + 1);
                               }

                               // The non-generic search answers a miss with the lower bound minus 1, which an Array can set.
                               public static int Shifted(Array values) => 100 {|WD8302:/|} (Array.{|WD8302:IndexOf|}(values, 0) + 2);

                               public static int ZeroBased(int[] values) => 100 / (Array.{|WD8302:IndexOf|}((Array)values, 0) + 2);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OrdinalSequenceSearchWithConstantNeedle_NoReport()
    {
        // An ordinal sequence search for a constant non-empty text of length L has the known fact
        // r == -1 || (r >= 0 && r <= n - L), so a test that rules out -1 bounds r + L by n and r + L - 1 below n.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Sequences
                           {
                               public static string AfterIndexOfOrdinal(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? address.Substring(at + 3) : address;
                               }

                               public static string AfterIndexOfOrdinalIgnoreCase(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.OrdinalIgnoreCase);
                                   return at >= 0 ? address.Substring(at + 3) : address;
                               }

                               public static string AfterLastIndexOfOrdinal(string address)
                               {
                                   var at = address.LastIndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? address.Substring(at + 3) : address;
                               }

                               public static string AfterLastIndexOfOrdinalIgnoreCase(string text)
                               {
                                   var at = text.LastIndexOf("END", StringComparison.OrdinalIgnoreCase);
                                   return at >= 0 ? text.Substring(at + 3) : text;
                               }

                               public static char IndexedEndOfNeedle(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? address[at + 2] : ' ';
                               }

                               public static char IndexedFromLastIndexOf(string address)
                               {
                                   var at = address.LastIndexOf("://", StringComparison.OrdinalIgnoreCase);
                                   return at >= 0 ? address[at + 2] : ' ';
                               }

                               public static char IndexedMinimumLength(string address)
                                   => address.IndexOf("://", StringComparison.Ordinal) >= 0 ? address[2] : ' ';

                               public static ReadOnlySpan<char> SpanIndexOf(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://");
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static ReadOnlySpan<char> SpanIndexOfAsSpan(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://".AsSpan());
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static ReadOnlySpan<char> SpanIndexOfStatic(ReadOnlySpan<char> address)
                               {
                                   var at = MemoryExtensions.IndexOf(address, "://");
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static ReadOnlySpan<char> SpanLastIndexOf(ReadOnlySpan<char> address)
                               {
                                   var at = address.LastIndexOf("://");
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static char SpanLastIndexOfIndexer(ReadOnlySpan<char> address)
                               {
                                   var at = address.LastIndexOf("://".AsSpan());
                                   return at >= 0 ? address[at + 2] : ' ';
                               }

                               public static ReadOnlySpan<char> SpanIndexOfOrdinal(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static ReadOnlySpan<char> SpanIndexOfOrdinalIgnoreCase(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://", StringComparison.OrdinalIgnoreCase);
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static char SpanIndexOfOrdinalIgnoreCaseIndexer(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://".AsSpan(), StringComparison.OrdinalIgnoreCase);
                                   return at >= 0 ? address[at + 2] : ' ';
                               }

                               public static Span<char> MutableSpanIndexOf(Span<char> address)
                               {
                                   var at = address.IndexOf("://");
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static Span<char> MutableSpanLastIndexOf(Span<char> address)
                               {
                                   var at = address.LastIndexOf("://");
                                   return at >= 0 ? address.Slice(at + 3) : address;
                               }

                               public static string ConstNeedle(string address)
                               {
                                   const string marker = "://";
                                   var at = address.IndexOf(marker, StringComparison.Ordinal);
                                   return at >= 0 ? address.Substring(at + 3) : address;
                               }

                               public static string LengthOneNeedle(string text)
                                   => text.Substring(text.IndexOf(":", StringComparison.Ordinal) + 1);

                               public static string HoistedEndTestedAgainstLength(string address)
                               {
                                   var end = address.IndexOf("://", StringComparison.Ordinal) + 3;
                                   return end >= 3 ? address.Substring(end) : address;
                               }

                               public static string IndexOfWithStart(string address)
                               {
                                   var at = address.IndexOf("://", 0, StringComparison.Ordinal);
                                   return at >= 0 ? address.Substring(at + 3) : address;
                               }

                               public static string NamedArguments(string address)
                               {
                                   var at = address.IndexOf(comparisonType: StringComparison.Ordinal, value: "://");
                                   return at >= 0 ? address.Substring(at + 3) : address;
                               }

                               public static string RangeSlice(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? address[(at + 3)..] : address;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_OrdinalSequenceSearchOutsideBoundOrMissOpen_Reports()
    {
        // Offsets past L, culture searches, empty or non-constant needles, SearchValues<string>, and paths where the
        // miss (-1) stays open must all report.
        return VerifyAsync("""
                           using System;
                           using System.Buffers;

                           [Ward.FunctionalCore]
                           public static class Sequences
                           {
                               public static string PastNeedleSubstring(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 4) : address;
                               }

                               public static char PastNeedleIndexer(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at >= 0 ? {|WD8302:address[at + 3]|} : ' ';
                               }

                               public static ReadOnlySpan<char> PastNeedleSpanSlice(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://");
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 4) : address;
                               }

                               public static ReadOnlySpan<char> PastNeedleSpanLastIndexOf(ReadOnlySpan<char> address)
                               {
                                   var at = address.LastIndexOf("://");
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 4) : address;
                               }

                               public static string DefaultCultureIndexOf(string address)
                               {
                                   var at = address.IndexOf("://");
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 3) : address;
                               }

                               public static string DefaultCultureLastIndexOf(string address)
                               {
                                   var at = address.LastIndexOf("://");
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 3) : address;
                               }

                               public static string InvariantCultureIndexOf(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.InvariantCulture);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 3) : address;
                               }

                               public static string InvariantCultureIgnoreCaseIndexOf(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.InvariantCultureIgnoreCase);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 3) : address;
                               }

                               public static string CurrentCultureLastIndexOf(string address)
                               {
                                   var at = address.LastIndexOf("://", StringComparison.CurrentCulture);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 3) : address;
                               }

                               public static ReadOnlySpan<char> SpanInvariantCulture(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://", StringComparison.InvariantCulture);
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 3) : address;
                               }

                               public static string VariableComparison(string address, StringComparison comparison)
                               {
                                   var at = address.{|WD8302:IndexOf|}("://", comparison);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 3) : address;
                               }

                               public static string EmptyStringNeedle(string address)
                               {
                                   var at = address.IndexOf("", StringComparison.Ordinal);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 1) : address;
                               }

                               public static ReadOnlySpan<char> EmptySpanNeedle(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("");
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 1) : address;
                               }

                               public static ReadOnlySpan<char> EmptySpanAsSpanNeedle(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("".AsSpan(), StringComparison.Ordinal);
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 1) : address;
                               }

                               public static string VariableStringNeedle(string address, string needle)
                               {
                                   var at = address.IndexOf(needle, StringComparison.Ordinal);
                                   return at >= 0 ? address.{|WD8302:Substring|}(at + 1) : address;
                               }

                               public static ReadOnlySpan<char> VariableSpanNeedle(ReadOnlySpan<char> address, ReadOnlySpan<char> needle)
                               {
                                   var at = address.IndexOf(needle);
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 1) : address;
                               }

                               public static ReadOnlySpan<char> VariableAsSpanNeedle(ReadOnlySpan<char> address, string needle)
                               {
                                   var at = address.IndexOf(needle.AsSpan(), StringComparison.Ordinal);
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 1) : address;
                               }

                               public static ReadOnlySpan<char> SearchValuesStringNeedle(ReadOnlySpan<char> address, SearchValues<string> needles)
                               {
                                   var at = address.IndexOfAny(needles);
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 1) : address;
                               }

                               public static ReadOnlySpan<char> SlicedConstantNeedle(ReadOnlySpan<char> address)
                               {
                                   var at = address.IndexOf("://".{|WD8302:AsSpan|}(1));
                                   return at >= 0 ? address.{|WD8302:Slice|}(at + 2) : address;
                               }

                               public static string UntestedPositionString(string address)
                                   => address.{|WD8302:Substring|}(address.IndexOf("://", StringComparison.Ordinal) + 3);

                               public static ReadOnlySpan<char> UntestedPositionSpan(ReadOnlySpan<char> address)
                                   => address.{|WD8302:Slice|}(address.IndexOf("://") + 3);

                               public static string MissBranchNeedsLengthMinusOne(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at < 0 ? address.{|WD8302:Substring|}(2) : address;
                               }

                               public static char MissBranchIndexer(string address)
                               {
                                   var at = address.IndexOf("://", StringComparison.Ordinal);
                                   return at == -1 ? {|WD8302:address[1]|} : address[at + 2];
                               }

                               public static string HoistedPlusNeedleTestedNonNegativeString(string address)
                               {
                                   var end = address.IndexOf("://", StringComparison.Ordinal) + 3;
                                   return end >= 0 ? address.{|WD8302:Substring|}(end) : address;
                               }

                               public static ReadOnlySpan<char> HoistedPlusNeedleTestedNonNegativeSpan(ReadOnlySpan<char> address)
                               {
                                   var end = address.IndexOf("://") + 3;
                                   return end >= 0 ? address.{|WD8302:Slice|}(end) : address;
                               }

                               public static int ForLoopFromLastIndexOfPlusOffset(string address)
                               {
                                   var sum = 0;
                                   for (var i = address.LastIndexOf("://", StringComparison.Ordinal) + 2; i >= 0; i--)
                                       sum += {|WD8302:address[i]|};

                                   return sum;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImmutableArrayToDictionaryWithDistinctKeys_NoReport()
    {
        // distinct(immutableArray, keySelector[, comparer]): the ImmutableArrayExtensions overloads, which overload
        // resolution prefers over Enumerable's for an ImmutableArray<T>, with pairwise distinct constant keys.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Keys
                           {
                               public static Dictionary<string, string> Selected() => ((ImmutableArray<string>)["a", "b"]).ToDictionary(name => name);

                               public static Dictionary<string, string> Compared()
                                   => ((ImmutableArray<string>)["a", "B"]).ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);

                               public static Dictionary<string, int> Elements()
                                   => ((ImmutableArray<(string Name, int Size)>)[("a", 1), ("b", 2)]).ToDictionary(item => item.Name, item => item.Size);

                               public static Dictionary<string, int> ElementsCompared()
                                   => ((ImmutableArray<(string Name, int Size)>)[("a", 1), ("b", 2)]).ToDictionary(item => item.Name, item => item.Size, StringComparer.Ordinal);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ImmutableArrayToDictionaryWithRepeatedOrUnknownKeys_Reports()
    {
        // Each overload throws ArgumentException on a repeated key, as Enumerable.ToDictionary does (measured
        // 2026-12-05 with SDK 11.0.100): a repeated constant, keys that the comparer makes equal, and keys the rule
        // cannot read.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Keys
                           {
                               public static Dictionary<string, string> Selected() => ((ImmutableArray<string>)["a", "a"]).{|WD8302:ToDictionary|}(name => name);

                               public static Dictionary<string, string> Compared()
                                   => ((ImmutableArray<string>)["a", "A"]).{|WD8302:ToDictionary|}(name => name, StringComparer.OrdinalIgnoreCase);

                               public static Dictionary<string, int> Elements(ImmutableArray<string> names)
                                   => names.{|WD8302:ToDictionary|}(name => name, name => name.Length);

                               public static Dictionary<string, int> ElementsCompared(ImmutableArray<string> names, IEqualityComparer<string> comparer)
                                   => names.{|WD8302:ToDictionary|}(name => name, name => name.Length, comparer);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArraySizeConstantSizeOrTested_NoReport()
    {
        // A size that cannot be negative: a constant, a Length or Count plus a constant, an unsigned value, a size
        // tested against 0 on the way to the creation.
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Sizes
                           {
                               private const int Width = 4;

                               public static int[] Constant() => new int[3];

                               public static int[] Named() => new int[Width];

                               public static int[] Listed() => new[] { 1, 2 };

                               public static int[] Copy(int[] values) => new int[values.Length];

                               public static int[] OneMore(string text) => new int[text.Length + 1];

                               public static string[] FromList(List<string> names) => new string[names.Count];

                               public static int[] FromImmutable(ImmutableArray<int> values) => new int[values.Length];

                               public static int[] Unsigned(uint size) => new int[size];

                               public static int[] Narrow(byte size) => new int[size];

                               public static int[] Tested(int size) => size >= 0 ? new int[size] : [];

                               public static int[] Pattern(long size) => size is >= 0 ? new int[size] : [];

                               public static int[] Early(int size)
                               {
                                   if (size < 0)
                                       return [];

                                   return new int[size];
                               }

                               public static int[] Shorter(int count) => count > 0 ? new int[count - 1] : [];

                               public static int[,] Grid(int rows, int columns) => rows >= 0 && columns >= 0 ? new int[rows, columns] : new int[0, 0];

                               public static int[][] Jagged(int[] lengths) => new int[lengths.Length][];

                               public static int[] Held(List<int> values)
                               {
                                   var count = values.Count + 2;
                                   values.Clear();
                                   return new int[count - 2];
                               }

                               public static int Share(List<int> values, int total)
                               {
                                   var count = values.Count;
                                   values.Clear();
                                   return total / (count + 1);
                               }

                               public static int[] Concatenated(int[] first, List<int> second) => new int[first.Length + second.Count];

                               public static int[] HeldSum(List<int> first, string second)
                               {
                                   var count = first.Count - 1;
                                   return new int[count + second.Length + 1];
                               }

                               public static int Three() => Total(1, 2, 3);

                               private static int Total(params int[] values) => values.Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LocalHeldFromASystemSize_NoReport()
    {
        // A local that only its initializer writes keeps the Length or Count it got there, plus a constant k, so it is
        // at least k for the divisor, the index and the size forms, whatever the member does to the collection
        // afterwards.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Held
                           {
                               public static int Spread(List<int> values, int total)
                               {
                                   var n = values.Count + 1;
                                   values.Add(1);
                                   return total % n;
                               }

                               public static int At(int[] values, string text)
                               {
                                   var n = text.Length;
                                   return n < values.Length ? values[n] : 0;
                               }

                               public static int[] Sized(string text)
                               {
                                   var n = text.Length;
                                   return new int[n];
                               }

                               public static int[] Wide(int[] values)
                               {
                                   nint n = values.Length;
                                   return new int[n];
                               }

                               public static int[] Shifted(List<int> values)
                               {
                                   var n = values.Count - 1;
                                   return new int[n + 1];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LocalHeldFromASystemSize_Reports()
    {
        // The fact needs a System type's own Length or Count and a local that nothing writes after its initializer.
        // It bounds the local, not the collection: after Clear, values[n - 1] reports although n > 0 is tested.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Bag
                           {
                               public int Count => -1;

                               public long Length => -1;
                           }

                           [Ward.FunctionalCore]
                           public static class Held
                           {
                               public static int[] OwnCount(Bag bag)
                               {
                                   var n = bag.Count;
                                   return new int[{|WD8302:n|}];
                               }

                               public static int[] OwnLength(Bag bag)
                               {
                                   var n = bag.Length;
                                   return new int[{|WD8302:n|}];
                               }

                               public static int[] Decremented(int[] values)
                               {
                                   var n = values.Length;
                                   n--;
                                   return new int[{|WD8302:n|}];
                               }

                               public static int[] Added(int[] values, int by)
                               {
                                   var n = values.Length;
                                   n += by;
                                   return new int[{|WD8302:n|}];
                               }

                               public static int[] ByRef(int[] values)
                               {
                                   var n = values.Length;
                                   Lower(ref n);
                                   return new int[{|WD8302:n|}];
                               }

                               public static int[] InLocalFunction(int[] values)
                               {
                                   var n = values.Length;
                                   Reset();
                                   return new int[{|WD8302:n|}];

                                   void Reset() => n = -1;
                               }

                               public static int[] Deconstructed(int[] values)
                               {
                                   var n = values.Length;
                                   (n, _) = (-1, 0);
                                   return new int[{|WD8302:n|}];
                               }

                               public static int Last(List<int> values)
                               {
                                   var n = values.Count;
                                   if (n > 0)
                                   {
                                       values.Clear();
                                       return {|WD8302:values[n - 1]|};
                                   }

                                   return 0;
                               }

                               public static int Divided(List<int> values, int total)
                               {
                                   var n = values.Count;
                                   return total {|WD8302:/|} n;
                               }

                               public static int[] HeldBelowZeroInASum(List<int> first, string second)
                               {
                                   var count = first.Count - 1;
                                   return new int[{|WD8302:count + second.Length|}];
                               }

                               public static int[] WrittenInASum(List<int> first, string second, int by)
                               {
                                   var count = first.Count;
                                   count -= by;
                                   return new int[{|WD8302:count + second.Length|}];
                               }

                               // Not read as a size, so these report although the value cannot be negative: a size
                               // through ?. and LongLength.
                               public static int[] Conditional(int[] values)
                               {
                                   var n = values?.Length;
                                   return n.HasValue ? new int[{|WD8302:n.Value|}] : [];
                               }

                               public static int[] Long(int[] values)
                               {
                                   var n = values.LongLength;
                                   return new int[{|WD8302:n|}];
                               }

                               private static void Lower(ref int value) => value = -1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArraySizeThatCanBeNegative_Reports()
    {
        // new T[size] throws OverflowException for a negative size (measured 2026-12-05 with SDK 11.0.100): a size
        // from a parameter, a Length minus a constant, a test that leaves a negative value, a size changed after its
        // test, a product the rule does not read, and a search position, which is -1 for a miss.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sizes
                           {
                               public static int[] Given(int size) => new int[{|WD8302:size|}];

                               public static long[] Wide(long size) => new long[{|WD8302:size|}];

                               public static int[] Shorter(int[] values) => new int[{|WD8302:values.Length - 1|}];

                               public static int[] Loose(int size) => size > -2 ? new int[{|WD8302:size|}] : [];

                               public static int[] Scaled(int size) => size >= 0 ? new int[{|WD8302:size * 2|}] : [];

                               public static int[,] Grid(int rows) => new int[{|WD8302:rows|}, 2];

                               public static int[][] Jagged(int size) => new int[{|WD8302:size|}][];

                               public static int[] Found(string text) => new int[{|WD8302:text.IndexOf('a')|}];

                               public static int[] Changed(int size)
                               {
                                   if (size < 0)
                                       return [];

                                   size--;
                                   return new int[{|WD8302:size|}];
                               }

                               public static int[] HeldLess(int[] values)
                               {
                                   var count = values.Length - 1;
                                   return new int[{|WD8302:count|}];
                               }

                               public static int[] Rewritten(int[] values, int by)
                               {
                                   var count = values.Length;
                                   count -= by;
                                   return new int[{|WD8302:count|}];
                               }

                               public static int[] Difference(int[] first, int[] second) => new int[{|WD8302:first.Length - second.Length|}];

                               public static int[] Mixed(int[] first, int more) => new int[{|WD8302:first.Length + more|}];

                               public static int[] WrittenInLambda(int[] values)
                               {
                                   var count = values.Length;
                                   System.Action reset = () => count = -1;
                                   reset();
                                   return new int[{|WD8302:count|}];
                               }

                               public static int[] WrittenAsOut(int[] values, string text)
                               {
                                   var count = values.Length;
                                   _ = int.TryParse(text, out count);
                                   return new int[{|WD8302:count|}];
                               }

                               public static int[] WrittenThroughAlias(int[] values)
                               {
                                   var count = values.Length;
                                   ref var alias = ref count;
                                   alias = -1;
                                   return new int[{|WD8302:count|}];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArraySegmentSpanOrMemory_Reports()
    {
        // Every writable Span/Memory form over an ArraySegment<object> backed by a string[] throws
        // ArrayTypeMismatchException, even at length 0 (measured 2026-12-05, MemberTableRuntimeTests.ArraySegmentForms_Measure).
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class SegmentReports
                           {
                               public static Span<object> WholeSpan(ArraySegment<object> segment) => segment.{|WD8302:AsSpan|}();

                               public static Memory<object> WholeMemory(ArraySegment<object> segment) => segment.{|WD8302:AsMemory|}();

                               public static Span<object> ImplicitSpan(ArraySegment<object> segment)
                               {
                                   Span<object> span = {|WD8302:segment|};
                                   return span;
                               }

                               public static Memory<object> ImplicitMemory(ArraySegment<object> segment)
                               {
                                   Memory<object> memory = {|WD8302:segment|};
                                   return memory;
                               }

                               public static Span<object> GuardedCovariantStart(ArraySegment<object> segment)
                                   => segment.Count >= 1 ? segment.{|WD8302:AsSpan|}(1) : default;

                               public static Span<object> GuardedCovariantSlice(ArraySegment<object> segment)
                                   => segment.Count >= 2 ? segment.{|WD8302:AsSpan|}(0, 2) : default;

                               public static Memory<object> GuardedCovariantMemoryStart(ArraySegment<object> segment)
                                   => segment.Count >= 1 ? segment.{|WD8302:AsMemory|}(1) : default;

                               public static Memory<object> GuardedCovariantMemorySlice(ArraySegment<object> segment)
                                   => segment.Count >= 2 ? segment.{|WD8302:AsMemory|}(0, 2) : default;

                               public static Span<T> GenericSpan<T>(ArraySegment<T> segment) => segment.{|WD8302:AsSpan|}();

                               public static Span<object> CovariantLocal()
                               {
                                   var names = new string[2];
                                   var segment = new ArraySegment<object>(names);
                                   return segment.{|WD8302:AsSpan|}();
                               }

                               public static Span<object> ImplicitCovariantLocal()
                               {
                                   ArraySegment<object> segment = new string[2];
                                   return segment.{|WD8302:AsSpan|}();
                               }

                               public static Span<object> AliasedSegment()
                               {
                                   var exact = new object[2];
                                   var segment = new ArraySegment<object>(exact);
                                   ref var alias = ref segment;
                                   alias = new ArraySegment<object>(new string[2]);
                                   return segment.{|WD8302:AsSpan|}();
                               }

                               public static ArraySegment<object> CovariantLocalSetter()
                               {
                                   var segment = new ArraySegment<object>(new string[2]);
                                   if (segment.Count >= 1)
                                       {|WD8302:segment[0]|} = 1;
                                   return segment;
                               }

                               public static Span<object> ReassignedSegment(ArraySegment<object> other)
                               {
                                   var exact = new object[2];
                                   var segment = new ArraySegment<object>(exact);
                                   segment = other;
                                   return segment.{|WD8302:AsSpan|}();
                               }

                               public static Span<object> ReassignedBacking(object[] other)
                               {
                                   var exact = new object[2];
                                   var segment = new ArraySegment<object>(exact);
                                   exact = other;
                                   return segment.{|WD8302:AsSpan|}();
                               }

                               public static Span<int> UnguardedIntStart(ArraySegment<int> segment, int start)
                                   => segment.{|WD8302:AsSpan|}(start);

                               public static Span<int> UnguardedIntSlice(ArraySegment<int> segment, int start, int length)
                                   => segment.{|WD8302:AsSpan|}(start, length);

                               public static Memory<int> UnguardedMemoryStart(ArraySegment<int> segment, int start)
                                   => segment.{|WD8302:AsMemory|}(start);

                               public static Memory<int> UnguardedMemorySlice(ArraySegment<int> segment, int start, int length)
                                   => segment.{|WD8302:AsMemory|}(start, length);

                               public static Span<int> IndexOverload(ArraySegment<int> segment)
                                   => segment.Count >= 1 ? segment.{|WD8302:AsSpan|}(^1) : default;

                               public static Span<int> RangeOverload(ArraySegment<int> segment)
                                   => segment.Count >= 2 ? segment.{|WD8302:AsSpan|}(0..1) : default;

                               public static ArraySegment<int> SliceOne(ArraySegment<int> segment)
                                   => segment.Count >= 1 ? segment.{|WD8302:Slice|}(1) : default;

                               public static ArraySegment<int> SliceTwo(ArraySegment<int> segment)
                                   => segment.Count >= 2 ? segment.{|WD8302:Slice|}(0, 1) : default;

                               public static ArraySegment<int> UnguardedCtor(int[] values, int offset, int count)
                                   => new {|WD8302:ArraySegment|}<int>(values, offset, count);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArraySegmentSpanOrMemory_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class SegmentSafe
                           {
                               public static ArraySegment<object> WholeCtor(object[] values) => new ArraySegment<object>(values);

                               public static ArraySegment<object> ImplicitFromArray(object[] values) => values;

                               public static ArraySegment<object> GuardedCtor(object[] values, int count)
                                   => count >= 0 && count <= values.Length ? new ArraySegment<object>(values, 0, count) : default;

                               public static Span<int> IntSpan(ArraySegment<int> segment) => segment.AsSpan();

                               public static Memory<string> StringMemory(ArraySegment<string> segment) => segment.AsMemory();

                               public static Span<Enum> EnumSpan(ArraySegment<Enum> segment) => segment.AsSpan();

                               public static Span<DayOfWeek> ImplicitValueSpan(ArraySegment<DayOfWeek> segment)
                               {
                                   Span<DayOfWeek> span = segment;
                                   return span;
                               }

                               public static Memory<int> ImplicitValueMemory(ArraySegment<int> segment)
                               {
                                   Memory<int> memory = segment;
                                   return memory;
                               }

                               public static Span<int> GuardedIntStart(ArraySegment<int> segment, int start)
                                   => start >= 0 && start <= segment.Count ? segment.AsSpan(start) : default;

                               public static Span<int> GuardedIntSlice(ArraySegment<int> segment, int length)
                                   => length >= 0 && length <= segment.Count ? segment.AsSpan(0, length) : default;

                               public static Memory<int> GuardedMemoryStart(ArraySegment<int> segment, int start)
                                   => start >= 0 && start <= segment.Count ? segment.AsMemory(start) : default;

                               public static Memory<int> GuardedMemorySlice(ArraySegment<int> segment)
                                   => segment.Count >= 3 ? segment.AsMemory(1, 2) : default;

                               public static int ExactLocalSegments()
                               {
                                   var backing = new object[3];
                                   var whole = new ArraySegment<object>(backing);
                                   var ranged = new ArraySegment<object>(count: 2, offset: 0, array: backing);
                                   ArraySegment<object> converted = backing;
                                   ArraySegment<object> empty = ArraySegment<object>.Empty;
                                   ArraySegment<object> defaulted = default;
                                   var parameterless = new ArraySegment<object>();

                                   Span<object> s1 = whole;
                                   Memory<object> m1 = ranged;
                                   var s2 = converted.AsSpan();
                                   var m2 = empty.AsMemory();
                                   var s3 = defaulted.AsSpan();
                                   var s4 = parameterless.AsSpan();
                                   var s5 = ArraySegment<object>.Empty.AsSpan();
                                   var s6 = default(ArraySegment<object>).AsSpan();
                                   var s7 = new ArraySegment<object>(backing).AsSpan();
                                   var s8 = new ArraySegment<object>(new object[2]).AsSpan();
                                   var s9 = new ArraySegment<object>(["a", "b"]).AsSpan();
                                   ArraySegment<object> fromNull = null!;
                                   var s10 = fromNull.AsSpan();
                                   if (whole.Count >= 1)
                                       whole[0] = 1;
                                   return s1.Length + m1.Length + s2.Length + m2.Length + s3.Length + s4.Length + s5.Length + s6.Length + s7.Length + s8.Length + s9.Length + s10.Length;
                               }

                               public static Span<T> StructGenericSpan<T>(ArraySegment<T> segment) where T : struct => segment.AsSpan();

                               public static Span<T> EnumGenericSpan<T>(ArraySegment<T> segment) where T : Enum => segment.AsSpan();

                               public static ReadOnlySpan<object> ReadOnlySpanView(ArraySegment<object> segment) => segment;

                               public static ReadOnlyMemory<object> ReadOnlyMemoryView(ArraySegment<object> segment) => segment;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_ArraySegmentInsteadAlternatives_NoReport()
    {
        // Proves that every replacement named in the ArraySegment<T> instead texts stays silent under WD8302,
        // including for covariant ArraySegment<object> and two non-constant bounds.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class SegmentInstead
                           {
                               public static object[] CopyOrToArray(ArraySegment<object> segment)
                                   => ((ReadOnlySpan<object>)segment).ToArray();

                               public static int Iterate(ArraySegment<object> segment)
                               {
                                   ReadOnlySpan<object> view = segment;
                                   var count = 0;
                                   foreach (var _ in view)
                                       count++;
                                   return count;
                               }

                               public static ReadOnlySpan<object> SliceOneReadOnly(ArraySegment<object> segment, int index)
                               {
                                   ReadOnlySpan<object> view = segment;
                                   return index >= 0 && index <= view.Length ? view.Slice(index) : default;
                               }

                               public static ReadOnlySpan<object> SliceTwoReadOnly(ArraySegment<object> segment, int index, int count)
                               {
                                   ReadOnlySpan<object> view = segment;
                                   if (index >= 0 && index <= view.Length)
                                   {
                                       var tail = view.Slice(index);
                                       if (count >= 0 && count <= tail.Length)
                                           return tail.Slice(0, count);
                                   }

                                   return default;
                               }

                               public static ReadOnlyMemory<object> SliceMemoryOneReadOnly(ArraySegment<object> segment, int start)
                               {
                                   ReadOnlyMemory<object> view = segment;
                                   return start >= 0 && start <= view.Length ? view.Slice(start) : default;
                               }

                               public static ReadOnlyMemory<object> SliceMemoryTwoReadOnly(ArraySegment<object> segment, int start, int length)
                               {
                                   ReadOnlyMemory<object> view = segment;
                                   if (start >= 0 && start <= view.Length)
                                   {
                                       var tail = view.Slice(start);
                                       if (length >= 0 && length <= tail.Length)
                                           return tail.Slice(0, length);
                                   }

                                   return default;
                               }

                               public static Span<int> SliceTwoWritableSpan(ArraySegment<int> segment, int start, int length)
                               {
                                   if (start >= 0 && start <= segment.Count)
                                   {
                                       var tail = segment.AsSpan(start);
                                       if (length >= 0 && length <= tail.Length)
                                           return tail.Slice(0, length);
                                   }

                                   return default;
                               }

                               public static Memory<int> SliceTwoWritableMemory(ArraySegment<int> segment, int start, int length)
                               {
                                   if (start >= 0 && start <= segment.Count)
                                   {
                                       var tail = segment.AsMemory(start);
                                       if (length >= 0 && length <= tail.Length)
                                           return tail.Slice(0, length);
                                   }

                                   return default;
                               }

                               public static ReadOnlySpan<object> ArrayTwoStepInsteadOfCtor(object[] array, int offset, int count)
                               {
                                   ReadOnlySpan<object> view = array;
                                   if (offset >= 0 && offset <= view.Length)
                                   {
                                       var tail = view.Slice(offset);
                                       if (count >= 0 && count <= tail.Length)
                                           return tail.Slice(0, count);
                                   }

                                   return default;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_UserConversionOnTheLeftOfCoalesce_CanChangeTheCollection()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Collections.Generic;

                           public class Note { }
                           public sealed class Plain : Note { }
                           public readonly struct Clearing(List<string> list)
                           {
                               private readonly List<string> _list = list;
                               public static implicit operator Note(Clearing c) { c._list.Clear(); return new Plain(); }
                           }
                           public readonly struct ClearingText(List<string> list)
                           {
                               private readonly List<string> _list = list;
                               public static implicit operator string(ClearingText c) { c._list.Clear(); return ""; }
                           }
                           [Ward.FunctionalCore]
                           public static class C
                           {
                               public static string A(List<string> slots, Clearing? c, Plain p) { if (slots.Count >= 1) {|WD8302:slots[0]|} += c ?? (Note)p; return ""; }
                               public static string B(List<string> slots, ClearingText? c) { if (slots.Count >= 1) {|WD8302:slots[0]|} += c ?? "none"; return ""; }
                               public static string D(List<string> slots, ClearingText? c) { if (slots.Count >= 1) {|WD8302:slots[0]|} = c ?? "none"; return ""; }
                               public static string E(List<string> slots, int? c) { if (slots.Count >= 1) slots[0] += c ?? 1L; return ""; }
                               // DateTime to DateTimeOffset is an operator too, but one of the framework.
                               public static string F(List<System.DateTimeOffset> slots, System.DateTime? c, System.DateTimeOffset at) { if (slots.Count >= 1) slots[0] = c ?? at; return ""; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LegacyAfter014_Reports()
    {
        // Legacy findings F1-F7 of verdict-0.14.0.md (measured 2026-12-05 with SDK 11.0.100,
        // MemberTableRuntimeTests.LegacyAfter014_Measure). Each failed on 9e2911d.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Numerics;

                           public class BaseItem { }
                           public sealed class DerivedItem : BaseItem { }
                           public sealed class ClearingInt(List<int> list)
                           {
                               public static implicit operator int(ClearingInt c) { c._list.Clear(); return 0; }
                               private readonly List<int> _list = list;
                           }
                           public sealed class ClearingObj(List<object?> list)
                           {
                               public static implicit operator int(ClearingObj c) { c._list.Clear(); return 0; }
                               private readonly List<object?> _list = list;
                           }
                           public sealed class ClearingLong(List<long> list)
                           {
                               public static implicit operator int(ClearingLong c) { c._list.Clear(); return 0; }
                               private readonly List<long> _list = list;
                           }
                           public sealed class ClearingNullable(List<int?> list)
                           {
                               public static implicit operator int(ClearingNullable c) { c._list.Clear(); return 0; }
                               private readonly List<int?> _list = list;
                           }
                           public sealed class ClearingDerived(List<BaseItem> list)
                           {
                               public static implicit operator DerivedItem(ClearingDerived c) { c._list.Clear(); return new(); }
                               private readonly List<BaseItem> _list = list;
                           }
                           public sealed class ClearingBig(List<BigInteger> list)
                           {
                               public static implicit operator int(ClearingBig c) { c._list.Clear(); return 0; }
                               private readonly List<BigInteger> _list = list;
                           }

                           [Ward.FunctionalCore]
                           public static class LegacyReports
                           {
                               // F1: conditional ref assigning null emits ldelema and checks element type.
                               public static void CondRefNull(object?[] slots, bool flag, object? fallback)
                               {
                                   if (slots.Length >= 1)
                                   {
                                       (flag ? ref {|WD8302:slots[0]|} : ref fallback) = null;
                                       (flag ? ref {|WD8302:slots[0]|} : ref fallback) ??= null;
                                       ((flag ? ref {|WD8302:slots[0]|} : ref fallback), _) = (null, 1);
                                   }
                               }

                               // F2: target-typed element conversions in tuple-literal deconstructions.
                               public static int TupleLitFirst(List<int> slots, ClearingInt box)
                               {
                                   if (slots.Count >= 2) { ({|WD8302:slots[0]|}, _) = (box, 1); return {|WD8302:slots[1]|}; }
                                   return 0;
                               }
                               public static int TupleLitSecond(List<int> slots, ClearingInt box)
                               {
                                   if (slots.Count >= 2) { int x; ({|WD8302:slots[0]|}, x) = (1, box); return {|WD8302:slots[1]|} + x; }
                                   return 0;
                               }
                               public static int TupleLitNested(List<int> slots, ClearingInt box)
                               {
                                   if (slots.Count >= 2) { (_, ({|WD8302:slots[0]|}, _)) = (1, (box, 2)); return {|WD8302:slots[1]|}; }
                                   return 0;
                               }
                               public static int TupleLitDynamic(List<int> slots, dynamic val)
                               {
                                   if (slots.Count >= 2) { ({|WD8302:slots[0]|}, _) = (val, 1); return {|WD8302:slots[1]|}; }
                                   return 0;
                               }

                               // F3: nested/wrapped conversions and standalone user conversion between test and use.
                               public static object? BoxedUser(List<object?> s, ClearingObj c)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = (int)c; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static object? BoxedCoalesce(List<object?> s, ClearingObj c)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} ??= (int)c; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static object? BoxedDyn(List<object?> s, dynamic d)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = (int)d; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static long WidenedUser(List<long> s, ClearingLong c)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = c; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static long WidenedCompound(List<long> s, ClearingLong c)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} += c; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static int? NullableUser(List<int?> s, ClearingNullable c)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = c; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static BaseItem RefWidened(List<BaseItem> s, ClearingDerived c)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = c; return {|WD8302:s[1]|}; }
                                   return new();
                               }
                               public static BigInteger BigIntOuter(List<BigInteger> s, ClearingBig b)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = (int)b; return {|WD8302:s[1]|}; }
                                   return 0;
                               }
                               public static int TernaryUser(List<int> s, ClearingInt c, bool flag)
                               {
                                   if (s.Count >= 2) { {|WD8302:s[0]|} = flag ? c : 0; return {|WD8302:s[1]|}; }
                                   return 0;
                               }

                               // F4: precondition setter with struct receiver mutated on the right side.
                               private static int Reset(ref ArraySegment<int> seg) { seg = default; return 1; }
                               public static ArraySegment<int> SegReset(ArraySegment<int> seg)
                               {
                                   if (seg.Count >= 1) {|WD8302:seg[0]|} = Reset(ref seg);
                                   return seg;
                               }

                               // F5: ArraySegment<T>[^1] unguarded read/write, rhs reset, and covariant write.
                               public static int SegHatRead(ArraySegment<int> seg) => {|WD8302:seg[^1]|};
                               public static ArraySegment<int> SegHatWrite(ArraySegment<int> seg) { {|WD8302:seg[^1]|} = 1; return seg; }
                               public static ArraySegment<int> SegHatReset(ArraySegment<int> seg)
                               {
                                   if (seg.Count >= 1) {|WD8302:seg[^1]|} = Reset(ref seg);
                                   return seg;
                               }
                               public static ArraySegment<object> SegHatCovariant(ArraySegment<object> seg)
                               {
                                   if (seg.Count >= 1) {|WD8302:seg[^1]|} = 1;
                                   return seg;
                               }

                               // F6: Vector / Vector<T> rows require vector(T).
                               public static Vector<decimal> VecAdd(Vector<decimal> a, Vector<decimal> b) => a {|WD8302:+|} b;
                               public static decimal VecDot(Vector<decimal> a, Vector<decimal> b) => Vector.{|WD8302:Dot|}(a, b);
                               public static Vector<char> VecAbs(Vector<char> a) => Vector.{|WD8302:Abs|}(a);
                               public static bool VecEq(Vector<decimal> a, Vector<decimal> b) => a.{|WD8302:Equals|}(b);
                               public static bool VecTryCopy(Vector<decimal> a, Span<decimal> dst) => a.{|WD8302:TryCopyTo|}(dst);
                               public static void VecStoreUnsafe(Vector<decimal> a, ref decimal dst) => Vector.{|WD8302:StoreUnsafe|}(a, ref dst);

                               // F7: implicit string concatenation (+=, +) and interpolation ($"...") invoking user
                               // ToString() or IFormattable / ISpanFormattable inside a positional store.
                               public sealed class BadSealed { public override string ToString() => "x"; }
                               public class BadBase { public override string ToString() => "x"; }
                               public sealed class DerivedFromBadBase : BadBase { }
                               public sealed class FormattableOnly : IFormattable
                               {
                                   public string ToString(string? format, IFormatProvider? provider) => "x";
                               }
                               public readonly record struct BadRecordGetter(int X) { public int Y => X + 1; }
                               public sealed record BadNominalRecord { public int Size { get => field + 1; init => field = value; } }
                               public readonly record struct BadRecordField(object Value);
                               public readonly record struct BadRecordPrint(int X)
                               {
                                   private bool PrintMembers(System.Text.StringBuilder builder) => false;
                               }

                               public static string StringConcatObj(List<string> slots, object obj)
                               {
                                   if (slots.Count >= 2) { {|WD8302:slots[0]|} += obj; return {|WD8302:slots[1]|}; }
                                   return "";
                               }
                               public static string StringConcatUri(List<string> slots, Uri uri)
                               {
                                   if (slots.Count >= 2) { {|WD8302:slots[0]|} += uri; return {|WD8302:slots[1]|}; }
                                   return "";
                               }
                               public static string StringConcatCompoundNested(List<string> slots, object obj)
                               {
                                   if (slots.Count >= 2) { {|WD8302:slots[0]|} += "a" + obj; return {|WD8302:slots[1]|}; }
                                   return "";
                               }
                               public static string StringConcatAssign(List<string> slots, object obj)
                               {
                                   if (slots.Count >= 2) { {|WD8302:slots[0]|} = "a" + obj; return {|WD8302:slots[1]|}; }
                                   return "";
                               }
                               public static string StringInterpAssign(List<string> slots, object obj)
                               {
                                   if (slots.Count >= 2) { {|WD8302:slots[0]|} = $"{obj}"; return {|WD8302:slots[1]|}; }
                                   return "";
                               }
                               public static string StringInterpFormattable(List<string> slots, FormattableOnly fmt)
                               {
                                   if (slots.Count >= 2) { {|WD8302:slots[0]|} = $"{fmt}"; return {|WD8302:slots[1]|}; }
                                   return "";
                               }
                               public static string StringConcatBadTypes(
                                   List<string> slots,
                                   BadSealed sealedOverride,
                                   DerivedFromBadBase derivedOverride,
                                   BadRecordGetter badGetter,
                                   BadNominalRecord badNominal,
                                   BadRecordField badField,
                                   BadRecordPrint badPrint,
                                   (int, object) badTuple,
                                   KeyValuePair<int, object> badPair)
                               {
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += sealedOverride;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += derivedOverride;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += badGetter;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += badNominal;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += badField;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += badPrint;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += badTuple;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += badPair;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += slots.Count > 1 ? (object)1 : sealedOverride;
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += slots.Count switch { 1 => (object)1, _ => sealedOverride };
                                   if (slots.Count >= 1) {|WD8302:slots[0]|} += (object?)sealedOverride ?? "none";
                                   return "";
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_LegacyAfter014_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class LegacySafe
                           {
                               // F5: guarded ArraySegment[^1] on non-covariant or local exact segment.
                               public static int SegHatGuarded(ArraySegment<int> seg)
                                   => seg.Count >= 1 ? seg[^1] : 0;

                               public static ArraySegment<int> SegHatWriteGuarded(ArraySegment<int> seg)
                               {
                                   if (seg.Count >= 1) seg[^1] = 7;
                                   return seg;
                               }

                               public static ArraySegment<object> SegHatExactLocal()
                               {
                                   var seg = new ArraySegment<object>(new object[2]);
                                   if (seg.Count >= 1) seg[^1] = 1;
                                   return seg;
                               }

                               // F6: supported Vector<T> element types remain silent.
                               public static int VecSupported(Vector<int> a, Vector<int> b, Span<int> dst)
                               {
                                   var sum = Vector.Abs(a + b) - a * 2;
                                   _ = sum.Equals(b);
                                   _ = sum.TryCopyTo(dst);
                                   return Vector.Dot(sum, b) + Vector.Sum(sum) + Vector.ToScalar(sum);
                               }

                               // F3: standalone user-defined conversion outside a store does not invalidate a guard
                               // (including an early return branch and a nested lambda).
                               public readonly struct Err(string message) { public string Message { get; } = message; }
                               public readonly struct Res
                               {
                                   public static implicit operator Res(Err err) => default;
                                   public static implicit operator Res(int value) => default;
                               }
                               public static Res GuardedEarlyReturnConversion(List<int> xs, int i)
                               {
                                   if (i < 0 || i >= xs.Count) return new Err("x");
                                   return xs[i];
                               }
                               public static int IndependentConversionAndLambda(List<int> xs, Err err)
                               {
                                   Func<Err, Res> f = static e => e;
                                   if (xs.Count >= 1)
                                   {
                                       Res converted = err;
                                       _ = (converted, f);
                                       return xs[0];
                                   }
                                   return 0;
                               }

                               // F7: string concatenation and interpolation with proved-safe types stay silent.
                               public sealed class PlainSealed { public int X { get; init; } }
                               public readonly struct PlainStruct { public int X { get; init; } }
                               public readonly record struct SafeRecordStruct(int X, string Y);
                               public sealed record SafeSealedRecord(int X, string Y);
                               public sealed record SafeNominalRecord { public string Name { get; init; } = ""; public int Size { get; private set; } }
                               public sealed class FormattableNoOverride : IFormattable
                               {
                                   public string ToString(string? format, IFormatProvider? provider) => "x";
                               }

                               public static string StringConcatSafe<TEnum>(
                                   List<string> slots,
                                   int n,
                                   char ch,
                                   DayOfWeek day,
                                   TEnum enumVal,
                                   int? opt,
                                   PlainSealed plainSealed,
                                   PlainStruct plainStruct,
                                   SafeRecordStruct recStruct,
                                   SafeSealedRecord recClass,
                                   SafeNominalRecord nominal,
                                   FormattableNoOverride formattable,
                                   System.Text.StringBuilder builder,
                                   Complex complex,
                                   Range range,
                                   Index index,
                                   (int, string) pairTuple,
                                   KeyValuePair<int, string> pairKv,
                                   int[] arr,
                                   Action act)
                                   where TEnum : Enum
                               {
                                   if (slots.Count >= 2)
                                   {
                                       slots[0] += "x";
                                       slots[0] += ch;
                                       slots[0] += n;
                                       slots[0] += day;
                                       slots[0] += enumVal;
                                       slots[0] += opt;
                                       slots[0] += (object?)null;
                                       slots[0] += default(int?);
                                       slots[0] += plainSealed;
                                       slots[0] += plainStruct;
                                       slots[0] += recStruct;
                                       slots[0] += recClass;
                                       slots[0] += nominal;
                                       slots[0] += formattable;
                                       slots[0] += builder;
                                       slots[0] += complex;
                                       slots[0] += range;
                                       slots[0] += index;
                                       slots[0] += pairTuple;
                                       slots[0] += pairKv;
                                       slots[0] += arr;
                                       slots[0] += act;
                                       slots[0] += "a" + n + recStruct;
                                       slots[0] += n > 0 ? (object)n : "none";
                                       slots[0] += n switch { 0 => (object)"none", _ => n };
                                       slots[0] += (object?)opt ?? "none";
                                       slots[0] = $"{n}:{day}:{plainSealed}:{recStruct}:{builder}:{complex}:{range}:{index}";
                                       return slots[1];
                                   }
                                   return "";
                               }

                               // M1: transitive Enum constraint admits no derived array.
                               public static T[] TransitiveEnum<T, U>(T[] slots, T value) where T : U where U : Enum
                               {
                                   if (slots.Length >= 1) slots[0] = value;
                                   return slots;
                               }

                               // M3: default(Nullable<T>) boxes to null reference (arrays, ArraySegment, Array.Fill).
                               public static object?[] BoxedNullableDefault<T>(object?[] slots, ArraySegment<object?> seg, ArraySegment<T> genSeg)
                               {
                                   if (slots.Length >= 1)
                                   {
                                       slots[0] = default(int?);
                                       slots[0] ??= default(Guid?);
                                       (slots[0], _) = (default(DayOfWeek?), 1);
                                   }
                                   if (seg.Count >= 1) seg[0] = default(int?);
                                   if (seg.Count >= 1) seg[^1] = null;
                                   if (seg.Count >= 1) seg[^1] = default(int?);
                                   if (genSeg.Count >= 1) genSeg[0] = default!;
                                   Array.Fill(slots, default(int?));
                                   return slots;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DecimalBounds_Reports()
    {
        // Decimal variables keep exact decimal bounds and strictness instead of rounding to integers
        // (measured 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.DecimalBounds_Measure).
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class DecimalBoundsBad
                           {
                               public static decimal ClampGtNegHalf(decimal d)
                                   => d > -0.5m ? Math.{|WD8302:Clamp|}(1m, 0m, d) : 0m;

                               public static decimal ClampGeNegHalf(decimal d)
                                   => d >= -0.5m ? Math.{|WD8302:Clamp|}(1m, 0m, d) : 0m;

                               public static decimal ClampGtNegOne(decimal d)
                                   => d > -1m ? Math.{|WD8302:Clamp|}(1m, 0m, d) : 0m;

                               public static decimal ClampGtZeroMinOne(decimal d)
                                   => d > 0m ? Math.{|WD8302:Clamp|}(1m, 1m, d) : 0m;

                               public static decimal ClampNegatedLeZero(decimal d)
                               {
                                   if (d <= 0m) return 0m;
                                   return Math.{|WD8302:Clamp|}(1m, 1m, d);
                               }

                               public static decimal ClampOpenUnitInterval(decimal d)
                                   => d > 0m && d < 1m ? Math.{|WD8302:Clamp|}(1m, 2m, d) : 0m;

                               public static decimal ClampEqHalf(decimal d)
                                   => d == 0.5m ? Math.{|WD8302:Clamp|}(1m, 2m, d) : 0m;

                               public static decimal ClampNeZeroUnit(decimal d)
                                   => d != 0m && d > -1m && d < 1m ? Math.{|WD8302:Clamp|}(1m, 2m, d) : 0m;

                               public static decimal ClampForLoopFromNegHalf()
                               {
                                   var sum = 0m;
                                   for (decimal d = -0.5m; d <= 10m; d += 1m)
                                       sum += Math.{|WD8302:Clamp|}(1m, 0m, d);
                                   return sum;
                               }

                               public static decimal DecimalStaticClamp(decimal d)
                                   => d > -0.5m ? decimal.{|WD8302:Clamp|}(1m, 0m, d) : 0m;

                               public static decimal TwoDecimals(decimal a, decimal b)
                                   => a > b ? Math.{|WD8302:Clamp|}(0m, b + 1m, a) : 0m;

                               public static decimal NullableDecimal(decimal? d)
                                   => d > -0.5m ? Math.{|WD8302:Clamp|}(1m, 0m, d.Value) : 0m;

                               public static decimal MixedIntAndDecimal(int i, decimal d)
                                   => i < d ? Math.{|WD8302:Clamp|}(0m, i + 1m, d) : 0m;

                               public static decimal DecimalDoesNotTightenLikeInt(decimal x, decimal d)
                                   => d == 0.5m && x >= d ? Math.{|WD8302:Clamp|}(0m, d + 0.5m, x) : 0m;

                               public static byte ToByteBelowMin(decimal d)
                                   => d >= -0.6m && d < 255.5m ? Convert.{|WD8302:ToByte|}(d) : (byte)0;

                               public static byte ToByteAtUpperHalf(decimal d)
                                   => d >= -0.5m && d <= 255.5m ? Convert.{|WD8302:ToByte|}(d) : (byte)0;

                               public static byte ToByteAboveUpper(decimal d)
                                   => d >= -0.5m && d <= 255.9m ? Convert.{|WD8302:ToByte|}(d) : (byte)0;

                               public static decimal PrecisionLossReports(decimal d)
                               {
                                   // Adding 1e12m and 1e-24m loses precision in 96-bit decimal; stay conservative.
                                   if (d - 1000000000000m > 0.000000000000000000000001m)
                                       return Math.{|WD8302:Clamp|}(0m, 1000000000000m, d);
                                   return 0m;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_DecimalBounds_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class DecimalBoundsSafe
                           {
                               public static decimal ClampGeZero(decimal d)
                                   => d >= 0m ? Math.Clamp(1m, 0m, d) : 0m;

                               public static decimal ClampGtZero(decimal d)
                                   => d > 0m ? Math.Clamp(1m, 0m, d) : 0m;

                               public static decimal ClampGeHalf(decimal d)
                                   => d >= 0.5m ? Math.Clamp(1m, 0m, d) : 0m;

                               public static decimal ClampGtHalf(decimal d)
                                   => d > 0.5m ? Math.Clamp(1m, 0.5m, d) : 0m;

                               public static decimal ClampEqHalf(decimal d)
                                   => d == 0.5m ? Math.Clamp(0m, 0.25m, d) : 0m;

                               public static decimal ClampNegatedLtZero(decimal d)
                               {
                                   if (d < 0m) return 0m;
                                   return Math.Clamp(1m, 0m, d);
                               }

                               public static decimal ClampNegatedLeHalf(decimal d)
                               {
                                   if (d <= 0.5m) return 0m;
                                   return Math.Clamp(1m, 0.5m, d);
                               }

                               public static decimal ClampForLoopFromHalf()
                               {
                                   var sum = 0m;
                                   for (decimal d = 0.5m; d <= 10m; d += 0.25m)
                                       sum += Math.Clamp(1m, 0m, d);
                                   return sum;
                               }

                               public static decimal TwoDecimals(decimal a, decimal b)
                                   => a >= b + 0.5m ? Math.Clamp(0m, b, a) : 0m;

                               public static int IntStillTightensWithFractional(int i)
                                   => i > -0.5m ? Math.Clamp(1, 0, i) : 0;

                               public static int IntStillTightensStrict(int i)
                                   => i > 0 ? Math.Clamp(1, 1, i) : 0;

                               public static decimal MixedIntTightensThroughDecimal(int i, decimal d)
                                   => d == 0.5m && i >= d ? Math.Clamp(0m, d + 0.5m, i) : 0m;

                               public static decimal TinyPositiveDivisor(decimal d)
                                   => d > 0.0000000000000000000000000001m ? 1m / d : 0m;

                               public static byte ToByteExact(decimal d)
                                   => d >= -0.5m && d < 255.5m ? Convert.ToByte(d) : (byte)0;

                               public static byte ToByteWhole(decimal d)
                                   => d >= 0m && d <= 255m ? Convert.ToByte(d) : (byte)0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_VectorSignal6Members_Reports()
    {
        // Generic Vector / Vector<T> members discovered by candidate signal 6 throw NotSupportedException for
        // unsupported element types; CreateHarmonicSequence also throws DivideByZeroException for integral types
        // (measured 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.VectorSignal6Candidates_Measure).
        return VerifyAsync("""
                           using System;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class VectorReports
                           {
                               public static Vector<decimal> LaneOps(Vector<decimal> a, Vector<decimal> b)
                               {
                                   var c = Vector.{|WD8302:Add|}(a, b);
                                   c = Vector.{|WD8302:AddSaturate|}(c, b);
                                   c = Vector.{|WD8302:ConditionalSelect|}(a, b, c);
                                   c = Vector.{|WD8302:CopySign|}(c, a);
                                   c = Vector.{|WD8302:MaxMagnitude|}(c, b);
                                   c = Vector.{|WD8302:Multiply|}(c, 2m);
                                   c = Vector.{|WD8302:Multiply|}(2m, c);
                                   c = Vector.{|WD8302:Reverse|}(c);
                                   c = Vector.{|WD8302:SquareRoot|}(c);
                                   c = Vector.{|WD8302:ZipLower|}(c, a);
                                   return Vector.{|WD8302:Xor|}(c, b);
                               }

                               public static int Queries(Vector<char> a, Vector<char> b)
                                   => Vector.{|WD8302:IndexOf|}(a, 'x') + (Vector.{|WD8302:EqualsAny|}(a, b) ? 1 : 0);

                               public static Vector<T> Unconstrained<T>(Vector<T> a, Vector<T> b)
                                   => Vector.{|WD8302:Subtract|}(a, b);

                               public static Vector<decimal> Shifts(Vector<decimal> a)
                               {
                                   var b = a {|WD8302:<<|} 1;
                                   b = b {|WD8302:>>|} 1;
                                   return b {|WD8302:>>>|} 1;
                               }

                               public static Vector<decimal> Sequences()
                               {
                                   _ = Vector.{|WD8302:CreateSequence|}(1m, 1m);
                                   _ = Vector.{|WD8302:CreateAlternatingSequence|}(1m, 2m);
                                   _ = Vector.{|WD8302:CreateGeometricSequence|}(1m, 2m);
                                   return Vector.{|WD8302:CreateHarmonicSequence|}(1m, 1m);
                               }

                               public static Vector<int> HarmonicInt() => Vector.{|WD8302:CreateHarmonicSequence|}(1, -1);

                               public static Vector<byte> HarmonicByte() => Vector.{|WD8302:CreateHarmonicSequence|}((byte)255, (byte)1);

                               public static Vector<Half> ExtensionConstantsHalf()
                               {
                                   _ = Vector<Half>.{|WD8302:E|};
                                   _ = Vector<Half>.{|WD8302:Epsilon|};
                                   _ = Vector<Half>.{|WD8302:NaN|};
                                   _ = Vector<Half>.{|WD8302:NegativeInfinity|};
                                   _ = Vector<Half>.{|WD8302:NegativeZero|};
                                   return Vector<Half>.{|WD8302:PositiveInfinity|};
                               }

                               public static Vector<decimal> ExtensionConstantsDecimal()
                               {
                                   _ = Vector<decimal>.{|WD8302:Pi|};
                                   _ = Vector<decimal>.{|WD8302:Tau|};
                                   _ = Vector<decimal>.{|WD8302:NegativeOne|};
                                   return Vector<decimal>.{|WD8302:SignSequence|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_VectorSignal6Members_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class VectorSafe
                           {
                               public static bool CheckSupported()
                                   => Vector<decimal>.IsSupported || Vector<Half>.IsSupported || Vector<int>.IsSupported;

                               public static Vector<int> IntLaneAndShift(Vector<int> a, Vector<int> b)
                               {
                                   var c = Vector.Add(a, b);
                                   c = Vector.AddSaturate(c, b);
                                   c = Vector.ConditionalSelect(a, b, c);
                                   c = Vector.Multiply(c, 2);
                                   c = Vector.Multiply(2, c);
                                   c = Vector.Reverse(c);
                                   c = Vector.SquareRoot(c);
                                   c = Vector.ZipLower(c, a);
                                   c = Vector.Xor(c, b);
                                   c = (c << 1) >> 1;
                                   return c >>> 1;
                               }

                               public static int Queries(Vector<int> a, Vector<int> b)
                                   => Vector.IndexOf(a, 1) + (Vector.EqualsAny(a, b) ? 1 : 0);

                               public static Vector<int> IntSequences()
                               {
                                   _ = Vector.CreateSequence(1, 2);
                                   _ = Vector.CreateAlternatingSequence(1, -1);
                                   return Vector.CreateGeometricSequence(1, 2);
                               }

                               public static Vector<float> FloatHarmonicAndConstants(Vector<float> a)
                               {
                                   _ = Vector.CreateHarmonicSequence(0f, 0f);
                                   _ = Vector.CreateHarmonicSequence(0d, 0d);
                                   _ = Vector<float>.E;
                                   _ = Vector<float>.Epsilon;
                                   _ = Vector<float>.NaN;
                                   _ = Vector<float>.NegativeInfinity;
                                   _ = Vector<float>.NegativeZero;
                                   _ = Vector<float>.Pi;
                                   _ = Vector<float>.PositiveInfinity;
                                   _ = Vector<float>.Tau;
                                   _ = Vector<int>.NegativeOne;
                                   _ = Vector<int>.SignSequence;
                                   return a << 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_BoundaryFindings_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class BoundaryFindingsBad
                           {
                               // DateTimeOffset.FromFileTime throws at 2650467743999999999 in any positive-UTC-offset zone.
                               public static DateTimeOffset FileTime()
                                   => DateTimeOffset.{|WD8302:FromFileTime|}(2650467743999999999L);

                               // TimeSpan.Divide(double.NaN) and ts / double.NaN throw ArgumentException even though NaN != 0.
                               public static TimeSpan DivideByNaN(TimeSpan ts) => ts.{|WD8302:Divide|}(double.NaN);

                               public static TimeSpan OperatorDivideByNaN(TimeSpan ts) => ts {|WD8302:/|} double.NaN;

                               public static TimeSpan DivideByZero(TimeSpan ts) => ts.{|WD8302:Divide|}(0.0);

                               // Uri.HexUnescape: loop with guard outside, second sequential call, and nested mutator still report.
                               public static char HexUnescapeLoop(string pattern, int index, bool repeat)
                               {
                                   char last = '\0';
                                   if (index >= 0 && index < pattern.Length)
                                       while (repeat)
                                           last = Uri.{|WD8302:HexUnescape|}(pattern, ref index);
                                   return last;
                               }

                               public static char HexUnescapeTwice(string pattern, int index)
                               {
                                   if (index >= 0 && index < pattern.Length)
                                   {
                                       _ = Uri.HexUnescape(pattern, ref index);
                                       return Uri.{|WD8302:HexUnescape|}(pattern, ref index);
                                   }
                                   return '\0';
                               }

                               public static char HexUnescapeUnguarded(string pattern, int index)
                                   => Uri.{|WD8302:HexUnescape|}(pattern, ref index);
                           }

                           [Ward.FunctionalCore]
                           public sealed class BadEncoding : Encoding
                           {
                               public BadEncoding() : {|WD8302:base|}(-1) { }
                               public BadEncoding(int codePage) : {|WD8302:base|}(codePage) { }
                               public override int GetByteCount(char[] chars, int index, int count) => count;
                               public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => 0;
                               public override int GetCharCount(byte[] bytes, int index, int count) => count;
                               public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => 0;
                               public override int GetMaxByteCount(int charCount) => charCount;
                               public override int GetMaxCharCount(int byteCount) => byteCount;
                           }

                           [Ward.FunctionalCore]
                           public sealed class BadPrimaryEncoding(int codePage) : {|WD8302:Encoding|}(codePage)
                           {
                               public override int GetByteCount(char[] chars, int index, int count) => count;
                               public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => 0;
                               public override int GetCharCount(byte[] bytes, int index, int count) => count;
                               public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => 0;
                               public override int GetMaxByteCount(int charCount) => charCount;
                               public override int GetMaxCharCount(int byteCount) => byteCount;
                           }

                           [Ward.FunctionalCore]
                           public sealed class BadKeyed : KeyedCollection<int, int>
                           {
                               public BadKeyed() : {|WD8302:base|}(EqualityComparer<int>.Default, -2) { }
                               protected override int GetKeyForItem(int item) => item;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8302_BoundaryFindings_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class BoundaryFindingsSafe
                           {
                               public static DateTime FileTimeUtc()
                                   => DateTime.FromFileTimeUtc(2650467743999999999L);

                               public static TimeSpan DividePositive(TimeSpan ts) => ts.Divide(2.0);

                               public static TimeSpan OperatorDivideNegative(TimeSpan ts) => ts / -2.0;

                               public static char HexUnescapeGuarded(string pattern, int index)
                                   => index >= 0 && index < pattern.Length ? Uri.HexUnescape(pattern, ref index) : '\0';
                           }

                           [Ward.FunctionalCore]
                           public sealed class GoodEncoding : Encoding
                           {
                               public GoodEncoding() : base(0) { }
                               public override int GetByteCount(char[] chars, int index, int count) => count;
                               public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => 0;
                               public override int GetCharCount(byte[] bytes, int index, int count) => count;
                               public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => 0;
                               public override int GetMaxByteCount(int charCount) => charCount;
                               public override int GetMaxCharCount(int byteCount) => byteCount;
                           }

                           [Ward.FunctionalCore]
                           public sealed class GoodPrimaryEncoding() : Encoding(0)
                           {
                               public override int GetByteCount(char[] chars, int index, int count) => count;
                               public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => 0;
                               public override int GetCharCount(byte[] bytes, int index, int count) => count;
                               public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => 0;
                               public override int GetMaxByteCount(int charCount) => charCount;
                               public override int GetMaxCharCount(int byteCount) => byteCount;
                           }

                           [Ward.FunctionalCore]
                           public sealed class GoodKeyed : KeyedCollection<int, int>
                           {
                               public GoodKeyed() : base(EqualityComparer<int>.Default, -1) { }
                               protected override int GetKeyForItem(int item) => item;
                           }
                           """);
    }

    private Task VerifyAsync(string source, params DiagnosticResult[] expected)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8302", source, testContext.CancellationToken, expected);
    }
}
