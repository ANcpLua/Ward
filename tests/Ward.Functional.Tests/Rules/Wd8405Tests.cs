using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8405Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8405_MethodReturnsFlagTuple_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Finder
                           {
                               public static {|WD8405:(bool Found, string Name)|} Find(ImmutableArray<string> names, string wanted)
                                   => names.Contains(wanted) ? (true, wanted) : (false, "");

                               public static {|WD8405:(int Value, bool Valid)|} Positive(int value) => (value, value > 0);

                               public static {|WD8405:(bool, int, int)|} Divide(int total, int parts)
                                   => parts > 0 ? (true, total / parts, total % parts) : (false, 0, total);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_LocalFunctionAndLambdaReturnFlagTuple_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Parser
                           {
                               public static int Sum(int a, int b)
                               {
                                   {|WD8405:(bool Ok, int Value)|} Checked(int x) => (x >= 0, x);
                                   var positive = {|WD8405:(bool, int)|} (int x) => (x > 0, x);
                                   return Checked(a).Value + positive(b).Item2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_PropertyIndexerAndPositionalProperty_Report()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Lookup({|WD8405:(bool Found, int Value)|} Result, ImmutableArray<int> Values)
                           {
                               public {|WD8405:(bool Found, int Value)|} First => Values.IsEmpty ? (false, 0) : (true, Values[0]);

                               public {|WD8405:(bool Found, int Value)|} this[int index]
                                   => index >= 0 && index < Values.Length ? (true, Values[index]) : (false, 0);
                           }

                           [Ward.FunctionalCore]
                           public readonly record struct Probe({|WD8405:(bool, string)|} State);
                           """);
    }

    [TestMethod]
    public Task WD8405_OperatorConversionAndDelegate_Report()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Amount(int Cents)
                           {
                               public static {|WD8405:(bool Ok, Amount Sum)|} operator +(Amount left, int right)
                                   => right >= 0 ? (true, new Amount(left.Cents + right)) : (false, left);

                               public static implicit operator {|WD8405:(bool Positive, int Cents)|}(Amount amount)
                                   => (amount.Cents > 0, amount.Cents);
                           }

                           [Ward.FunctionalCore]
                           public delegate {|WD8405:(bool Found, string Name)|} Finder(string key);
                           """);
    }

    [TestMethod]
    public Task WD8405_TypeArgumentArrayNullableAndRefResult_Report()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Checks(ImmutableArray<int> values)
                           {
                               private readonly (bool, int)[] _slots = [(true, 1)];

                               public IEnumerable<{|WD8405:(bool Positive, int Value)|}> Signs()
                                   => values.Select(static value => (value > 0, value));

                               public ImmutableDictionary<string, {|WD8405:(bool, int)|}> Index()
                                   => ImmutableDictionary<string, (bool, int)>.Empty;

                               public {|WD8405:(bool, int)|}[] Slots() => [.. _slots];

                               public {|WD8405:(bool, int)|}? Maybe() => _slots.Length > 0 ? _slots[0] : (true, 0);

                               public ref readonly {|WD8405:(bool, int)|} Slot() => ref _slots[0];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_NestedTuples_ReportEachFlagTuple()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pairs
                           {
                               public static {|WD8405:(bool Found, (int Low, int High) Range)|} Outer() => (true, (1, 2));

                               public static ({|WD8405:(bool, int)|} Left, string Right) Inner() => ((true, 1), "a");

                               public static {|WD8405:(bool, {|WD8405:(bool, int)|})|} Both() => (true, (false, 1));
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_ValueTupleNameAndAlias_Report()
    {
        return VerifyAsync("""
                           using Found = (bool Found, string Name);

                           [Ward.FunctionalCore]
                           public static class Names
                           {
                               public static {|WD8405:System.ValueTuple<bool, int>|} Written() => (true, 1);

                               public static {|WD8405:global::System.ValueTuple<bool, string>|} Global() => (true, "a");

                               public static {|WD8405:Found|} Aliased() => (true, "a");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_InterfaceMemberAndImplementation_Report()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public interface IProbe
                           {
                               {|WD8405:(bool, int)|} Probe();
                           }

                           [Ward.FunctionalCore]
                           public sealed class Probe : IProbe
                           {
                               {|WD8405:(bool, int)|} IProbe.Probe() => (true, 1);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_OnlyBoolElements_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Flags
                           {
                               public static (bool Bold, bool Italic) Style(int code) => ((code & 1) != 0, (code & 2) != 0);

                               public static (bool, bool, bool) Three() => (true, false, true);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_TupleWithoutBoolAndUnionResult_NoReport()
    {
        return VerifyAsync("""
                           public sealed record Some(int Value);
                           public sealed record None;
                           public union Found(Some, None);

                           [Ward.FunctionalCore]
                           public static class Finder
                           {
                               public static (int Low, int High) Range() => (1, 2);

                               public static Found Find(int key) => key > 0 ? new Some(key) : new None();

                               public static bool Has(int key) => key > 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_FlagTupleOutsideResultType_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Holder((bool, int) seed)
                           {
                               private readonly (bool Ready, int Value) _state = seed;

                               public int Count(ImmutableArray<(bool Keep, int Value)> items, Func<(bool, int), int> weigh)
                               {
                                   var kept = items.Where(static item => item.Keep).ToImmutableArray();
                                   (bool, int) first = kept.IsEmpty ? (false, 0) : kept[0];
                                   var paired = items.Select(static item => (item.Keep, item.Value));
                                   return kept.Length + first.Item2 + _state.Value + weigh(first) + paired.Count();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_NullableBoolAndReferenceTuple_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Boundaries
                           {
                               public static (bool? Found, int Value) Nullable(int value) => (value > 0, value);

                               public static Tuple<bool, int> Reference(int value) => Tuple.Create(value > 0, value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8405_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static (bool Found, string Name) Find(string key) => (key.Length > 0, key);
                           }

                           public record ShellRecord((bool, int) State);
                           """);
    }

    [TestMethod]
    public Task WD8405_OptionFromReferencedAssembly_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferenceAssemblyAsync("WD8405", """
            using System.Collections.Immutable;
            using Ward;

            [Ward.FunctionalCore]
            public static class Names
            {
                public static Option<string> Find(ImmutableArray<string> names, string wanted)
                    => names.Contains(wanted) ? new Some<string>(wanted) : new None();

                public static {|WD8405:(bool Found, string Name)|} Flag(ImmutableArray<string> names, string wanted)
                    => names.Contains(wanted) ? (true, wanted) : (false, "");
            }
            """, PackageSources.WardTypesWithDefine, testContext.CancellationToken);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8405", source, testContext.CancellationToken);
    }
}
