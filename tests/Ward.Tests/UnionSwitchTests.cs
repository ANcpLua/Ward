using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace Ward.Tests;

/// <summary>
///     Writes every pattern of two steps over a union and over a closed class, and lets the program say what is
///     true: a pattern catches all when it takes a case that was added after it was written. The rules have to say
///     the same, so a spelling they miss or wrongly report fails here and needs no reviewer to find it. The advice
///     of each message is written into the code, which then has to compile and to give the answers it gave before.
/// </summary>
[TestClass]
public sealed partial class UnionSwitchTests(TestContext testContext) {
    private static readonly Subject s_pet = new("Pet", "v", "Age", ["Cat", "Dog", "Fish"], ["new Bird(\"a\", 1)", "new Bird(\"b\", 99)", "new Bird(\"b\", -1)"], """
        public interface INamed { string Name { get; } }
        public sealed record Cat(string Name, int Age) : INamed;
        public sealed record Dog(string Name, int Age) : INamed;
        public sealed record Fish(string Name, int Age) : INamed;
        public sealed record Bird(string Name, int Age) : INamed;
        public union Pet(Cat, Dog, Fish/*, Bird*/);
        """, "new {0}(\"a\", {1})", "default(Pet)",
        ["INamed", "INamed x", "INamed { Name: _ }", "INamed { Name: \"b\" }", "{ Value: _ }", "{ Value: Cat }", "{ Value: not null }", "System.Runtime.CompilerServices.IUnion", "System.ValueType"]);

    private static readonly Subject s_shape = new("Shape", "v", "Id", ["Circle", "Square", "Line"], ["new Triangle(1, 1)", "new Triangle(99, 1)", "new Triangle(-1, 1)"], """
        public closed record Shape(int Id);
        public sealed record Circle(int Id, double R) : Shape(Id);
        public sealed record Square(int Id, double S) : Shape(Id);
        public sealed record Line(int Id, double L) : Shape(Id);
        /*public sealed record Triangle(int Id, double H) : Shape(Id);*/
        """, "new {0}({1}, 1)", null,
        ["Shape { Id: _ }", "Shape { Id: var y }", "Shape { Id: 1 }", "Shape { Id: int }", "{ Id: _ }", "{ Id: > 0 }", "Shape(_)", "Shape(var y)", "Shape(1)", "Circle(_, _)"]);

    /// <summary>What a switch can stand over: each type, also when it may be null, and the union's Value.</summary>
    public static IEnumerable<object[]> Heads => new[] {
        s_pet, s_pet with { Type = "Pet?", Nothing = "null" }, s_pet with { Input = "v.Value" }, s_shape, s_shape with { Type = "Shape?", Nothing = "null" },
    }.Select(static subject => new object[] { subject });

    /// <summary>The same, plus an upcast union wrapper, an upcast closed class, and Value read through IUnion, which go through UnionModel.</summary>
    public static IEnumerable<object[]> CatchAllHeads => new[] {
        s_pet, s_pet with { Type = "Pet?", Nothing = "null" }, s_pet with { Input = "v.Value" },
        s_pet with { Input = "((System.Runtime.CompilerServices.IUnion)v).Value" },
        s_pet with { Input = "((object)v)" },
        s_shape, s_shape with { Type = "Shape?", Nothing = "null" },
        s_shape with { Input = "((object)v)" },
    }.Select(static subject => new object[] { subject });

    [TestMethod]
    [DynamicData(nameof(CatchAllHeads))]
    public async Task CatchAll_IsReported_ExactlyWhenTheArmTakesANewCase(Subject subject) {
        var arms = Compiling(subject, [.. Patterns(subject).SelectMany(static pattern => new[] { pattern, pattern + " when n > 0" }).Select(arm => Expression(subject, arm))]);
        Assert.IsGreaterThan(300, arms.Count);
        var reported = await ReportedAsync(subject, arms, "WD7001");
        // One arm alone, asked with values of the added case. A guarded arm leaves the compiler's check in place.
        var single = arms.ConvertAll(arm => new Method($"int M({subject.Type} v, int n) => {subject.Input} switch {{ {arm.Label} => 1 }};", arm.Label));
        var answers = subject.NewCases.Select(value => Answers(subject.WithNewCase(), single, value, 1)).ToList();

        for (var i = 0; i < arms.Count; i++) {
            Assert.AreEqual(answers.TrueForAll(answer => answer[i] == "1") && !arms[i].Label.Contains(" when "), reported.ContainsKey(i), arms[i].Code);
        }
    }

