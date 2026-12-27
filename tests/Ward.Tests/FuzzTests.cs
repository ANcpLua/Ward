using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>
///     Runs every rule on code nobody chose. The seeds are the C# of the other tests and of the catalog; each case
///     changes one of them a few times, and most cases no longer compile, as code in an editor often does not.
///     What must hold for any input: no rule throws or hangs, a second run finds the same, a finding lies in the
///     file and its message is one line. For a case that still compiles, a mechanical fix compiles too, and comments and
///     parentheses that change nothing for the compiler change nothing for the rules.
/// </summary>
/// <remarks>
///     The suite runs a fixed seed for a few cases. A longer round: `WARD_FUZZ_SECONDS=600 WARD_FUZZ_SEED=7`; with
///     `WARD_FUZZ_OUT=folder` it writes each finding's code there, and the one it is at, which outlives a crash.
/// </remarks>
[TestClass]
public sealed class FuzzTests(TestContext testContext) {
    private const int SmokeCases = 150;
    private static readonly TimeSpan s_hang = TimeSpan.FromSeconds(30);
    private int _fixes;
    private static readonly string? s_output = Environment.GetEnvironmentVariable("WARD_FUZZ_OUT");

    [TestMethod]
    public async Task AnyCode_LeavesTheRulesStanding() {
        var seconds = Number("WARD_FUZZ_SECONDS");
        var seeds = Seeds();
        var mutator = new CodeMutator(new Random(Number("WARD_FUZZ_SEED") ?? 20261223), seeds);
        var findings = new Dictionary<string, string>(StringComparer.Ordinal);
        var clock = Stopwatch.StartNew();
        var (cases, compiled) = (0, 0);
        // Seed smoke runs with the fixable true positives so adding unrelated tests never starves fix fuzzing.
        string[] warmup = seconds is null
            ? [RuleRegistrationTests.TruePositives["WD2001"], RuleRegistrationTests.TruePositives["WD2002"], RuleRegistrationTests.TruePositives["WD2003"]]
            : [];
        for (; seconds is null ? cases < SmokeCases + warmup.Length : clock.Elapsed.TotalSeconds < seconds; cases++) {
            // A longer round starts with the seeds as they are.
            var source = seconds is not null
                ? (cases < seeds.Count ? seeds[cases] : mutator.Next())
                : (cases < warmup.Length ? warmup[cases] : mutator.Next());
            Save("current", source);
            var (problems, compiles, ids) = await CheckAsync(source, testContext.CancellationToken);
            compiled += compiles ? 1 : 0;
            if (compiles) {
                mutator.Keep(source, ids);
            }

            foreach (var (signature, detail) in problems) {
                if (findings.TryAdd(signature, $"{signature}\n{detail}\n--- code\n{source}")) {
                    Save($"finding-{findings.Count}", findings[signature]);
                }
            }
        }

        var summary = $"{cases} cases, {compiled} of them compile, {_fixes} fixes written, {clock.Elapsed.TotalSeconds:F0} s";
        testContext.WriteLine(summary);
        Save("summary", summary);
        Assert.IsGreaterThan(cases / 20, compiled, "Too few cases compile to say anything about working code.");
        Assert.IsGreaterThan(0, _fixes, "No case had a finding whose fix could be tried.");
        Assert.IsEmpty(findings, string.Join("\n\n", findings.Values));
    }

