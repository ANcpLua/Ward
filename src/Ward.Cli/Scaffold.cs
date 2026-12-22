using System.Text.RegularExpressions;

namespace Ward.Cli;

/// <summary>`ward new Name [--band N]`: a catalog entry with the next free ID and an analyzer skeleton.</summary>
internal static partial class Scaffold {
    private const string Marker = "        // `ward new` inserts a rule above this line.";

    [GeneratedRegex("^[A-Z][A-Za-z0-9]+$")]
    private static partial Regex PascalCase();

    public static int Run(string[] args) {
        if (args.Length == 0 || !PascalCase().IsMatch(args[0])) {
            Console.Error.WriteLine("ward new: give a PascalCase name, such as `ward new ResultIgnoredInLoop --band 1`.");
            Console.Error.WriteLine("Bands: 1 failures and results, 2 async, 3 hidden state, 4 hiding problems from tools, 5 security, 6 equality, 7 unions.");
            return 2;
        }

        var name = args[0];
        var band = 1;
        var at = Array.IndexOf(args, "--band");
        if (at >= 0 && (at + 1 >= args.Length || !int.TryParse(args[at + 1], out band) || band is < 1 or > 9)) {
            Console.Error.WriteLine("ward new: --band takes a digit from 1 to 9.");
            return 2;
        }

        if (Generator.FindRoot() is not { } root) {
            Console.Error.WriteLine("ward new: run it inside the Ward repository.");
            return 2;
        }

        var used = Catalog.Rules.Select(static rule => rule.Id).ToHashSet(StringComparer.Ordinal);
        var number = band * 1000 + 1;
        while (used.Contains($"WD{number}")) {
            number++;
        }

        var id = $"WD{number}";
        var catalogPath = Path.Combine(root, "src/Ward.Cli/Catalog.cs");
        var catalog = File.ReadAllText(catalogPath);
        if (!catalog.Contains(Marker, StringComparison.Ordinal)) {
            Console.Error.WriteLine("ward new: the insert marker is missing from src/Ward.Cli/Catalog.cs.");
            return 2;
        }

        var entry = $$""""
                    new(
                        Id: "{{id}}",
                        OldId: "",
                        Name: "{{name}}",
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
        File.WriteAllText(catalogPath, catalog.Replace(Marker, entry + Marker, StringComparison.Ordinal));

        var analyzerPath = Path.Combine(root, "src/Ward.Analyzers/Rules", $"{id}{name}Analyzer.cs");
        File.WriteAllText(analyzerPath, $$"""
            namespace Ward.Rules;

            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public sealed class {{id}}{{name}}Analyzer : WardAnalyzer {
                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.{{id}}];

                protected override void Register(AnalysisContext context) =>
                    context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);

                private static void Analyze(SyntaxNodeAnalysisContext context) {
                    // TODO: find the code, then
                    // context.ReportDiagnostic(Diagnostic.Create(Descriptors.{{id}}, location, arg0));
                }
            }

            """);

        Console.WriteLine($"ward new: {id} {name}");
        Console.WriteLine($"  src/Ward.Cli/Catalog.cs                      entry to fill in (every TODO)");
        Console.WriteLine($"  src/Ward.Analyzers/Rules/{id}{name}Analyzer.cs  analyzer skeleton");
        Console.WriteLine("Next: fill the entry, `dotnet run --project src/Ward.Cli -- gen`, write the analyzer, build, try it on real code.");
        return 0;
    }
}
