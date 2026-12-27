using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Ward;

namespace Ward.Cli.Core;

[Ward.FunctionalCore]
internal sealed record ScaffoldRequest(string Name, int Band);

[Ward.FunctionalCore]
internal sealed record ScaffoldResult(string Id, string UpdatedCatalog, string AnalyzerSource, string Output);

[Ward.FunctionalCore]
internal static partial class ScaffoldCore {
    public const string Marker = "        // `ward new` inserts a rule above this line.";

    [GeneratedRegex("^[A-Z][A-Za-z0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PascalCase();

    [GeneratedRegex(@"\bId:\s*""WD(?<num>\d+)""", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogRuleId();

    [GeneratedRegex(@"\bName:\s*""(?<name>[A-Za-z0-9]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogRuleName();

    public static Result<ScaffoldRequest, string> ParseArgs(ImmutableArray<string> args) {
        if (args.AsSpan() is not [var name, .. var rest] || !PascalCase().IsMatch(name)) {
            return new Error<string>(
                "ward new: give a PascalCase name, such as `ward new ResultIgnoredInLoop --band 1`.\n"
                + "Bands: 1 failures and results, 2 async, 3 hidden state, 4 hiding problems from tools, 5 security, 6 equality, 7 unions, 8 functional core.\n");
        }

        var band = 1;
        while (rest.Length > 0) {
            ReadOnlySpan<char> bandSpan;
            if (rest is ["--band", var next, .. var afterBand]) {
                bandSpan = next;
                rest = afterBand;
            } else if (rest is ["--band"]) {
                return new Error<string>("ward new: --band takes a digit from 1 to 9.\n");
            } else if (rest is [var arg, .. var afterArg]) {
                if (arg.AsSpan() is ['-', '-', 'b', 'a', 'n', 'd', '=', .. var value]) {
                    bandSpan = value;
                    rest = afterArg;
                } else {
                    return new Error<string>($"ward new: unknown argument '{arg}'. Use `--band <1-9>`.\n");
                }
            } else {
                break;
            }

            if (!int.TryParse(bandSpan, NumberStyles.None, CultureInfo.InvariantCulture, out band)
                || band is < 1 or > 9) {
                return new Error<string>("ward new: --band takes a digit from 1 to 9.\n");
            }
        }

        return new Ok<ScaffoldRequest>(new ScaffoldRequest(name, band));
    }

    public static Result<string, string> NextRuleId(string catalogContent, int band) {
        var used = Catalog.Rules.Select(static rule => rule.Id).ToHashSet(StringComparer.Ordinal);
        foreach (Match match in CatalogRuleId().Matches(catalogContent)) {
            used.Add("WD" + match.Groups["num"].Value);
        }

        var limit = (band + 1) * 1000;
        var number = band * 1000 + 1;
        while (number < limit && used.Contains(string.Create(CultureInfo.InvariantCulture, $"WD{number}"))) {
            number++;
        }

        return number < limit
            ? new Ok<string>(string.Create(CultureInfo.InvariantCulture, $"WD{number}"))
            : new Error<string>(string.Create(CultureInfo.InvariantCulture, $"ward new: band {band} has no free WD{band}xxx rule IDs left.\n"));
    }

    public static Result<ScaffoldResult, string> Build(string catalogContent, ScaffoldRequest request) {
        var markerIndex = catalogContent.IndexOf(Marker, StringComparison.Ordinal);
        if (markerIndex < 0) {
            return new Error<string>("ward new: the insert marker is missing from src/Ward.Cli/Catalog.cs.\n");
        }

        foreach (var existing in Catalog.Rules) {
            if (string.Equals(existing.Name, request.Name, StringComparison.OrdinalIgnoreCase)) {
                return new Error<string>($"ward new: a rule named '{existing.Name}' ({existing.Id}) already exists.\n");
            }
        }

        foreach (Match match in CatalogRuleName().Matches(catalogContent)) {
            if (string.Equals(match.Groups["name"].Value, request.Name, StringComparison.OrdinalIgnoreCase)) {
                return new Error<string>($"ward new: a rule named '{match.Groups["name"].Value}' already exists in Catalog.cs.\n");
            }
        }

        return NextRuleId(catalogContent, request.Band).Map(id => {
            var entry = $$""""
                        new(
                            Id: "{{id}}",
                            OldId: "",
                            Name: "{{request.Name}}",
                            Category: "TODO",
                            Level: Level.Warning,
                            Title: "TODO imperative title without a period",
                            Message: "TODO one sentence without a period, '{0}' filled by the analyzer",
                            Catches: "TODO exactly what is reported.",
                            Why: "TODO why it matters when an agent writes the code.",
                            Bad: """
                                 TODO
                                 """,
                            Good: """
                                  TODO
                                  """,
                            Fix: ["TODO the usual edit."],
                            Silent: "TODO what it leaves alone."),

                """";
            var updatedCatalog = string.Concat(catalogContent.AsSpan(0, markerIndex), entry, catalogContent.AsSpan(markerIndex));
            var analyzerSource = $$"""
                namespace Ward.Rules;

                [DiagnosticAnalyzer(LanguageNames.CSharp)]
                public sealed class {{id}}{{request.Name}}Analyzer : WardAnalyzer {
                    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.{{id}}];

                    protected override void Register(AnalysisContext context) =>
                        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);

                    private static void Analyze(SyntaxNodeAnalysisContext context) {
                        // TODO: find the code, then
                        // context.ReportDiagnostic(Diagnostic.Create(Descriptors.{{id}}, location, arg0));
                    }
                }

                """;
            var output = $"ward new: {id} {request.Name}\n"
                + "  src/Ward.Cli/Catalog.cs                      entry to fill in (every TODO)\n"
                + $"  src/Ward.Analyzers/Rules/{id}{request.Name}Analyzer.cs  analyzer skeleton\n"
                + "Next: fill the entry, `dotnet run --project src/Ward.Cli -- gen`, write the analyzer, build, try it on real code.\n";
            return new ScaffoldResult(id, updatedCatalog, analyzerSource, output);
        });
    }
}