    /// <summary>What the test above found, each as small as it still shows the defect.</summary>
    [TestMethod]
    [DataRow("using System.Data.Common; static class C { static void M(DbCommand c, string name) { c.CommandText = $\"SELECT id FROM t WHERE name = '{name}'\"; } }", DisplayName = "WD5001 did not see SQL in parentheses")]
    [DataRow("using System.Data.Common; static class C { static void M(DbCommand c, string name) { c.CommandText = $\"SELECT id FROM {name\n.Trim()}\"; } }", DisplayName = "WD5002 wrote a message of two lines")]
    [DataRow("sealed class C : System.IDisposable { public void Dispose() { } async void System.IDisposable.(int id) { } }", DisplayName = "WD2001 pointed at a name that was not there")]
    [DataRow("using System; static class C { public static => throw new NotImplementedException() Submit() void; }", DisplayName = "WD1003 quoted a name that was not there")]
    [DataRow("using System.Collections.Immutable; public record C(ImmutableArray<byte> );", DisplayName = "WD6002 quoted a name that was not there")]
    [DataRow("public closed record A(int N); public sealed record B(int N) : A(N); public sealed record D(int N) : A(N); static class C { static int M(A a) => a switch { B => 1, { N:\n_ } x => x.N }; }", DisplayName = "WD7001 wrote a pattern of two lines")]
    [DataRow("using System; using System.Threading.Tasks; public static class R { public static void Call(Action action) => action(); public static Task Call(Func<Task> func) => func(); } public sealed class H { public void Go() => R.Call(action: OnGo); private async void OnGo() => await Task.Delay(1); }", DisplayName = "WD2005 missed named argument in parentheses")]
    [DataRow("Cat public sealed record Dog; public union Pet(Cat, Dog); public static class Pets { public static bool IsCat(Pet p) => p is public sealed record Cat;; }", DisplayName = "WD7005 pointed at a missing token")]
    public async Task WhatWasFound_StaysFixed(string source) =>
        Assert.IsEmpty((await CheckAsync(source, testContext.CancellationToken)).Problems);

    private async Task<(List<(string Signature, string Detail)> Problems, bool Compiles, string Ids)> CheckAsync(string source, CancellationToken cancellationToken) {
        var problems = new List<(string, string)>();
        var compilation = Compiler.Compile(source);
        bool compiles;
        try {
            // The compiler alone first: what it throws or never finishes is no finding about a rule.
            compiles = await Task.Run(() => Compiler.Errors(compilation).Count == 0, cancellationToken).WaitAsync(s_hang, cancellationToken);
        } catch (Exception failure) when (failure is not OperationCanceledException) {
            return ([], false, "");
        }

        var first = await AnalyzeAsync(compilation, concurrent: false, problems, cancellationToken);
        var second = await AnalyzeAsync(Compiler.Compile(source), concurrent: true, problems, cancellationToken);
        if (problems.Count > 0) {
            return (problems, compiles, string.Join(' ', Ids(first)));
        }

        if (!Texts(first).SequenceEqual(Texts(second))) {
            problems.Add(("two runs differ: " + Difference(Texts(first), Texts(second)), $"{string.Join('\n', first)}\n--- then\n{string.Join('\n', second)}"));
        }

        foreach (var finding in first) {
            var message = finding.GetMessage(CultureInfo.InvariantCulture);
            if (message.Contains('\n') || message.Contains('\r')) {
                problems.Add(($"{finding.Id}: message of several lines", message));
            }

            if (message.Length > 600) {
                problems.Add(($"{finding.Id}: message of over 600 characters", message));
            }

            if (message.Contains("''")) {
                problems.Add(($"{finding.Id}: message that names nothing", message));
            }

            var isLocationlessSuppression = finding.Id == "WD8901" &&
                                            (message.Contains("SuppressMessage", StringComparison.Ordinal) ||
                                             message.Contains("UnconditionalSuppressMessage", StringComparison.Ordinal));
            if (!isLocationlessSuppression && (finding.Location.SourceTree is null || finding.Location.SourceSpan.IsEmpty)) {
                problems.Add(($"{finding.Id}: points at nothing", finding.ToString()));
            }
        }

        if (compiles) {
            // The mechanical fixes, one finding at a time. A changed return type can break a caller the case has.
            foreach (var finding in first.Where(static finding => finding.Id is "WD2001" or "WD2002" or "WD2003")) {
                if (Fixes.Apply(source, finding) is not { } repaired) {
                    continue;
                }

                _fixes++;
                if (Compiler.Errors(Compiler.Compile(repaired)) is [var broken, ..]) {
                    problems.Add(($"{finding.Id}: the fix does not compile, {broken.Id}", $"{finding}\n{broken}\n--- fixed\n{repaired}"));
                }
            }

            foreach (var (name, variant) in new[] { ("comments", CodeMutator.WithComments(source)), ("parentheses", CodeMutator.WithParentheses(source)) }) {
                var same = Compiler.Compile(variant);
                if (Compiler.Errors(same).Count > 0) {
                    continue;
                }

                var changed = await AnalyzeAsync(same, concurrent: false, problems, cancellationToken);
                if (!Ids(first).SequenceEqual(Ids(changed))) {
                    problems.Add(($"{name} change the findings: {Difference(Ids(first), Ids(changed))}", $"{string.Join('\n', first)}\n--- with {name}\n{string.Join('\n', changed)}\n{variant}"));
                }
            }
        }

        return (problems, compiles, string.Join(' ', Ids(first)));
    }

