using Fprog;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class Scaffold {
    public static int Run(string[] args) {
        if (args.Any(static arg => arg is "--help" or "-h")) {
            Console.Out.WriteLine("Usage: ward new <PascalName> [--band <1-9>]");
            return 0;
        }

        var plan = ScaffoldCore.ParseArgs([.. args])
            .Bind(request => FindRootResult()
                .Bind(root => ReadCatalogResult(root)
                    .Bind(catalog => ScaffoldCore.Build(catalog, request)
                        .Map(result => (Root: root, Request: request, Result: result)))));

        return plan switch {
            Error<string> error => Fail(error.Reason),
            Ok<(string Root, ScaffoldRequest Request, ScaffoldResult Result)> ok => Write(ok.Value),
        };
    }

    private static int Fail(string message) {
        Console.Error.Write(message);
        return 2;
    }

    private static int Write((string Root, ScaffoldRequest Request, ScaffoldResult Result) plan) {
        var rulesDir = Path.Combine(plan.Root, "src/Ward.Analyzers/Rules");
        var analyzerPath = Path.Combine(rulesDir, $"{plan.Result.Id}{plan.Request.Name}Analyzer.cs");
        if (File.Exists(analyzerPath)) {
            return Fail($"ward new: {analyzerPath} already exists.\n");
        }

        Directory.CreateDirectory(rulesDir);
        File.WriteAllText(Path.Combine(plan.Root, "src/Ward.Cli/Catalog.cs"), plan.Result.UpdatedCatalog);
        File.WriteAllText(analyzerPath, plan.Result.AnalyzerSource);
        Console.Out.Write(plan.Result.Output);
        return 0;
    }

    private static Result<string, string> ReadCatalogResult(string root) {
        var path = Path.Combine(root, "src/Ward.Cli/Catalog.cs");
        return File.Exists(path)
            ? new Ok<string>(File.ReadAllText(path))
            : new Error<string>("ward new: src/Ward.Cli/Catalog.cs was not found.\n");
    }

    private static Result<string, string> FindRootResult() =>
        Generator.FindRoot() is { } root
            ? new Ok<string>(root)
            : new Error<string>("ward new: run it inside the Ward repository.\n");
}
