using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Ward.Functional;
using Ward.Functional.Tests.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests;

/// <summary>
///     <c>contentFiles/WardTypes.cs</c>: the package's <c>Ward.Option&lt;T&gt;</c> and <c>Ward.Result&lt;T, TError&gt;</c>
///     (docs/PACKAGE.md).
/// </summary>
[TestClass]
public sealed class PackageSourceTests(TestContext testContext)
{
    private static readonly string[] TypeNames =
        [
            "Ward.Some`1", "Ward.None", "Ward.Option`1",
            "Ward.Ok`1", "Ward.Error`1", "Ward.Result`2",
            "Ward.EquatableArray", "Ward.EquatableArray`1"
        ];

    [TestMethod]
    public void WardTypes_DeclaresPublicCoreUnions()
    {
        var compilation = TestCompilation.Create(PackageSources.WardTypesWithDefine);

        foreach (var name in TypeNames)
        {
            var type = compilation.GetNamedType(name);
            Assert.AreEqual(Accessibility.Public, type.DeclaredAccessibility, name);
            Assert.IsTrue(CoreScope.IsInCore(type), name);
        }

        Assert.AreEqual("Ward.Some<T>, Ward.None", CaseNames(compilation.GetNamedType("Ward.Option`1")));
        Assert.AreEqual("Ward.Ok<T>, Ward.Error<TError>", CaseNames(compilation.GetNamedType("Ward.Result`2")));
        Assert.IsEmpty(compilation.GetNamedType("Ward.Option`1").GetMembers("HasValue"));
    }

