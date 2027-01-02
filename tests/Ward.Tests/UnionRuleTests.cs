using Microsoft.CodeAnalysis;

namespace Ward.Tests;

/// <summary>What the generated switches do not vary: bodies, nesting, references, and where a union is created.</summary>
[TestClass]
public sealed class UnionRuleTests(TestContext testContext) {
    private const string Types = """
        using System;
        public sealed record Cat(string Name);
        public sealed record Dog(string Name);
        public union Pet(Cat, Dog);
        public closed record Shape;
        public sealed record Circle : Shape;
        public closed record Polygon : Shape;
        public sealed record Square : Polygon;
        public sealed record Triangle : Polygon;
        public enum Color { Red, Green }
        public union Exit(int, Color);
        public union Reading(double, string?);
        public record Animal; public sealed record Fox : Animal; public sealed record Owl : Animal;
        public union Forest(Animal, Fox);
        public interface IDrawn; public closed record Mark : IDrawn; public sealed record Dot : Mark; public sealed record Dash : Mark;
        public sealed record Order(Pet Pet); public sealed record Refund; public union Entry(Order, Refund);
        [System.Runtime.CompilerServices.Union]
        public readonly struct Own : System.Runtime.CompilerServices.IUnion {
            private readonly bool _isDog;
            public Own(Cat cat) => _isDog = false;
            public Own(Dog dog) => _isDog = true;
            public object? Value => _isDog ? new Dog("d") : new Cat("c");
        }

        """;

    [TestMethod]
    [DataRow("static int M(Pet p) => p switch { Cat => 1, _ => 2 };", "WD7001 _", DisplayName = "catch-all")]
    [DataRow("static int M(Pet p) { switch (p) { case Cat: return 1; default: return 2; } }", "WD7001 default", DisplayName = "default label")]
    [DataRow("static int M(Shape s) => s switch { Circle => 1, Polygon => 2 };", "", DisplayName = "a closed case stands for its own cases")]
    [DataRow("static int M(Shape s) => s switch { Circle => 1, Square => 2, _ => 3 };", "WD7001 _", DisplayName = "catch-all over a nested case")]
    [DataRow("static void M(Shape s) { switch (s) { case Circle: break; case Square: break; } }", "WD7002 switch", DisplayName = "nested case forgotten")]
    [DataRow("static void M(Shape s) { switch (s) { case Circle: break; case Polygon: break; } }", "", DisplayName = "nested cases named by their closed class")]
    [DataRow("static void M(Pet p) { switch (p) { } }", "WD7002 switch", DisplayName = "empty switch")]
    [DataRow("static int M(Shape? s) => s switch { Circle => 1, { } x => x.GetHashCode(), _ => 2 };", "WD7001 { } x", DisplayName = "a new case ends at the first catch-all")]
    [DataRow("static int M(Forest f) => f switch { Animal => 1, null => 0 };", "", DisplayName = "naming a case is no catch-all")]
    [DataRow("static int M(Mark m) => m switch { Dot => 1, IDrawn => 2 };", "WD7001 IDrawn", DisplayName = "what every case is, is a catch-all")]
    [DataRow("static void M(Pet p, bool b) { switch (p) { case { } when b: break; case Cat: break; } }", "WD7002 switch", DisplayName = "a label for whatever comes names nothing")]
    [DataRow("static void M(Exit e) { switch (e) { case int: break; } }", "WD7002 switch", DisplayName = "an enum is no int")]
    [DataRow("static void M(Exit e) { switch (e) { case 1: break; case Color.Red: break; } }", "WD7002 switch", DisplayName = "a single value does not exhaust its case")]
    [DataRow("static int M(Pet p) => p switch { Cat => 1, _ => throw new InvalidOperationException() };", "WD7001 _", DisplayName = "a throw hides the new case until run time")]
    [DataRow("static int M(Pet p) => p switch { Cat => 1, Dog => 2, null => throw new InvalidOperationException() };", "", DisplayName = "a throw for the empty union hides nothing")]
    [DataRow("static bool M(Pet p) => p is Cat;", "WD7005 Cat", DisplayName = "testing one union case with is reports WD7005")]
    [DataRow("static string? M(Pet p) => p is Cat { Name: var n } ? n : null;", "WD7005 Cat { Name: var n }", DisplayName = "taking one union case with is pattern reports WD7005")]
    [DataRow("static int M(Color c) => c switch { Color.Red => 1, _ => 2 };", "", DisplayName = "an enum is no union")]
    [DataRow("static int M(object o) => o switch { Cat => 1, _ => 2 };", "", DisplayName = "an object is no union")]
    [DataRow("static int M(Pet a, Pet b) => (a, b) switch { (Cat, Cat) => 1, _ => 2 };", "WD7001 _", DisplayName = "catch-all over a tuple with union elements reports WD7001")]
    public async Task Switch(string member, string expected) => Assert.AreEqual(expected, await Report(member));