    /// <summary>A union as a member of something else, and the ways an arm can look at it there.</summary>
    public static IEnumerable<object[]> PlaceHeads => new[] { s_pet, s_pet with { Type = "Pet?" }, s_shape }
        .Select(static subject => new object[] { subject with { Source = $"{subject.Source} public sealed record Order(int Total, {subject.Type} Held); public sealed record Box(Order Order);" } });

    /// <summary>An arm over an order of 1, or of the number that follows it, where # stands for a pattern over the union.</summary>
    private static readonly (string Arm, int Total)[] s_places = [
        ("{ Held: # }", 1), ("not { Held: # }", 1), ("not not { Held: # }", 1), ("Order(_, #)", 1), ("(1, #)", 1), ("not (1, #)", 1),
        ("{ Total: 1, Held: # }", 1), ("not { Total: 1, Held: # }", 1), ("{ Total: 1 } and { Held: # }", 1), ("{ Total: 1 } or { Held: # }", 2),
        ("{ Held: # } and { Held: CASE }", 1), ("{ Held: not CASE } and { Held: # }", 1), ("{ Held: # } or { Held: CASE }", 1), ("not ({ Held: # } or { Held: CASE })", 1),
    ];

    /// <summary>A `not` beside an `and`, whose other side can leave only orders without a union or only some of them.</summary>
    private static readonly (string Arm, int Total)[] s_unclearPlaces = [
        ("not { Held: # } and null", 1), ("not { Held: # } and { Total: 1 }", 1), ("not { Held: # } and Order(_, CASE)", 1), ("not (_, #) and { Held: CASE }", 1),
        ("not { Held: # } and { Held: CASE }", 1), ("not { Held: # } and not { Held: CASE }", 1), ("{ Total: 2 } and not { Held: # }", 2),
    ];

    [TestMethod]
    [DynamicData(nameof(PlaceHeads))]
    public async Task CatchAllAtAMember_IsReported_ExactlyWhenTheArmTakesANewCase(Subject subject) {
        var arms = await ArmsAsync(subject, s_places);
        Assert.IsGreaterThan(800, arms.Count);
        var wrong = arms.FindAll(static arm => arm.TakesNewCase != arm.IsReported);
        Assert.AreEqual("", string.Join('\n', wrong.Take(40).Select(static arm => arm.Code)), $"{wrong.Count} of {arms.Count}");
    }

    [TestMethod]
    [DynamicData(nameof(PlaceHeads))]
    public async Task CatchAllAtAMember_BesideAnAnd_IsNoFalseAlarm(Subject subject) {
        var arms = await ArmsAsync(subject, s_unclearPlaces);
        Assert.IsGreaterThan(300, arms.Count);
        var wrong = arms.FindAll(static arm => arm.IsReported && !arm.TakesNewCase);
        Assert.AreEqual("", string.Join('\n', wrong.Take(40).Select(static arm => arm.Code)), $"{wrong.Count} of {arms.Count}");
    }