    [TestMethod]
    public void WardTypes_Combinators_PreserveValuesAndShortCircuit()
    {
        var compilation = TestCompilation.Create([
            PackageSources.WardTypesWithDefine,
            """
            using System;
            using System.Collections.Immutable;
            using System.Linq;
            using System.Text.Json;
            using Ward;

            public sealed record IntHolder(Option<int> Value);
            public sealed record TextHolder(Option<string> Value);
            public sealed record Bag(string Name, EquatableArray<string> Tags, EquatableArray<int>? Optional = null);
            public sealed record ImmutableBag(string Name, ImmutableArray<string> Tags, ImmutableArray<int>? Optional = null);

            public static class Probe
            {
                public static string Run()
                {
                    Option<int> some = new Some<int>(21);
                    Option<int> none = new None();
                    Option<int> def = default;
                    if (!some.IsSome || none.IsSome || def.IsSome) return "IsSome";
                    if (some.Or(0) != 21 || none.Or(99) != 99 || def.Or(99) != 99) return "Or";
                    if (some.Map(static x => x * 2).Or(0) != 42) return "Option.Map(Some)";
                    if (none.Map<int>(static _ => throw new InvalidOperationException("Option.Map ran on None")).IsSome) return "Option.Map(None)";
                    if (def.Map<int>(static _ => throw new InvalidOperationException("Option.Map ran on default")).IsSome) return "Option.Map(default)";
                    if (some.Bind<int>(static x => new Some<int>(x + 1)).Or(0) != 22) return "Option.Bind(Some->Some)";
                    if (some.Bind<int>(static _ => new None()).IsSome) return "Option.Bind(Some->None)";
                    if (none.Bind<int>(static _ => throw new InvalidOperationException("Option.Bind ran on None")).IsSome) return "Option.Bind(None)";
                    if (def.Bind<int>(static _ => throw new InvalidOperationException("Option.Bind ran on default")).IsSome) return "Option.Bind(default)";
                    if (some.OkOr("missing") is not Ok<int> { Value: 21 }) return "Option.OkOr(Some)";
                    if (none.OkOr("missing") is not Error<string> { Reason: "missing" }) return "Option.OkOr(None)";
                    if (def.OkOr("missing") is not Error<string> { Reason: "missing" }) return "Option.OkOr(default)";
                    if ((def switch { Some<int> => "some", None => "none" }) != "none") return "Option.switch(default)";
                    if (def is null) return "Option.isNull(default)";
                    if (def.Value is not None) return "Option.Value(default)";

                    // Record equality: Some(21) == Some(21), None == default, value semantics for reference payloads.
                    if (new IntHolder(new Some<int>(21)) != new IntHolder(new Some<int>(21))) return "RecordEq(Some==Some)";
                    if (new IntHolder(new Some<int>(21)) == new IntHolder(new Some<int>(22))) return "RecordEq(Some!=Some)";
                    if (new IntHolder(new Some<int>(0)) == new IntHolder(new None())) return "RecordEq(Some(0)!=None)";
                    if (new IntHolder(new None()) != new IntHolder(default)) return "RecordEq(None==default)";
                    if (new TextHolder(new Some<string>("abc")) != new TextHolder(new Some<string>(new string(['a', 'b', 'c'])))) return "RecordEq(TextSome)";
                    if (new TextHolder(new None()) != new TextHolder(default)) return "RecordEq(TextNone==default)";
                    Option<string> nullSome = default(Some<string>);
                    Option<string> explicitNone = new None();
                    if (nullSome.IsSome || !nullSome.Equals(explicitNone) || nullSome.GetHashCode() != explicitNone.GetHashCode()) return "Option.DefaultSomeEqualsNone";
                    if (new TextHolder(default(Some<string>)) != new TextHolder(new None())) return "RecordEq(DefaultSome==None)";

                    Result<int, string> ok = new Ok<int>(10);
                    Result<int, string> err = new Error<string>("boom");
                    if (ok.Map(static x => x * 3) is not Ok<int> { Value: 30 }) return "Result.Map(Ok)";
                    if (err.Map<int>(static _ => throw new InvalidOperationException("Result.Map ran on Error")) is not Error<string> { Reason: "boom" }) return "Result.Map(Error)";
                    if (ok.Bind<int>(static x => new Ok<int>(x + 5)) is not Ok<int> { Value: 15 }) return "Result.Bind(Ok->Ok)";
                    if (ok.Bind<int>(static _ => new Error<string>("inner")) is not Error<string> { Reason: "inner" }) return "Result.Bind(Ok->Error)";
                    if (err.Bind<int>(static _ => throw new InvalidOperationException("Result.Bind ran on Error")) is not Error<string> { Reason: "boom" }) return "Result.Bind(Error)";

                    // EquatableArray<T>: default == Empty == [], value equality, collection expression spread, pure hash, STJ JSON parity.
                    EquatableArray<string> defArr = default;
                    EquatableArray<string> emptyArr = [];
                    EquatableArray<string> fromDefaultImm = new(default);
                    if (!defArr.IsEmpty || defArr.Length != 0 || defArr.Count != 0) return "EqArr.DefaultEmpty";
                    if (defArr != EquatableArray<string>.Empty || defArr != emptyArr || defArr != fromDefaultImm) return "EqArr.DefaultEq";
                    if (defArr.GetHashCode() != emptyArr.GetHashCode()) return "EqArr.DefaultHash";

                    var source = new[] { "alpha", "beta" };
                    EquatableArray<string> a = [.. source];
                    EquatableArray<string> b = [new string(['a', 'l', 'p', 'h', 'a']), "beta"];
                    EquatableArray<string> c = ["beta", "alpha"];
                    EquatableArray<string> fromImm = ImmutableArray.Create("alpha", "beta");
                    if (a != b || a != fromImm || a == c) return "EqArr.ValueEq";
                    if (!a.Equals((object)b) || a.Equals((object)c) || a.Equals("wrong")) return "EqArr.ObjEq";
                    if (a.GetHashCode() != b.GetHashCode()) return "EqArr.HashEq";
                    if (a.AsSpan().Length != 2 || a.AsImmutableArray().Length != 2 || a.Count() != 2) return "EqArr.Views";
                    if (new Bag("x", a) != new Bag("x", b)) return "EqArr.RecordEq";
                    if (new Bag("x", default) != new Bag("x", [])) return "EqArr.RecordDefaultEq";
                    if (new Bag("x", a) == new Bag("x", c)) return "EqArr.RecordNeq";

                    var jEq = JsonSerializer.Serialize(new Bag("x", a, [1, 2]));
                    var jImm = JsonSerializer.Serialize(new ImmutableBag("x", ["alpha", "beta"], [1, 2]));
                    if (jEq != jImm) return "EqArr.JsonParity:" + jEq + "!=" + jImm;
                    var jDefEq = JsonSerializer.Serialize(new Bag("x", default));
                    var jDefImm = JsonSerializer.Serialize(new ImmutableBag("x", []));
                    if (jDefEq != jDefImm) return "EqArr.JsonDefaultParity:" + jDefEq + "!=" + jDefImm;

                    return "ok";
                }
            }
            """
        ], "WardTypesRuntime");

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream, cancellationToken: testContext.CancellationToken);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        stream.Position = 0;