    [TestMethod]
    [DataRow("static Pet M() => default;", "WD7003 default", DisplayName = "default")]
    [DataRow("static Pet M() => default(Pet);", "WD7003 default(Pet)", DisplayName = "default of the type")]
    [DataRow("static Pet M() => new Pet();", "WD7003 new Pet()", DisplayName = "new")]
    [DataRow("static Pet M() => new();", "WD7003 new()", DisplayName = "new without the type")]
    [DataRow("static void M(Pet p = default) { }", "WD7003 default", DisplayName = "parameter default")]
    [DataRow("static Pet M(bool b) => b ? new Cat(\"a\") : default;", "WD7003 default", DisplayName = "default in conditional with reference case")]
    [DataRow("static Pet M(int i) => i switch { 1 => new Cat(\"a\"), _ => default };", "WD7003 default", DisplayName = "default in switch expression with reference case")]
    [DataRow("static Pet? M(bool b) => b ? new Cat(\"a\") : default;", "", DisplayName = "default in conditional targeting nullable union")]
    [DataRow("static Exit M(bool b) => b ? 1 : default;", "", DisplayName = "default in conditional with value-type case is not empty")]
    [DataRow("static bool M(bool b, out Pet p) { p = b ? new Cat(\"a\") : default; return b; }", "", DisplayName = "an output set in a conditional with inferred default")]
    [DataRow("static Pet? M() => default;", "", DisplayName = "nothing, said as null")]
    [DataRow("static Shape? M() => default;", "", DisplayName = "a closed class has no empty value")]
    [DataRow("static Pet M() => new(new Cat(\"a\"));", "", DisplayName = "made from a case")]
    [DataRow("static bool M(out Pet p) { p = default; return false; }", "", DisplayName = "an output the caller must not read")]
    [DataRow("static bool M(bool b, out Pet p) { p = b ? new Cat(\"a\") : default(Pet); return b; }", "", DisplayName = "an output set in a conditional")]
    [DataRow("static bool M(int i, out Pet p) { p = i switch { 1 => new Cat(\"a\"), _ => default }; return i == 1; }", "", DisplayName = "an output set in a switch")]
    [DataRow("static Reading M() => default;", "", DisplayName = "null is one of the cases")]
    [DataRow("static Own M() => default;", "", DisplayName = "a union written by hand can give it a meaning")]
    public async Task EmptyUnion(string member, string expected) => Assert.AreEqual(expected, await Report(member));