    private static async Task<List<Diagnostic>> AnalyzeAsync(Compilation compilation, bool concurrent, List<(string, string)> problems, CancellationToken cancellationToken) {
        var thrown = new ConcurrentQueue<(string Rule, Exception Exception)>();
        var options = new CompilationWithAnalyzersOptions(new AnalyzerOptions([]),
            (exception, analyzer, _) => thrown.Enqueue((analyzer.GetType().Name, exception)),
            concurrentAnalysis: concurrent, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false);
        List<Diagnostic> found = [];
        try {
            var all = await compilation.WithAnalyzers(Compiler.Analyzers, options).GetAnalyzerDiagnosticsAsync(cancellationToken).WaitAsync(s_hang, cancellationToken);
            found = [.. all.Where(static finding => finding.Id is not ("WD0000" or "AD0001")).OrderBy(static finding => finding.Location.SourceSpan.Start).ThenBy(static finding => finding.Id, StringComparer.Ordinal)];
        } catch (TimeoutException) {
            problems.Add(($"no answer within {s_hang.TotalSeconds} s", ""));
        }

        foreach (var (rule, exception) in thrown) {
            var frame = exception.StackTrace?.Split('\n').FirstOrDefault(static line => line.Contains("Ward.", StringComparison.Ordinal))?.Trim() ?? "no frame of Ward";
            problems.Add(($"{rule} throws {exception.GetType().Name} {frame}", exception.ToString()));
        }

        return found;
    }

    private static List<string> Texts(IEnumerable<Diagnostic> findings) => [.. findings.Select(static finding => finding.ToString())];

    // WD4002 reads comments: one beside a suppression is the reason it asks for.
    private static List<string> Ids(IEnumerable<Diagnostic> findings) => [.. findings.Select(static finding => finding.Id).Where(static id => id != "WD4002").Order(StringComparer.Ordinal)];

    private static string Difference(List<string> before, List<string> after) =>
        $"lost {string.Join(", ", Without(before, after))}; new {string.Join(", ", Without(after, before))}";

    private static IEnumerable<string> Without(List<string> from, List<string> what) {
        var rest = new List<string>(from);
        what.ForEach(item => rest.Remove(item));
        return rest.Select(static text => text.Split(": ").ElementAtOrDefault(1) ?? text).Distinct();
    }

    /// <summary>The C# in the string literals of this project's own sources, and the catalog's bad and good code.</summary>
    private static List<string> Seeds() {
        var seeds = new List<string>();
        var assembly = typeof(FuzzTests).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(static name => name.EndsWith(".cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal)) {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            var literals = CSharpSyntaxTree.ParseText(reader.ReadToEnd()).GetRoot().DescendantTokens().Where(static token =>
                token.Kind() is SyntaxKind.MultiLineRawStringLiteralToken or SyntaxKind.StringLiteralToken or SyntaxKind.SingleLineRawStringLiteralToken);
            seeds.AddRange(literals.Select(static token => token.ValueText));
        }

        seeds.AddRange(Catalog.Rules.SelectMany(static rule => new[] { rule.Bad, rule.Good }));
        return [.. seeds.Where(static seed => seed.Length > 40 && (seed.Contains('{') || seed.Contains("=>"))).Distinct(StringComparer.Ordinal)];
    }

