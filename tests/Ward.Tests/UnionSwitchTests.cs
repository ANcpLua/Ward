using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace Ward.Tests;

/// <summary>
///     Writes every pattern of two steps over a union and over a closed class, and lets the program say what is
///     true: a pattern catches all when it takes a case that was added after it was written. The rules have to say
///     the same, so a spelling they miss or wrongly report fails here and needs no reviewer to find it.
/// </summary>
[TestClass]
public sealed partial class UnionSwitchTests(TestContext testContext) {
    private static readonly Subject[] s_subjects =
    [
        new("Pet", "Age", ["Cat", "Dog", "Fish"], ["new Bird(\"a\", 1)", "new Bird(\"b\", 99)", "new Bird(\"b\", -1)"], """
            public interface INamed { string Name { get; } }
            public sealed record Cat(string Name, int Age) : INamed;
            public sealed record Dog(string Name, int Age) : INamed;
            public sealed record Fish(string Name, int Age) : INamed;
            public sealed record Bird(string Name, int Age) : INamed;
            public union Pet(Cat, Dog, Fish/*, Bird*/);
            """, "new {0}(\"a\", {1})",
            ["INamed", "INamed x", "INamed { Name: _ }", "INamed { Name: \"b\" }", "{ Value: _ }", "{ Value: Cat }", "{ Value: not null }"]),
        new("Shape", "Id", ["Circle", "Square", "Line"], ["new Triangle(1, 1)", "new Triangle(99, 1)", "new Triangle(-1, 1)"], """
            public closed record Shape(int Id);
            public sealed record Circle(int Id, double R) : Shape(Id);
            public sealed record Square(int Id, double S) : Shape(Id);
            public sealed record Line(int Id, double L) : Shape(Id);
            /*public sealed record Triangle(int Id, double H) : Shape(Id);*/
            """, "new {0}({1}, 1)",
            ["Shape { Id: _ }", "Shape { Id: var y }", "Shape { Id: 1 }", "Shape { Id: int }", "{ Id: _ }", "{ Id: > 0 }", "Shape(_)", "Shape(var y)", "Shape(1)", "Circle(_, _)"])
    ];

    [TestMethod]
    public async Task CatchAll_IsReported_ExactlyWhenTheArmTakesANewCase() {
        foreach (var subject in s_subjects) {
            var arms = Compiling(subject, [.. Patterns(subject).SelectMany(static pattern => new[] { pattern, pattern + " when n > 0" })
                .Select(arm => new Method($"int M({subject.Type}? v, int n) => v switch {{ {subject.Cases[0]} {{ {subject.Property}: 99 }} => 0, {arm} => 1 }};", arm))]);
            Assert.IsGreaterThan(500, arms.Count);
            var reported = await ReportedAsync(subject, arms, "WD7001");

            // One arm alone, asked with values of the added case. A guarded arm leaves the compiler's check in place.
            var single = arms.ConvertAll(arm => new Method($"int M({subject.Type}? v, int n) => v switch {{ {arm.Label} => 1 }};", arm.Label));
            var answers = subject.NewCases.Select(value => Answers(subject with { Source = Added(subject) }, single, value, 1)).ToList();

            for (var i = 0; i < arms.Count; i++)
                Assert.AreEqual(answers.TrueForAll(answer => answer[i] == "1") && !arms[i].Label.Contains(" when "), reported.ContainsKey(i),
                    $"{subject.Type}: {arms[i].Label}");
        }
    }

