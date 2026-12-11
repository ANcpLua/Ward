using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Ward.Cli;

internal static partial class Program {
    private const string Usage = """
        ward: the rules of the ANcpLua.Ward analyzers, for the agent that writes the code.

          ward brief                  before writing C#: every rule as one do/don't line
          ward rules                  the rules: ID, severity, title, the ANcpLua.Analyzers ID it replaces
          ward explain <ID>...        one rule: what it catches, why, bad and good code, the fix steps
                                      (takes WD and old AL IDs)
          dotnet build | ward why     after a build: each Ward finding grouped by rule, with its fix once
          ward why <line>...          the same for pasted build lines
          ward check [path] [options] rebuild (Debug, --no-incremental, warnings not as errors) and run `why`
          ward gen [--check]          write descriptors, docs and editorconfig from the catalog
                                      (in the Ward repository; --check exits 1 on drift)
          ward new <Name> [--band N]  add a rule: catalog entry and analyzer skeleton (Ward repository)
          ward version

        Exit codes: 0 done, 1 Ward findings (`why`, `check`) or drift (`gen --check`), 2 bad input,
        3 `check`: the build failed and had no Ward findings.
        """;

    public static int Main(string[] args) {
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
            "check" => Check(rest),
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
        var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        Console.WriteLine($"ward {version} ({Catalog.Rules.Length} rules)");
        return 0;
    }

    private static int Rules() {
        foreach (var rule in Catalog.Rules) {
            var old = rule.OldId.Length > 0 ? $"  (was {rule.OldId})" : "  (new)";
            Console.WriteLine($"{rule.Id}  {Text.Level(rule.Level),-7}  {rule.Title}{old}");
        }

        Console.WriteLine();
        Console.WriteLine("`ward explain <ID>` for one rule; `ward brief` for the do/don't list.");
        return 0;
    }

    private static int Brief() {
        Console.WriteLine("Ward rules for C# you write (a build reports each as a warning; `ward explain <ID>` has the fix):");
        foreach (var rule in Catalog.Rules) {
            Console.WriteLine($"- {rule.Id} {rule.Title}. {Text.FirstSentence(rule.Fix[0])}");
        }

        return 0;
    }

    private static int Explain(string[] ids) {
        if (ids.Length == 0) {
            Console.Error.WriteLine("ward explain: name a rule, such as `ward explain WD2002` or `ward explain AL1305`.");
            return 2;
        }

        var status = 0;
        for (var i = 0; i < ids.Length; i++) {
            if (i > 0) {
                Console.WriteLine();
            }

            var id = ids[i].Trim().TrimEnd(':', ',');
            if (Catalog.Find(id) is { } rule) {
                Console.Out.Write(Text.Explain(rule, id));
            } else if (Catalog.FindDropped(id) is { } dropped) {
                Console.WriteLine($"{id.ToUpperInvariant()} is not in Ward: {dropped.Reason}");
                Console.WriteLine($"Its source is in {Catalog.SourceCommit}. Treat a finding of it as that package's, not Ward's.");
            } else {
                Console.Error.WriteLine($"ward explain: no rule '{id}'. `ward rules` lists them.");
                status = 2;
            }
        }

        return status;
    }

    // A build line: path(line,col): warning WD1001: message [project]
    [GeneratedRegex(@"^(?<path>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<sev>warning|error)\s+(?<id>[A-Z]{2,}\d{3,5}):\s*(?<msg>.*?)(?:\s+\[[^\]]+\])?\s*$")]
    private static partial Regex BuildLine();

    private static int Why(string[] args) {
        if (args.Length == 0 && !Console.IsInputRedirected) {
            Console.Error.WriteLine("ward why: pipe a build into it (`dotnet build 2>&1 | ward why`) or pass the lines as arguments. `ward check` builds and reads in one step.");
            return 2;
        }

        var lines = new List<string>();
        if (args.Length > 0) {
            lines.AddRange(string.Join(' ', args).Split('\n'));
        }

        if (Console.IsInputRedirected) {
            while (Console.In.ReadLine() is { } line) {
                lines.Add(line);
            }
        }

        return Report(lines);
    }

    /// <summary>`ward check [project or solution] [build options]`: a full build, read by <see cref="Report"/>.</summary>
    private static int Check(string[] args) {
        // An incremental build prints no warnings for a project that is up to date, so a second
        // `dotnet build | ward why` reads as clean. Warnings as errors would stop dependent projects
        // from building and hide their findings.
        string[] build = ["build", .. args, "--no-incremental", "-c", "Debug", "-p:TreatWarningsAsErrors=false", "-clp:NoSummary", "-nologo"];
        Console.Error.WriteLine($"ward check: dotnet {string.Join(' ', build)}");
        var start = new System.Diagnostics.ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in build) {
            start.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var lines = new List<string>();
        while (process.StandardOutput.ReadLine() is { } line) {
            lines.Add(line);
        }

        process.WaitForExit();
        lines.AddRange(errors.Result.Split('\n'));
        var failed = lines.Where(static line => line.Contains(": error ", StringComparison.Ordinal))
            .Select(static line => Text.RelativePath(line.Trim()))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Console.Error.WriteLine(process.ExitCode == 0 ? "ward check: build succeeded." : $"ward check: build failed (exit {process.ExitCode}, {failed.Count} distinct error line(s)); Ward findings below come from the projects that compiled.");
        foreach (var line in failed.Take(10)) {
            Console.Error.WriteLine($"  {line}");
        }
        var status = Report(lines);
        return process.ExitCode != 0 && status == 0 ? 3 : status;
    }

    private static int Report(List<string> lines) {
        var findings = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var otherIds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in lines) {
            var match = BuildLine().Match(raw.Trim());
            if (!match.Success) {
                continue;
            }

            var id = match.Groups["id"].Value;
            var rule = Catalog.Find(id);
            if (rule is null) {
                otherIds[id] = otherIds.GetValueOrDefault(id) + 1;
                continue;
            }

            var where = $"{Text.RelativePath(match.Groups["path"].Value)}:{match.Groups["line"].Value}  {Text.StripHint(match.Groups["msg"].Value)}";
            if (!findings.TryGetValue(rule.Id, out var set)) {
                set = new SortedSet<string>(StringComparer.Ordinal);
                findings[rule.Id] = set;
            }

            set.Add(where);
        }

        if (findings.Count == 0) {
            Console.WriteLine("No Ward findings in the input. An incremental build prints no warnings for a project that is up to date; `ward check` rebuilds.");
        }

        foreach (var rule in Catalog.Rules) {
            if (!findings.TryGetValue(rule.Id, out var places)) {
                continue;
            }

            var count = places.Count == 1 ? "1 place" : $"{places.Count} places";
            var old = rule.OldId.Length > 0 ? $", was {rule.OldId}" : "";
            Console.WriteLine($"{rule.Id} {rule.Title} ({count}{old})");
            foreach (var place in places) {
                Console.WriteLine($"  {place}");
            }

            Console.WriteLine("  Fix:");
            for (var i = 0; i < rule.Fix.Length; i++) {
                Console.WriteLine($"    {i + 1}. {rule.Fix[i]}");
            }

            Console.WriteLine($"  Leave alone: {rule.Silent}");
            Console.WriteLine($"  Bad and good code: ward explain {rule.Id}");
            Console.WriteLine();
        }

        if (otherIds.Count > 0) {
            Console.WriteLine("Not Ward's (no fix text here): " + string.Join(", ", otherIds.Select(static p => $"{p.Key} x{p.Value}")));
        }

        return findings.Count > 0 ? 1 : 0;
    }
}
