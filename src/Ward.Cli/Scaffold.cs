using Ward.Cli.Core;

namespace Ward.Cli;

internal static class Scaffold {
    public static int Run(string[] args) {
        var (request, argError) = ScaffoldCore.ParseArgs([.. args]);
        if (request is null) {
            Console.Error.Write(argError);
            return 2;
        }

        if (Generator.FindRoot() is not { } root) {
            Console.Error.WriteLine("ward new: run it inside the Ward repository.");
            return 2;
        }

        var catalogPath = Path.Combine(root, "src/Ward.Cli/Catalog.cs");
        var (result, buildError) = ScaffoldCore.Build(File.ReadAllText(catalogPath), request);
        if (result is null) {
            Console.Error.Write(buildError);
            return 2;
        }

        File.WriteAllText(catalogPath, result.UpdatedCatalog);
        var analyzerPath = Path.Combine(root, "src/Ward.Analyzers/Rules", $"{result.Id}{request.Name}Analyzer.cs");
        File.WriteAllText(analyzerPath, result.AnalyzerSource);
        Console.Out.Write(result.Output);
        return 0;
    }
}