        var context = new AssemblyLoadContext("WardTypesRuntime", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            var probe = assembly.GetType("Probe", throwOnError: true);
            Assert.IsNotNull(probe);
            var run = probe.GetMethod("Run");
            Assert.IsNotNull(run);
            Assert.AreEqual("ok", run.Invoke(null, null));
        }
        finally
        {
            context.Unload();
        }
    }

    [TestMethod]
    public Task WardTypes_DeclarationsAndUsesInOneProject_NoReport()
    {
        return WardFunctionalTestHost.VerifyAllAsync(PackageSources.WardTypesAnalyzed + """

            namespace Uses
            {
                using System.Collections.Immutable;
                using System.Globalization;
                using System.Linq;
                using Ward;

                [Ward.FunctionalCore]
                public static class Orders
                {
                    public static Option<decimal> First(ImmutableArray<decimal> lines)
                        => lines is [var first, ..] ? new Some<decimal>(first) : new None();

                    public static Result<int, string> Divide(int a, int d)
                        => d != 0 ? new Ok<int>(a / d) : new Error<string>("divisor is zero");

                    public static string Show(Option<decimal> option) => option switch
                    {
                        Some<decimal> some => some.Value.ToString(CultureInfo.InvariantCulture),
                        None => "none",
                    };

                    public static Result<int, string> Twice(Result<int, string> result) =>
                        result.Map(static value => value * 2);

                    public static Result<int, string> DivideThenDouble(int a, int d) =>
                        Divide(a, d).Bind(static value => Divide(value * 2, 1));

                    public static Option<decimal> Positive(decimal line) =>
                        line > 0 ? new Some<decimal>(line) : new None();

                    public static string FirstLabel(ImmutableArray<decimal> lines) =>
                        First(lines)
                            .Bind(Positive)
                            .Map(static line => line.ToString(CultureInfo.InvariantCulture))
                            .Or("none");

                    public static bool HasFirst(ImmutableArray<decimal> lines) => First(lines).IsSome;

                    public static Result<decimal, string> RequireFirst(ImmutableArray<decimal> lines) =>
                        First(lines).OkOr("no lines");

                    public static EquatableArray<decimal> KeepPositive(EquatableArray<decimal> lines) =>
                        [.. lines.AsImmutableArray().Where(static line => line > 0)];

                    public static EquatableArray<decimal> EmptyLines() => default;
                }
            }
            """, testContext.CancellationToken);
    }

    /// <summary>
    ///     The two-project consumer of the Playground in one test: a domain library that defines <c>WARD_TYPES</c>
    ///     returns <c>Option&lt;T&gt;</c> from a core method, and a consumer without the define matches on it.
    /// </summary>
    [TestMethod]
    public Task WardTypes_FromReferencedDomainProject_NoReport()
    {
        return WardFunctionalTestHost.VerifyAllWithReferenceAssemblyAsync("""
            using System.Collections.Immutable;
            using Domain;
            using Ward;

            public static class Greeter
            {
                public static string Greet(ImmutableArray<string> names, string wanted) => Names.Find(names, wanted) switch
                {
                    Some<string> found => "Hello, " + found.Value,
                    None => "Nobody by that name",
                };
            }

            [Ward.FunctionalCore]
            public static class Lengths
            {
                public static Result<int, string> Of(Option<string> name) =>
                    name.Map(static found => found.Length).OkOr("no name");

                public static Result<int, string> Doubled(Option<string> name) =>
                    Of(name).Bind<int>(static length => length > 0
                        ? new Ok<int>(length * 2)
                        : new Error<string>("empty"));

                public static string Label(Option<string> name) =>
                    name.IsSome ? name.Or("none") : "none";

                public static EquatableArray<string> Copy(EquatableArray<string> names) => [.. names];
            }
            """, PackageSources.WardTypesWithDefine + """

            namespace Domain
            {
                using System.Collections.Immutable;
                using Ward;

                [Ward.FunctionalCore]
                public static class Names
                {
                    public static Option<string> Find(ImmutableArray<string> names, string wanted)
                        => names.Contains(wanted) ? new Some<string>(wanted) : new None();
                }
            }
            """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WardTypes_AutoGeneratedHeader_NoFp0901Report()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [("WardTypes.cs", PackageSources.WardTypesWithDefine)],
            null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WardTypes_AnotherFileInWardNamespaceWithHeader_Wd8901Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("WardTypes.cs", PackageSources.WardTypesWithDefine),
                ("Extra.cs", """
                             {|WD8901:// <auto-generated/>|}
                             namespace Ward
                             {
                                 [Ward.FunctionalCore]
                                 public readonly record struct Extra(int Value);
                             }
                             """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WardTypes_WithSeventhTypeAndHeader_Fp0901Reports()
    {
        var withSeventh = PackageSources.WardTypesWithDefine.Replace(
            "// <auto-generated>",
            "{|WD8901:// <auto-generated>|}",
            System.StringComparison.Ordinal) + """

            namespace Ward
            {
                [Ward.FunctionalCore]
                public readonly record struct Extra(int Value);
            }
            """;

        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [("WardTypes.cs", withSeventh)],
            null, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("assembly")]
    [DataRow("module")]
    public Task WardTypes_GeneratedCodeOnAssemblyOrModuleWithoutUserCoreType_NoFp0901Report(string target)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("WardTypes.cs", PackageSources.WardTypesWithDefine),
                ("Info.cs", "[" + target + ": System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n")
            ], null, testContext.CancellationToken);
    }

    private static string CaseNames(ITypeSymbol union)
    {
        Assert.IsTrue(union.IsUnion);
        return string.Join(", ", union.UnionCaseTypes.Select(static type => type.ToDisplayString()));
    }
}