    [TestMethod]
    [DataRow("static int M(Entry e) => e switch { Order { Pet: Cat } => 1, _ => 2 };", "write what it stands for: Refund or null, and what the other arms leave of Order")]
    [DataRow("static int M(Entry e) => e switch { Order { Pet: Cat } => 1, Refund or null => 2, _ => 3 };", "write what the other arms leave of Order, if anything")]
    [DataRow("static int M(Pet p) => p switch { Cat => 1, var x => x.GetHashCode() };", "write what it stands for: (Dog or null) and var x")]
    [DataRow("static int M(Pet p) => p.Value switch { Cat => 1, _ => 2 };", "switch on the union itself and not on its Value, and write what it stands for: Dog or null")]
    [DataRow("static int M(Shape s) => s switch { Circle => 1, Polygon => 2, _ => 3 };", "each case is named already, so delete it")]
    public async Task CatchAll_SaysWhatToWrite(string member, string advice) {
        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(Types + "static class C { " + member + " }", testContext.CancellationToken)).Only("WD7001"));
        Assert.EndsWith("says nothing; " + advice, finding.GetMessage(CultureInfo.InvariantCulture).Split(" (ward")[0]);
    }

    [TestMethod]
    public async Task ATestProject_IsLeftAlone() {
        var framework = Compiler.Library("MSTest.TestFramework", "public sealed class TestMethodAttribute : System.Attribute;");
        var findings = await Compiler.FindingsAsync(Types + "static class C { static Pet M() => default; static int N(Pet p) => p switch { Cat => 1, _ => 2 }; static void O(Pet p) { switch (p) { } } [TestMethod] static void T() { } }", testContext.CancellationToken, framework);
        Assert.IsEmpty(findings);
    }

    /// <summary>Why WD7003 exists: the compiler accepts this without a word.</summary>
    [TestMethod]
    public void ASwitchThatNamesEveryCase_ThrowsOnAnEmptyUnion() {
        var compilation = Compiler.Compile(Types + "public static class C { public static int M() => N(default); static int N(Pet p) => p switch { Cat => 1, Dog => 2 }; }");
        Assert.IsEmpty(compilation.GetDiagnostics(testContext.CancellationToken).Where(static problem => problem.Severity >= DiagnosticSeverity.Warning));
        Assert.AreEqual("SwitchExpressionException", Compiler.Answer(Compiler.Load(compilation).GetType("C")!.GetMethod("M")!));
    }

    [TestMethod]
    public async Task AUnionFromAnotherAssembly_IsTheSameUnion() {
        var findings = await Compiler.FindingsAsync("""
            static class C {
                static int A(Pet p) => p switch { Cat => 1, _ => 2 };
                static int B(Shape s) => s switch { Circle => 1, _ => 2 };
                static Pet D() => default;
            }
            """, testContext.CancellationToken, Compiler.Library("Types", Types));
        Assert.AreEqual("""
            A case added to 'Pet' later lands here and the compiler says nothing; write what it stands for: Dog or null
            A case added to 'Shape' later lands here and the compiler says nothing; write what it stands for: Square or Triangle
            This 'Pet' holds no case, and a switch that names every case throws on it; create it from a case, or use 'Pet?' and null for nothing
            """, string.Join('\n', findings.Select(static finding => finding.GetMessage(CultureInfo.InvariantCulture).Split(" (ward")[0])));
    }

    [TestMethod]
    public async Task GeneratedCode_IsLeftAlone() =>
        Assert.AreEqual("", await ReportAsync("// <auto-generated/>\n" + Types + "static class C { static Pet M() => default; static int N(Pet p) => p switch { Cat => 1, _ => 2 }; static void O(Pet p) { switch (p) { } } }"));

    [TestMethod]
    public async Task DeepUnionFixes_NestedValue_SpellNullableAndTuple_Comments_Ctor_CrossAssemblyAutoProp_ListPattern_AndOutDeconstruct() {
        var externalCustomUnion = Compiler.Library("ExternalCustomUnion", """
            using System.Runtime.CompilerServices;
            public sealed record ExtCat;
            public sealed record ExtDog;
            [Union]
            public readonly struct ExtCustom : IUnion {
                public ExtCustom(ExtCat c) => Value = c;
                public ExtCustom(ExtDog d) => Value = d;
                public object Value { get; }
            }
            """);

        const string source = "using System.Collections.Generic;\n" + Types + """
            public union IntReading(double, int?);
            public union NamedTupleUnion((int Code, string Msg), bool);
            public union PetWithCtor(Cat, Dog) {
                internal PetWithCtor(string? name) : this(new Cat(name ?? "")) { }
            }
            public union TextOrInt(string, int);
            public closed class ClosedItems : List<int> { }
            public sealed class FirstItems : ClosedItems { }
            public sealed class SecondItems : ClosedItems { }
            public closed record ClosedWithValue { public object? Value { get; init; } }
            public sealed record ClosedOk : ClosedWithValue;
            public sealed record ClosedErr : ClosedWithValue;

            public static class DeepUnionCases {
                // 0. A closed class's own `Value` property must NOT be treated as a union wrapper's Value.
                public static int ClosedClassValueProperty(ClosedWithValue c) => c switch { { Value: not null } => 1, ClosedOk => 2, ClosedErr => 3 };

                // 1. Nested `{ Pet.Value: ... }` must NOT be treated as Entry's own Value.
                public static int NestedValueSwitchExpr(Entry e) => e switch { Order { Pet.Value: not null } => 1, _ => 2 };
                public static void NestedValueSwitchStmt(Entry e) { switch (e) { case Order { Pet.Value: Cat }: break; case Refund: break; } }

                // 2. Spell unwraps int? -> int (CS8116) and drops tuple element names (CS8780); both advised patterns compile.
                public static int SpellNullable(IntReading r) => r switch { double => 1, _ => 0 };
                public static int SpellNullableFixed(IntReading r) => r switch { double => 1, int or null => 0 };
                public static int SpellNamedTuple(NamedTupleUnion u) => u switch { bool => 1, _ => 0 };
                public static int SpellNamedTupleFixed(NamedTupleUnion u) => u switch { bool => 1, ValueTuple<int, string> or null => 0 };

                // 3. Single-line comment inside a catch-all pattern must not comment out `} x` in advice.
                public static int CommentInCatchAll(Pet p) => p switch { Cat => 1, { // rest
                } x => x.GetHashCode() };

                // 4. User-written nullable constructor does not make `default` a null case.
                public static PetWithCtor DefaultWithExtraCtor() => default;

                // 5. Cross-assembly custom [Union] with auto-property `public object Value { get; }` holds no case on `default`.
                public static ExtCustom DefaultExternalCustom() => default;
                public static int SwitchExternalCustom(ExtCustom u) => u switch { ExtCat => 1, _ => 2 };

                // 6. List patterns: `string and ['a', ..]` on TextOrInt does not cover `int`, and `[..]` on ClosedItems is a catch-all.
                public static void ForgottenIntWithListPattern(TextOrInt v) { switch (v) { case string and ['a', ..]: break; } }
                public static int SliceCatchAll(ClosedItems c) => c switch { FirstItems => 1, [..] => 2 };

                // 7. Constant int matches int? case in WD7002 (no false positive).
                public static void NullableValueConstantMatchesCase(IntReading r) { switch (r) { case double: break; case 1: break; } }

                // 8. `{ Value: { } }` tests Value (which is null on default), so advice does NOT include `null`.
                public static int ValuePropertyNonNull(Pet p) => p switch { Cat => 1, { Value: { } } => 2, null => 3 };

                // 9. Unused out parameter via nested/conditional tuple deconstruction stays silent; coalesce into `out` on true path reports WD7003.
                public static bool TryTupleOut(out Pet p, out string err) { (p, err) = (default, "miss"); return false; }
                public static bool TryNestedTupleOut(bool ok, out Pet p, out string err, out int code) { ((p, err), code) = ok ? ((new Cat("a"), ""), 1) : ((default, "miss"), 0); return ok; }
                public static bool BadCoalesceOut(Pet? maybe, out Pet p) { p = maybe ?? default; return true; }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken, externalCustomUnion);

        var wd7001 = findings.Only("WD7001").Select(static f => f.GetMessage(CultureInfo.InvariantCulture).Split(" (ward")[0]).ToArray();
        Assert.HasCount(8, wd7001, string.Join('\n', wd7001));
        Assert.Contains("to 'Pet'", wd7001[0]);
        Assert.Contains("what the other arms leave of Order", wd7001[1]);
        Assert.Contains("write what it stands for: int or null", wd7001[2]);
        Assert.DoesNotContain("int?", wd7001[2]);
        Assert.Contains("write what it stands for: ValueTuple<int, string> or null", wd7001[3]);
        Assert.DoesNotContain("Code", wd7001[3]);
        Assert.DoesNotContain("//", wd7001[4]);
        Assert.Contains("and { } x", wd7001[4]);
        Assert.EndsWith("write what it stands for: ExtDog", wd7001[5]);
        Assert.EndsWith("write what it stands for: SecondItems", wd7001[6]);
        Assert.EndsWith("write what it stands for: Dog", wd7001[7]);

        var wd7002 = findings.Only("WD7002").Select(static f => f.GetMessage(CultureInfo.InvariantCulture)).ToArray();
        Assert.HasCount(3, wd7002, string.Join('\n', wd7002));
        Assert.Contains("Order", wd7002[0]);
        Assert.Contains("string, int", wd7002[1]);
        Assert.Contains("int", wd7002[2]);

        var wd7003 = findings.Only("WD7003");
        Assert.HasCount(3, wd7003, string.Join('\n', wd7003));
        Assert.Contains("PetWithCtor", wd7003[0].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("ExtCustom", wd7003[1].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("Pet", wd7003[2].GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public async Task ATupleCaseIsSpelledAsAPatternThatCompiles() {
        const string source = """
            using System;

            public union Reading((int?, string), bool);
            public union Nested((int, (double?, string)), bool);

            public static class C {
                public static int Plain(Reading r) => r switch { bool => 1, _ => 0 };
                public static int Deep(Nested n) => n switch { bool => 1, _ => 0 };

                // The advice below, pasted.
                public static int PlainFixed(Reading r) => r switch { bool => 1, ValueTuple<int?, string> or null => 0 };
                public static int DeepFixed(Nested n) => n switch { bool => 1, ValueTuple<int, (double?, string)> or null => 0 };
            }
            """;

        var messages = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD7001")
            .Select(static finding => finding.GetMessage(CultureInfo.InvariantCulture)).ToArray();
        Assert.HasCount(2, messages);
        Assert.Contains("write what it stands for: ValueTuple<int?, string> or null", messages[0]);
        Assert.Contains("write what it stands for: ValueTuple<int, (double?, string)> or null", messages[1]);
    }

    private Task<string> Report(string member) => ReportAsync(Types + "static class C { " + member + " }");

    /// <summary>The rule and the text it points at, one line per finding of the union rules.</summary>
    private async Task<string> ReportAsync(string source) {
        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        return string.Join('\n', findings.Where(static finding => finding.Id.StartsWith("WD7", StringComparison.Ordinal))
            .Select(finding => $"{finding.Id} {source.Substring(finding.Location.SourceSpan.Start, finding.Location.SourceSpan.Length)}"));
    }
}
