using Fprog;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class Scaffold {
    public static int Run(string[] args) {
        var plan = ScaffoldCore.ParseArgs([.. args])
            .Bind(request => FindRootResult()
                .Bind(root => ScaffoldCore.Build(File.ReadAllText(Path.Combine(root, "src/Ward.Cli/Catalog.cs")), request)
                    .Map(result => (Root: root, Request: request, Result: result))));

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
        var analyzerPath = Path.Combine(plan.Root, "src/Ward.Analyzers/Rules", $"{plan.Result.Id}{plan.Request.Name}Analyzer.cs");
        if (File.Exists(analyzerPath)) {
            return Fail($"ward new: {analyzerPath} already exists.\n");
        }

        File.WriteAllText(Path.Combine(plan.Root, "src/Ward.Cli/Catalog.cs"), plan.Result.UpdatedCatalog);
        File.WriteAllText(analyzerPath, plan.Result.AnalyzerSource);
        Console.Out.Write(plan.Result.Output);
        return 0;
    }

    private static Result<string, string> FindRootResult() =>
        Generator.FindRoot() is { } root
            ? new Ok<string>(root)
            : new Error<string>("ward new: run it inside the Ward repository.\n");
}