    /// <summary>Each arm around each pattern, over the order and over a box with it: what the program does and what WD7001 says.</summary>
    private async Task<List<(string Code, bool TakesNewCase, bool IsReported)>> ArmsAsync(Subject subject, (string Arm, int Total)[] places) {
        var patterns = Patterns(subject).FindAll(static pattern => !pattern.Contains(" or ") && !pattern.Contains(" and "));
        List<(Method Method, int Total)> arms = [.. places.SelectMany(place => patterns.SelectMany(pattern => {
            var arm = place.Arm.Replace("#", pattern).Replace("CASE", subject.Cases[0]);
            return new[] {
                (new Method($"int M({subject.Type} v, int n) => new Order(n, v) switch {{ {arm} => 1 }};", arm), place.Total),
                (new Method($"int M({subject.Type} v, int n) => new Box(new Order(n, v)) switch {{ {{ Order: {arm} }} => 1 }};", arm), place.Total),
            };
        }))];
        var methods = Compiling(subject, arms.ConvertAll(static arm => arm.Method));
        var totals = arms.ToLookup(static arm => arm.Method, static arm => arm.Total);
        var findings = await Compiler.FindingsAsync(Source(subject, methods), testContext.CancellationToken);
        var reported = findings.Only("WD7001").Select(static finding => Place(finding).Method).ToHashSet();
        var answers = new[] { 1, 2 }.ToDictionary(static total => total,
            total => subject.NewCases.Select(value => Answers(subject.WithNewCase(), methods, value, total)).ToList());
        return [.. methods.Select((method, i) => (method.Code, answers[totals[method].First()].TrueForAll(answer => answer[i] == "1"), reported.Contains(i)))];
    }

