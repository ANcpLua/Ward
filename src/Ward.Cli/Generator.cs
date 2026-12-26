using System.Collections.Immutable;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class Generator {
    public static int Run(string[] args) {
        var check = false;
        foreach (var arg in args) {
            if (arg == "--check") {
                check = true;
            } else if (arg is "--help" or "-h") {
                Console.Out.WriteLine("Usage: ward gen [--check]");
                return 0;
            } else {
                Console.Error.WriteLine($"ward gen: unknown argument '{arg}'. Use `ward gen` or `ward gen --check`.");
                return 2;
            }
        }

        if (FindRoot() is not { } root) {
            Console.Error.WriteLine("ward gen: run it inside the Ward repository (no Ward.slnx above the current directory).");
            return 2;
        }

        var expected = GeneratorCore.CatalogFiles();
        var existingFiles = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var relative in expected.Keys) {
            var path = Path.Combine(root, relative);
            if (File.Exists(path)) {
                existingFiles[relative] = File.ReadAllText(path);
            }
        }

        var rulesDirectory = Path.Combine(root, "src/Ward.Analyzers/Rules");
        var existingAnalyzers = Directory.Exists(rulesDirectory)
            ? Directory.GetFiles(rulesDirectory, "*.cs").Select(static path => Path.GetFileName(path)).ToImmutableArray()
            : [];

        var ruleDocsDirectory = Path.Combine(root, "docs/rules");
        var existingRuleDocs = Directory.Exists(ruleDocsDirectory)
            ? Directory.GetFiles(ruleDocsDirectory, "*.md").Select(static path => Path.GetFileName(path)).ToImmutableArray()
            : [];

        var plan = GeneratorCore.Plan(existingFiles.ToImmutable(), existingAnalyzers, existingRuleDocs, check);
        foreach (var (relative, content) in plan.FilesToWrite) {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        foreach (var relative in plan.FilesToDelete) {
            File.Delete(Path.Combine(root, relative));
        }

        if (plan.Error.Length > 0) {
            Console.Error.Write(plan.Error);
        }

        if (plan.Output.Length > 0) {
            Console.Out.Write(plan.Output);
        }

        return plan.ExitCode;
    }

    public static string? FindRoot() {
        for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent) {
            if (File.Exists(Path.Combine(dir.FullName, "Ward.slnx"))) {
                return dir.FullName;
            }
        }

        return null;
    }
}