    private static void Save(string name, string text) {
        if (s_output is not null) {
            Directory.CreateDirectory(s_output);
            // UTF-8 has no place for half a surrogate pair, which a case may hold: that one is saved as the UTF-16 it is.
            var utf8 = Encoding.UTF8.GetBytes(text);
            File.WriteAllBytes(Path.Combine(s_output, name + ".cs"),
                Encoding.UTF8.GetString(utf8) == text ? utf8 : MemoryMarshal.AsBytes(("\uFEFF" + text).AsSpan()).ToArray());
        }
    }

    private static int? Number(string variable) =>
        int.TryParse(Environment.GetEnvironmentVariable(variable), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary>Changes C# the way a hurried editor would: parts moved between files, doubled, dropped or cut off.</summary>
internal sealed class CodeMutator(Random random, IReadOnlyList<string> seeds) {
    private static readonly string[] s_tokens = [
        "async ", "await ", "static ", "unsafe ", "partial ", "ref ", "out ", "in ", "ref struct ", "?", "!", "?.", "??", "??=", "=> ", ";", "{", "}", "(", ")", "[", "]", ",", ".", "=", "==", "\"", "\"\"\"", "$\"{", "'",
        "default", "null", "_", "var ", "new()", "throw ", "return ", "is ", "not ", "or ", "and ", "when true ", "switch { }", "lock (x) { }", "using ", "try { } catch { }",
        ".Result", ".Wait()", ".GetAwaiter().GetResult()", "union U(int, string);", "closed ", "record ", "\n#pragma warning disable\n", "\n#pragma warning restore CA1\n", "\n#if X\n", "\n#endif\n", "/* */ ", "// c\n", "\0", "\ud800", "\n",
    ];

    private static readonly string[] s_wraps = ["({0})", "{0}!", "({0})!", "await {0}", "(object){0}", "{0}?.ToString()", "() => {0}", "{0} ?? {0}", "true ? {0} : {0}", "{0} is not null", "checked({0})", "[{0}]", "{0} switch {{ _ => 1 }}"];

    private static readonly string[] s_blocks = [
        "lock (new object()) {{ {0} }}", "unsafe {{ {0} }}", "try {{ {0} }} catch (System.Exception) {{ throw; }}", "if (System.Environment.HasShutdownStarted) {{ {0} }}",
        "_ = System.Threading.Tasks.Task.Run(() => {{ {0} }});", "_ = System.Threading.Tasks.Task.Run(async () => {{ await System.Threading.Tasks.Task.Yield(); {0} }});",
        "async System.Threading.Tasks.Task Local() {{ await System.Threading.Tasks.Task.Yield(); {0} }}", "foreach (var each in new[] {{ 1 }}) {{ {0} }}",
    ];

    // Working cases to go on from, a few for each set of rules they set off: one change to code that compiles
    // compiles far more often than four changes to a seed.
    private readonly Dictionary<string, List<string>> _working = new(StringComparer.Ordinal);

    public void Keep(string source, string ids) {
        if (!_working.TryGetValue(ids, out var kept)) {
            _working[ids] = kept = [];
        }

        if (source.Length > 4000) {
            return;
        }

        if (kept.Count < 20) {
            kept.Add(source);
        }
        else {
            kept[random.Next(kept.Count)] = source;
        }
    }

    private readonly SyntaxNode[] _roots = [.. seeds.Select(static seed => CSharpSyntaxTree.ParseText(seed).GetRoot())];

    public string Next() {
        if (_working.Count > 0 && random.Next(4) != 0) {
            var kept = _working.ElementAt(random.Next(_working.Count)).Value;
            if (kept.Count > 0) {
                return Step(kept[random.Next(kept.Count)]);
            }
        }

        var text = seeds[random.Next(seeds.Count)];
        for (var step = random.Next(1, 5); step > 0; step--) {
            text = Step(text);
        }

        return text;
    }

    private string Step(string text) {
        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        if (Pick(root) is not { } node) {
            return text;
        }

        switch (random.Next(10)) {
            case 0 or 1 or 2 or 3: // A part of the same kind from another seed.
                for (var attempt = 0; attempt < 20; attempt++) {
                    if (Pick(_roots[random.Next(_roots.Length)]) is { } other && Family(other) == Family(node)) {
                        return Replace(text, node.Span, other.ToString());
                    }
                }

                return text;
            case 4:
                return Replace(text, node.Span, "");
            case 5:
                return Replace(text, new TextSpan(node.Span.End, 0), " " + node);
            case 6:
                return Pick(root) is { } second && !second.Span.OverlapsWith(node.Span)
                    ? Replace(Replace(text, Later(node, second).Span, Earlier(node, second).ToString()), Earlier(node, second).Span, Later(node, second).ToString())
                    : text;
            case 7:
                return (node as ExpressionSyntax ?? (SyntaxNode?)node.FirstAncestorOrSelf<StatementSyntax>()) switch {
                    ExpressionSyntax value => Replace(text, value.Span, string.Format(CultureInfo.InvariantCulture, s_wraps[random.Next(s_wraps.Length)], value)),
                    { } statement => Replace(text, statement.Span, string.Format(CultureInfo.InvariantCulture, s_blocks[random.Next(s_blocks.Length)], statement)),
                    _ => text,
                };
            case 8:
                return Replace(text, new TextSpan(random.Next(2) == 0 ? node.SpanStart : random.Next(text.Length + 1), 0), s_tokens[random.Next(s_tokens.Length)]);
            default:
                return random.Next(4) == 0 ? text[..random.Next(text.Length + 1)] : Replace(text, root.FindToken(node.SpanStart).Span, "");
        }
    }

    private static SyntaxNode Earlier(SyntaxNode left, SyntaxNode right) => left.SpanStart <= right.SpanStart ? left : right;

    private static SyntaxNode Later(SyntaxNode left, SyntaxNode right) => left.SpanStart <= right.SpanStart ? right : left;

    private SyntaxNode? Pick(SyntaxNode root) {
        var nodes = root.DescendantNodes().ToList();
        return nodes.Count == 0 ? null : nodes[random.Next(nodes.Count)];
    }

    private static string Family(SyntaxNode node) => node switch {
        TypeSyntax => "type",
        ExpressionSyntax => "expression",
        StatementSyntax => "statement",
        MemberDeclarationSyntax => "member",
        PatternSyntax => "pattern",
        _ => node.Kind().ToString(),
    };

    private static string Replace(string text, TextSpan span, string by) => string.Concat(text.AsSpan(0, span.Start), by, text.AsSpan(span.End));

    /// <summary>The same code with a comment before every token that can take one.</summary>
    public static string WithComments(string source) {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var result = new StringBuilder();
        foreach (var token in root.DescendantTokens()) {
            result.Append(token.LeadingTrivia.ToFullString());
            if (!token.IsKind(SyntaxKind.EndOfFileToken) && token.Parent is not InterpolatedStringContentSyntax and not InterpolatedStringExpressionSyntax and not InterpolationFormatClauseSyntax) {
                result.Append("/* */ ");
            }

            result.Append(token.Text).Append(token.TrailingTrivia.ToFullString());
        }

        return result.ToString();
    }

    /// <summary>The same code with parentheses around what is called, read or switched on.</summary>
    public static string WithParentheses(string source) {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var spans = root.DescendantNodes().Select(static node => node switch {
            MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax or IdentifierNameSyntax { Identifier.Text: [>= 'a' and <= 'z', ..] } } access => access.Expression.Span,
            SwitchExpressionSyntax switched => switched.GoverningExpression.Span,
            ArgumentSyntax { RefKindKeyword.RawKind: 0, Expression: not DeclarationExpressionSyntax } argument => argument.Expression.Span,
            ReturnStatementSyntax { Expression: { } returned } => returned.Span,
            AssignmentExpressionSyntax { Right: not InitializerExpressionSyntax } assignment => assignment.Right.Span,
            _ => default,
        }).Where(static span => span.Length > 0).Distinct().ToList();
        var changes = spans.SelectMany(static span => new[] { (At: span.Start, Text: "("), (At: span.End, Text: ")") }).GroupBy(static change => change.At)
            .Select(static group => new TextChange(new TextSpan(group.Key, 0), string.Concat(group.OrderBy(static change => change.Text == "(" ? 1 : 0).Select(static change => change.Text))));
        return SourceText.From(source).WithChanges(changes.OrderBy(static change => change.Span.Start)).ToString();
    }
}