    [TestMethod]
    [DynamicData(nameof(Heads))]
    public async Task TheAdvice_Compiles_AndKeepsEveryAnswer(Subject subject) {
        foreach (var form in new[] { Expression, Statement }) {
            // The first arm takes its case as a whole; what it would leave of a case taken in part is for the author to say.
            var before = Compiling(subject, [.. Patterns(subject).Append("default").Select(pattern => Whole(form(subject, pattern)))]);
            var pairs = new List<(Method Before, Method After)>();
            foreach (var (i, message) in await ReportedAsync(subject, before, "WD7001")) {
                if (!message.Contains("the other arms leave")) {
                    var advised = message.Contains("on the union itself") ? subject with { Input = "v" } : subject;
                    pairs.Add((before[i], Whole(form(advised, Advice().Match(message).Groups[1].Value))));
                }
            }

            Assert.IsGreaterThan(20, pairs.Count);
            // The arm keeps the body it had, with the variable its pattern declared.
            var after = pairs.ConvertAll(static pair => pair.After with { Code = pair.After.Code.Replace("Use(1)", Body(pair.Before.Label)).Replace("Use(x)", Body(pair.Before.Label)) });
            var source = pairs.ConvertAll(static pair => pair.Before);
            // What the switch left open before, a case or null, it may leave open still.
            var open = Problems(Compiler.Compile(Source(subject, source))).Select(Place).ToHashSet();
            AssertNone(Problems(Compiler.Compile(Source(subject, after))).Where(problem => !open.Contains(Place(problem))));
            Assert.IsEmpty(await ReportedAsync(subject, after, "WD7001"));
            foreach (var value in subject.Values) {
                var (expected, actual) = (Answers(subject, source, value, 1), Answers(subject, after, value, 1));
                for (var i = 0; i < pairs.Count; i++) {
                    // `{ }` takes the empty union but no null; the `null` in its place takes both, where nothing did before.
                    if (value != "null" || expected[i] != "SwitchExpressionException") {
                        Assert.AreEqual(expected[i], actual[i], $"{value} in {source[i].Code} and then {after[i].Code}");
                    }
                }
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(CatchAllHeads))]
    public async Task ForgottenCases_AreNamed_ExactlyWhenNoLabelIsAboutThem(Subject subject) {
        var (a, b, c, property) = (subject.Cases[0], subject.Cases[1], subject.Cases[2], subject.Property);
        List<string> labels = [
            $"case {a}:", $"case {b} x:", $"case {c} {{ {property}: 1 }}:", $"case {a} or {b}:", $"case not {a}:", "case null:",
            $"case {a} when n > 0:", "case { } when n > 0:", "default:", $"case {c} and not {{ {property}: 1 }}:", $"case {c} {{ {property}: int }}:",
        ];
        var alone = labels.ConvertAll(label => new Method($"int M({subject.Type} v, int n) {{ switch ({subject.Input}) {{ {label} return 1; }} return 0; }}", label));
        bool[] Taken(Subject by, string value, int n) => [.. Answers(by, alone, value, n).Select(static answer => answer == "1")];
        var takesNew = subject.NewCases.Select(value => (Unguarded: Taken(subject.WithNewCase(), value, 0), Guarded: Taken(subject.WithNewCase(), value, 1))).ToList();
        var takesCase = subject.Cases.ToDictionary(static name => name, name => new[] { 1, 99 }.Select(member => Taken(subject, subject.Value(name, member), 0)).ToList());

        var switches = Compiling(subject, [.. Subsets(labels, 3).Select(chosen => new Method(
            $"int M({subject.Type} v, int n) {{ switch ({subject.Input}) {{ {string.Concat(chosen.Select(static label => label + " return 1; "))} }} return 0; }}",
            string.Join('|', chosen)))]);
        Assert.IsGreaterThan(80, switches.Count);
        var reported = await ReportedAsync(subject, switches, "WD7002");
        for (var i = 0; i < switches.Count; i++) {
            var chosen = switches[i].Label.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(label => labels.IndexOf(label)).ToList();
            var catchesAll = chosen.Exists(label => takesNew.TrueForAll(taken => taken.Unguarded[label]));
            var unguarded = chosen.FindAll(label => !labels[label].Contains(" when ") && labels[label] != "default:");
            var forgotten = subject.Cases.Where(name => unguarded.TrueForAll(label => !takesCase[name].TrueForAll(taken => taken[label])));
            Assert.AreEqual(catchesAll ? "" : string.Join(", ", forgotten),
                reported.TryGetValue(i, out var message) ? Forgotten().Match(message).Groups[1].Value : "", switches[i].Code);
        }
    }

    private static Method Whole(Method method) => method with { Code = method.Code.Replace(" { Age: 99 }", "").Replace(" { Id: 99 }", "") };

    private static Method Expression(Subject subject, string arm) => new(
        $"int M({subject.Type} v, int n) => {subject.Input} switch {{ {subject.Cases[0]} {{ {subject.Property}: 99 }} => 0{(arm.Length > 0 ? $", {arm} => {Body(arm)}" : "")} }};", arm);

    private static Method Statement(Subject subject, string label) => new(
        $"int M({subject.Type} v, int n) {{ switch ({subject.Input}) {{ case {subject.Cases[0]} {{ {subject.Property}: 99 }}: return 0; " +
        $"{(label is "default" ? "default: return Use(1); " : label.Length > 0 ? $"case {label}: return {Body(label)}; " : "")}}} }}", label);

    // The arm uses the variable that its pattern declares, as real arms do.
    private static string Body(string pattern) => Variable().Match(pattern) is { Success: true } variable ? $"Use({variable.Groups[1].Value})" : "Use(1)";

    private static List<string> Patterns(Subject subject) {
        var (a, b, c, property) = (subject.Cases[0], subject.Cases[1], subject.Cases[2], subject.Property);
        var type = subject.Type.TrimEnd('?');
        string[] leaves = [
            a, $"{a} x", $"{a} {{ }}", $"{a} {{ {property}: _ }}", $"{a} {{ {property}: 1 }}", "_", "var x", "var _", "{ }", "{ } x", "null",
            "object", "object x", type, $"{type} x", $"({a})", "(_)", .. subject.Own,
        ];
        string[] parts = [a, b, c, "null", "{ }", "_", "var _", $"not {a}", "not null", "object", $"{a} {{ {property}: 1 }}", .. subject.Own.Where(static own => !own.EndsWith('x') && !own.Contains("var"))];
        return [
            .. leaves.Concat(parts.Select(static part => $"not {part}"))
                .Concat(parts.SelectMany(left => parts.Where(right => right != left).SelectMany(right => new[] { $"{left} or {right}", $"{left} and {right}" })))
                .Append($"{a} or {b} or {c}").Append($"not {a} and not {b}").Append($"not ({a} or {b}) and not null").Append($"not not {a}")
                .Distinct(),
        ];
    }

    private static IEnumerable<List<string>> Subsets(List<string> items, int most) => Enumerable.Range(0, 1 << items.Count)
        .Select(bits => items.Where((_, i) => (bits >> i & 1) == 1).ToList()).Where(chosen => chosen.Count <= most);

    private static (string Id, int Method) Place(Diagnostic problem) => (problem.Id, problem.Location.GetLineSpan().StartLinePosition.Line);

    private static string Source(Subject subject, IReadOnlyList<Method> methods) {
        // Method i stands on line i of its file, so a diagnostic's line names it.
        var source = new StringBuilder();
        for (var i = 0; i < methods.Count; i++) {
            source.Append("static partial class All { public static ").Append(methods[i].Code.Replace(" M(", $" M{i}(")).Append(" }\n");
        }

        return source.Append("static partial class All { static int Use(object? value) => 1; } ").Append(subject.Source.ReplaceLineEndings(" ")).ToString();
    }

    /// <summary>The methods the compiler accepts, in the source as it is and with the added case.</summary>
    private static List<Method> Compiling(Subject subject, List<Method> methods) {
        var refused = new[] { subject, subject.WithNewCase() }.SelectMany(version => Problems(Compiler.Compile(Source(version, methods))))
            .Where(static problem => problem.Severity is DiagnosticSeverity.Error)
            .Select(static problem => Place(problem).Method).ToHashSet();
        return [.. methods.Where((_, i) => !refused.Contains(i))];
    }

    private async Task<Dictionary<int, string>> ReportedAsync(Subject subject, List<Method> methods, string rule) {
        var findings = await Compiler.FindingsAsync(Source(subject, methods), testContext.CancellationToken);
        return findings.Only(rule)
            .ToDictionary(static finding => Place(finding).Method, static finding => finding.GetMessage(CultureInfo.InvariantCulture).Split(" (ward")[0]);
    }

    private static List<string> Answers(Subject subject, List<Method> methods, string value, int n) {
        var assembly = Compiler.Load(Compiler.Compile($"{Source(subject, methods)}\nstatic class Values {{ public static {subject.Type} Get() => {value}; }}"));
        var argument = assembly.GetType("Values")!.GetMethod("Get")!.Invoke(null, null);
        var all = assembly.GetType("All")!;
        return [.. Enumerable.Range(0, methods.Count).Select(i => Compiler.Answer(all.GetMethod($"M{i}", BindingFlags.Static | BindingFlags.Public)!, argument, n))];
    }

    /// <summary>The compiler's own errors and warnings.</summary>
    private static IEnumerable<Diagnostic> Problems(Compilation compilation) =>
        compilation.GetDiagnostics().Where(static problem => problem.Severity >= DiagnosticSeverity.Warning);

    private static void AssertNone(IEnumerable<Diagnostic> problems) =>
        Assert.AreEqual("", string.Join('\n', problems.Take(5).Select(static problem => $"{problem} in {problem.Location.SourceTree?.ToString().Split('\n')[Place(problem).Method]}")));

    /// <summary>The pattern a message gives, or nothing when it says to delete the arm.</summary>
    [GeneratedRegex("(?:stands for: (.*)|delete it)$")]
    private static partial Regex Advice();

    [GeneratedRegex(@"[\w}] ([xy])(?![\w:])")]
    private static partial Regex Variable();

    [GeneratedRegex("does nothing for (.*) of '")]
    private static partial Regex Forgotten();

    public sealed record Subject(string Type, string Input, string Property, string[] Cases, string[] NewCases, string Source, string Constructor, string? Nothing, string[] Own) {
        public IEnumerable<string> Values => Cases.SelectMany(name => new[] { Value(name, 1), Value(name, 99) }).Concat(Nothing is null ? [] : [Nothing]).Concat(Type is "Pet?" ? ["default(Pet)"] : []);

        public string Value(string name, int member) => string.Format(CultureInfo.InvariantCulture, Constructor, name, member);

        public Subject WithNewCase() => this with { Source = Source.Replace("/*", "").Replace("*/", "") };

        public override string ToString() => $"{Input} of {Type}";
    }

    private sealed record Method(string Code, string Label);
}