    [TestMethod]
    public async Task TheCasesAMessageNames_Compile_AndKeepEveryAnswer() {
        foreach (var subject in s_subjects) {
            var before = Compiling(subject, [.. Patterns(subject).Select(pattern => new Method(
                $"int M({subject.Type}? v, int n) => v switch {{ {subject.Cases[0]} {{ {subject.Property}: 99 }} => 0, {pattern} => 1 }};", pattern))]);
            var reported = await ReportedAsync(subject, before, "WD7001");
            var pairs = reported.Select(found => (Before: before[found.Key],
                    After: new Method(before[found.Key].Code.Replace($"{before[found.Key].Label} => 1", $"{Suggested().Match(found.Value).Groups[1].Value} => 1"), "")))
                .Where(static pair => !TakesInPart().IsMatch(pair.Before.Label)).ToList();
            Assert.IsGreaterThan(100, pairs.Count);
            var after = pairs.ConvertAll(static pair => pair.After);

            // What the switch left open before, a case or null, it may leave open still.
            var open = Problems(Compiler.Compile(Source(subject, pairs.ConvertAll(static pair => pair.Before)))).Select(Place).ToHashSet();
            AssertNone(Problems(Compiler.Compile(Source(subject, after))).Where(problem => !open.Contains(Place(problem))));
            Assert.IsEmpty(await ReportedAsync(subject, after, "WD7001"));
            foreach (var value in subject.Cases.SelectMany(name => new[] { subject.Value(name, 1), subject.Value(name, 99) }).Append("null")) {
                var expected = Answers(subject, pairs.ConvertAll(static pair => pair.Before), value, 1);
                var actual = Answers(subject, after, value, 1);
                for (var i = 0; i < pairs.Count; i++)
                    Assert.AreEqual(expected[i], actual[i], $"{value} in {pairs[i].Before.Code} and then {after[i].Code}");
            }
        }
    }

    [TestMethod]
    public async Task ForgottenCases_AreNamed_ExactlyWhenNoLabelEverTakesThem() {
        foreach (var subject in s_subjects) {
            var (a, b, c) = (subject.Cases[0], subject.Cases[1], subject.Cases[2]);
            string[] labels =
            [
                $"case {a}:", $"case {b} x:", $"case {c} {{ {subject.Property}: 1 }}:", $"case {a} or {b}:", $"case not {a}:", "case null:",
                $"case {a} when n > 0:", $"case {{ }} when n > 0:", "default:"
            ];
            var switches = Compiling(subject, [.. Subsets(labels, 3).Select(chosen => new Method(
                $"int M({subject.Type}? v, int n) {{ switch (v) {{ {string.Concat(chosen.Select(static label => label + " return 1; "))} }} return 0; }}",
                string.Join(' ', chosen)))]);
            Assert.IsGreaterThan(80, switches.Count);
            var reported = await ReportedAsync(subject, switches, "WD7002");
            var takesNewCase = Answers(subject with { Source = Added(subject) }, switches, subject.NewCases[0], 0);
            var taken = subject.Cases.ToDictionary(static name => name, name => new[] { 1, 99 }
                .SelectMany(member => new[] { 0, 1 }.Select(n => Answers(subject, switches, subject.Value(name, member), n))).ToList());

            for (var i = 0; i < switches.Count; i++) {
                var forgotten = subject.Cases.Where(name => taken[name].TrueForAll(answers => answers[i] == "0")).ToList();
                var expected = takesNewCase[i] == "1" || forgotten.Count == 0 ? "" : string.Join(", ", forgotten);
                Assert.AreEqual(expected, reported.TryGetValue(i, out var message) ? Forgotten().Match(message).Groups[1].Value : "",
                    $"{subject.Type}: {switches[i].Label}");
            }
        }
    }

    private static List<string> Patterns(Subject subject) {
        var (a, b, c, property) = (subject.Cases[0], subject.Cases[1], subject.Cases[2], subject.Property);
        string[] leaves =
        [
            a, $"{a} x", $"{a} {{ }}", $"{a} {{ {property}: _ }}", $"{a} {{ {property}: 1 }}", "_", "var x", "var _", "{ }", "{ } x", "null",
            "object", "object o", subject.Type, $"{subject.Type} x", $"({a})", "(_)", .. subject.Own
        ];
        string[] parts = [a, b, c, "null", "{ }", "_", "var _", $"not {a}", "not null", "object", $"{a} {{ {property}: 1 }}", .. subject.Own.Where(static own => !own.EndsWith('x') && !own.Contains("var"))];
        return
        [
            .. leaves.Concat(parts.Select(static part => $"not {part}"))
                .Concat(parts.SelectMany(left => parts.Where(right => right != left).SelectMany(right => new[] { $"{left} or {right}", $"{left} and {right}" })))
                .Append($"{a} or {b} or {c}").Append($"not {a} and not {b}").Append($"not ({a} or {b}) and not null").Append($"not not {a}")
                .Distinct()
        ];
    }

