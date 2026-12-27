using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8304Tests(TestContext testContext)
{
    private const string Order = """

                                 [Ward.FunctionalCore]
                                 public sealed record Order(string Id, System.Collections.Immutable.ImmutableArray<decimal> Lines);
                                 """;

    [TestMethod]
    public Task WD8304_DefaultLiteral_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Orders
                           {
                               public static Order Empty() => new Order("none", {|WD8304:default|});
                               public static ImmutableArray<int> Returned() => {|WD8304:default|};

                               public static int Local()
                               {
                                   ImmutableArray<int> values = {|WD8304:default|};
                                   return values.IsDefault ? 0 : values.Length;
                               }
                           }
                           """ + Order);
    }

    [TestMethod]
    public Task WD8304_DefaultOfType_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Orders
                           {
                               public static Order Empty() => new Order("none", {|WD8304:default(ImmutableArray<decimal>)|});
                               public static ImmutableArray<string> Names() => {|WD8304:default(ImmutableArray<string>)|};
                           }
                           """ + Order);
    }

    [TestMethod]
    public Task WD8304_ParameterlessConstructor_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Orders
                           {
                               public static Order Empty() => new Order("none", {|WD8304:new ImmutableArray<decimal>()|});
                               public static ImmutableArray<int> Qualified() => {|WD8304:new System.Collections.Immutable.ImmutableArray<int>()|};
                           }
                           """ + Order);
    }

    [TestMethod]
    public Task WD8304_TargetTypedNew_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Orders
                           {
                               public static Order Empty() => new Order("none", {|WD8304:new()|});

                               public static int Local()
                               {
                                   ImmutableArray<int> values = {|WD8304:new()|};
                                   return values.IsDefaultOrEmpty ? 0 : 1;
                               }
                           }
                           """ + Order);
    }

    [TestMethod]
    public Task WD8304_ParameterDefaultValue_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Orders
                           {
                               public static Order Make(ImmutableArray<decimal> lines = {|WD8304:default|}) => new Order("none", lines);
                               public static int Count(ImmutableArray<int> values = {|WD8304:default(ImmutableArray<int>)|}) => values.IsDefault ? 0 : values.Length;
                               public static int Size(ImmutableArray<int> values = {|WD8304:new()|}) => values.IsDefault ? 0 : values.Length;

                               public static Order Called() => Make();
                           }
                           """ + Order);
    }

    [TestMethod]
    public Task WD8304_FieldPropertySwitchAndComparison_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed class Basket
                           {
                               private readonly ImmutableArray<int> counts = {|WD8304:default|};
                               public ImmutableArray<string> Names { get; } = {|WD8304:default|};

                               public ImmutableArray<int> Pick(int kind) => kind switch
                               {
                                   1 => counts,
                                   _ => {|WD8304:default|}
                               };

                               public bool Missing() => counts == {|WD8304:default|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8304_CoreRecordFromReferencedAssembly_Reports()
    {
        const string library = """
                               [Ward.FunctionalCore]
                               public sealed record Order(string Id, System.Collections.Immutable.ImmutableArray<decimal> Lines);
                               """;
        return WardFunctionalTestHost.VerifyRuleWithReferenceAssemblyAsync("WD8304", """
                                                                                 [Ward.FunctionalCore]
                                                                                 public static class Orders
                                                                                 {
                                                                                     public static Order Empty() => new Order("none", {|WD8304:default|});
                                                                                 }
                                                                                 """, library, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8304_EmptyArraysAndTests_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Orders
                           {
                               public static Order Empty() => new Order("none", []);
                               public static Order Named() => new Order("none", ImmutableArray<decimal>.Empty);
                               public static ImmutableArray<int> Created() => ImmutableArray.Create<int>();
                               public static ImmutableArray<int> Filled() => ImmutableArray.Create(1, 2);
                               public static ImmutableArray<int> FromShell(ImmutableArray<int> values) => values.IsDefault ? [] : values;
                               public static bool Nothing(ImmutableArray<int> values) => values.IsDefaultOrEmpty;
                           }
                           """ + Order);
    }

    [TestMethod]
    public Task WD8304_OtherDefaults_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Others
                           {
                               public static int Optional()
                               {
                                   ImmutableArray<int>? values = default;
                                   return values is { } present ? present.Length : 0;
                               }

                               public static bool Absent() => default(ImmutableArray<int>?) is null;
                               public static T Generic<T>() where T : struct => default;
                               public static int Number() => default(int);
                               public static ImmutableArray<int>[] Slots() => new ImmutableArray<int>[3];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8304_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           public static class Shell
                           {
                               public static ImmutableArray<int> Missing(ImmutableArray<int> values = default) => default;
                               public static ImmutableArray<int> Built() => new();
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8304", source, testContext.CancellationToken);
    }
}
