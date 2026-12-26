using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class Program {
    private const string Usage = """
        ward: the rules of the ANcpLua.Ward analyzers, for the agent that writes the code.

          ward brief                  before writing C#: every rule as one do/don't line
          ward rules                  the rules: ID, severity, title (and the ANcpLua.Analyzers ID it replaces)
          ward explain <ID>...        one rule: what it catches, why, bad and good code, the fix steps
                                      (takes WD and old AL IDs)
          dotnet build | ward why     after a build: each Ward finding grouped by rule, with its fix once
          ward why <line>...          the same for pasted build lines (stdin is not read then)
          ward check [path] [options] rebuild (Debug, --no-incremental, warnings not as errors) and run `why`
                                      (both take --skip-tests: drop findings in test projects, those whose
                                      project file uses MSTest.Sdk, sets IsTestProject or
                                      IsTestingPlatformApplication, or references a test framework package)
          ward gen [--check]          write descriptors, docs and editorconfig from the catalog
                                      (in the Ward repository; --check exits 1 on drift)
          ward new <Name> [--band N]  add a rule: catalog entry and analyzer skeleton (Ward repository)
          ward version

        No tool manifest here? `dnx -y ANcpLua.Ward.Cli <command>` runs any of these without installing
        (.NET 11 SDK or later), and `dotnet tool install -g ANcpLua.Ward.Cli` puts `ward` on the PATH. The
        brief is also a file: docs/brief.md in the ANcpLua.Ward package and at
        https://github.com/ANcpLua/Ward/blob/main/docs/brief.md

        Exit codes: 0 done, 1 Ward findings (`why`, `check`) or drift (`gen --check`), 2 bad input;
        `check`: 0 only when Ward ran and found nothing, 3 build failed without Ward findings, 4 with
        them, 5 build succeeded but Ward ran on no project (no WD0000 line).
        """;

    public static async Task<int> Main(string[] args) {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Length == 0) {
            Console.Out.Write(Usage);
            return 0;
        }

        var rest = args[1..];
        return args[0] switch {
            "help" or "--help" or "-h" => Help(),
            "version" or "--version" => Version(),
            "rules" or "list" => Rules(),
            "brief" => Brief(),
            "explain" or "show" => Explain(rest),
            "why" => Why(rest),
            "check" => await CheckAsync(rest),
            "gen" => Generator.Run(rest),
            "new" => Scaffold.Run(rest),
            _ => Unknown(args[0]),
        };
    }

    private static int Help() {
        Console.Out.Write(Usage);
        return 0;
    }

    private static int Unknown(string command) {
        Console.Error.WriteLine($"ward: no command '{command}'. Run `ward help`.");
        return 2;
    }

    private static int Version() {
        var version = typeof(Program).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
        Console.WriteLine($"ward {version} ({Catalog.Rules.Length} rules)");
        return 0;
    }

    private static int Rules() {
        Console.Out.Write(Text.RulesList());
        return 0;
    }

    private static int Brief() {
        Console.Out.Write(Text.Brief());
        return 0;
    }

    private static int Explain(string[] ids) {
        var result = Text.ExplainAll([.. ids]);
        WriteOutput(result);
        return result.ExitCode;
    }

    private static int Why(string[] args) {
        if (args.Contains("--help") || args.Contains("-h")) {
            return Help();
        }

        var skipTests = args.Contains("--skip-tests");
        args = [.. args.Where(static arg => arg != "--skip-tests")];
        if (args.Length == 0 && !Console.IsInputRedirected) {
            Console.Error.WriteLine("ward why: pipe a build into it (`dotnet build 2>&1 | ward why`) or pass the lines as arguments. `ward check` builds and reads in one step.");
            return 2;
        }

        ImmutableArray<string> allLines;
        if (args.Length > 0) {
            allLines = BuildAnalysis.SplitArgumentLines([.. args]);
        } else {
            var lines = ImmutableArray.CreateBuilder<string>();
            while (Console.In.ReadLine() is { } line) {
                lines.Add(line);
            }

            allLines = lines.ToImmutable();
        }
        var projectIsTest = TestProjects.ProbeAll(BuildAnalysis.ExtractProjectPaths(allLines));
        var report = BuildAnalysis.RenderWhyReport(allLines, Environment.CurrentDirectory, skipTests, rebuilt: false, projectIsTest);
        Console.Out.Write(report.Output);
        return report.FindingCount > 0 ? 1 : 0;
    }

    private static async Task<int> CheckAsync(string[] args) {
        if (args.Contains("--help") || args.Contains("-h")) {
            return Help();
        }

        var skipTests = args.Contains("--skip-tests");
        args = [.. args.Where(static arg => arg != "--skip-tests")];

        string[] build = ["build", .. args, "--no-incremental", "-c", "Debug", "-p:TreatWarningsAsErrors=false", "-p:WardCheck=true", "-clp:NoSummary", "-nologo"];
        Console.Error.WriteLine($"ward check: dotnet {string.Join(' ', build)}");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in build) {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException("Could not start `dotnet` to run `ward check`.");
        var errorsTask = process.StandardError.ReadToEndAsync();
        var lines = ImmutableArray.CreateBuilder<string>();
        while (await process.StandardOutput.ReadLineAsync() is { } line) {
            lines.Add(line);
        }

        await process.WaitForExitAsync();
        lines.AddRange((await errorsTask).Split('\n'));

        var allLines = lines.ToImmutable();
        var projectIsTest = TestProjects.ProbeAll(BuildAnalysis.ExtractProjectPaths(allLines));
        var summary = BuildAnalysis.SummarizeCheck(allLines, process.ExitCode, Environment.CurrentDirectory, skipTests, projectIsTest);
        WriteOutput(summary);
        return summary.ExitCode;
    }

    private static void WriteOutput(CommandOutput result) {
        if (result.Error.Length > 0) {
            Console.Error.Write(result.Error);
        }

        if (result.Output.Length > 0) {
            Console.Out.Write(result.Output);
        }
    }
}
