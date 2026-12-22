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

        """;

    [TestMethod]
    [DataRow("static int M(Pet p) => p switch { Cat => 1, _ => 2 };", "WD7001 _", DisplayName = "catch-all")]
    [DataRow("static int M(Pet p) { switch (p) { case Cat: return 1; default: return 2; } }", "WD7001 default", DisplayName = "default label")]
    [DataRow("static int M(Shape s) => s switch { Circle => 1, Polygon => 2 };", "", DisplayName = "a closed case stands for its own cases")]
    [DataRow("static int M(Shape s) => s switch { Circle => 1, Square => 2, _ => 3 };", "WD7001 _", DisplayName = "catch-all over a nested case")]
    [DataRow("static void M(Shape s) { switch (s) { case Circle: break; case Square: break; } }", "WD7002 switch", DisplayName = "nested case forgotten")]
    [DataRow("static void M(Shape s) { switch (s) { case Circle: break; case Polygon: break; } }", "", DisplayName = "nested cases named by their closed class")]
    [DataRow("static void M(Pet p) { switch (p) { } }", "WD7002 switch", DisplayName = "empty switch")]
    [DataRow("static int M(Pet p) => p switch { Cat => 1, _ => throw new InvalidOperationException() };", "", DisplayName = "an arm that throws is loud")]
    [DataRow("static int M(Pet p) { switch (p) { case Cat: return 1; default: throw new InvalidOperationException(); } }", "", DisplayName = "a label that throws is loud")]
    [DataRow("static int M(Pet p) { switch (p) { case Cat: return 1; default: { throw new InvalidOperationException(); } } }", "", DisplayName = "a block that throws is loud")]
    [DataRow("static int M(Pet p) { switch (p) { case Cat: return 1; default: Console.WriteLine(); throw new InvalidOperationException(); } }", "", DisplayName = "a label that logs and throws is loud")]
    [DataRow("static bool M(Pet p) => p is Cat;", "", DisplayName = "asking for one case is fine")]
    [DataRow("static string? M(Pet p) => p is Cat { Name: var n } ? n : null;", "", DisplayName = "taking one case is fine")]
    [DataRow("static int M(Color c) => c switch { Color.Red => 1, _ => 2 };", "", DisplayName = "an enum is no union")]
    [DataRow("static int M(object o) => o switch { Cat => 1, _ => 2 };", "", DisplayName = "an object is no union")]
    [DataRow("static int M(Pet a, Pet b) => (a, b) switch { (Cat, Cat) => 1, _ => 2 };", "", DisplayName = "a pair is no union")]
    public async Task Switch(string member, string expected) => Assert.AreEqual(expected, await Report(member));

    [TestMethod]
    [DataRow("static Pet M() => default;", "WD7003 default", DisplayName = "default")]
    [DataRow("static Pet M() => default(Pet);", "WD7003 default(Pet)", DisplayName = "default of the type")]
    [DataRow("static Pet M() => new Pet();", "WD7003 new Pet()", DisplayName = "new")]
    [DataRow("static Pet M() => new();", "WD7003 new()", DisplayName = "new without the type")]
    [DataRow("static void M(Pet p = default) { }", "WD7003 default", DisplayName = "parameter default")]
    [DataRow("static Pet? M() => default;", "", DisplayName = "nothing, said as null")]
    [DataRow("static Shape? M() => default;", "", DisplayName = "a closed class has no empty value")]
    [DataRow("static Pet M() => new(new Cat(\"a\"));", "", DisplayName = "made from a case")]
    [DataRow("static bool M(out Pet p) { p = default; return false; }", "", DisplayName = "an output the caller must not read")]
    public async Task EmptyUnion(string member, string expected) => Assert.AreEqual(expected, await Report(member));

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
            A case added to 'Pet' later would land here unnoticed; write what it stands for: Dog
            A case added to 'Shape' later would land here unnoticed; write what it stands for: Square or Triangle
            This 'Pet' holds no case, and a switch that names every case throws on it; create it from a case, or use 'Pet?' and null for nothing
            """, string.Join('\n', findings.Select(static finding => finding.GetMessage(CultureInfo.InvariantCulture).Split(" (ward")[0])));
    }

    [TestMethod]
    public async Task GeneratedCode_IsLeftAlone() =>
        Assert.AreEqual("", await ReportAsync("// <auto-generated/>\n" + Types + "static class C { static Pet M() => default; }"));

    private Task<string> Report(string member) => ReportAsync(Types + "static class C { " + member + " }");

    /// <summary>The rule and the text it points at, one line per finding of the union rules.</summary>
    private async Task<string> ReportAsync(string source) {
        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        return string.Join('\n', findings.Where(static finding => finding.Id.StartsWith("WD7", StringComparison.Ordinal))
            .Select(finding => $"{finding.Id} {source.Substring(finding.Location.SourceSpan.Start, finding.Location.SourceSpan.Length)}"));
    }
}