    private static IEnumerable<List<string>> Subsets(string[] items, int most) => Enumerable.Range(0, 1 << items.Length)
        .Select(bits => items.Where((_, i) => (bits >> i & 1) == 1).ToList()).Where(chosen => chosen.Count <= most);

    private static (string Id, int Method) Place(Diagnostic problem) => (problem.Id, problem.Location.GetLineSpan().StartLinePosition.Line);

    private static string Added(Subject subject) => subject.Source.Replace("/*", "").Replace("*/", "");

    private static string Source(Subject subject, IReadOnlyList<Method> methods) {
        // Method i stands on line i of its file, so a diagnostic's line names it.
        var source = new StringBuilder();
        for (var i = 0; i < methods.Count; i++)
            source.Append("static partial class All { public static ").Append(methods[i].Code.Replace(" M(", $" M{i}(")).Append(" }\n");
        return source.Append(subject.Source.ReplaceLineEndings(" ")).ToString();
    }

    /// <summary>The methods the compiler accepts, in the source as it is and with the added case.</summary>
    private static List<Method> Compiling(Subject subject, List<Method> methods) {
        var refused = new[] { subject.Source, Added(subject) }.SelectMany(source => Problems(Compiler.Compile(Source(subject with { Source = source }, methods))))
            .Where(static problem => problem.Severity is DiagnosticSeverity.Error)
            .Select(static problem => Place(problem).Method).ToHashSet();
        return [.. methods.Where((_, i) => !refused.Contains(i))];
    }

    private async Task<Dictionary<int, string>> ReportedAsync(Subject subject, List<Method> methods, string rule) {
        var findings = await Compiler.FindingsAsync(Source(subject, methods), testContext.CancellationToken);
        return findings.Only(rule)
            .ToDictionary(static finding => Place(finding).Method, static finding => finding.GetMessage(null));
    }

    private static List<string> Answers(Subject subject, List<Method> methods, string value, int n) {
        var assembly = Compiler.Load(Compiler.Compile($"{Source(subject, methods)}\nstatic class Values {{ public static {subject.Type}? Get() => {value}; }}"));
        var argument = assembly.GetType("Values")!.GetMethod("Get")!.Invoke(null, null);
        var all = assembly.GetType("All")!;
        return [.. Enumerable.Range(0, methods.Count).Select(i => Compiler.Answer(all.GetMethod($"M{i}", BindingFlags.Static | BindingFlags.Public)!, argument, n))];
    }

    /// <summary>The compiler's own errors and warnings.</summary>
    private static IEnumerable<Diagnostic> Problems(Compilation compilation) =>
        compilation.GetDiagnostics().Where(static problem => problem.Severity >= DiagnosticSeverity.Warning);

    private static void AssertNone(IEnumerable<Diagnostic> problems) =>
        Assert.AreEqual("", string.Join('\n', problems.Take(5)));

    [GeneratedRegex(@"stands for: (.*?)(?: \(ward|$)")]
    private static partial Regex Suggested();

    [GeneratedRegex("""(: |\()(1|"b"|> 0)""")]
    private static partial Regex TakesInPart();

    [GeneratedRegex("does nothing for (.*) of '")]
    private static partial Regex Forgotten();

    private sealed record Subject(string Type, string Property, string[] Cases, string[] NewCases, string Source, string Constructor, string[] Own) {
        public string Value(string name, int member) => string.Format(null, Constructor, name, member);
    }

    private sealed record Method(string Code, string Label);
}
