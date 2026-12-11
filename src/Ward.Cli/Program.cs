using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Ward.Cli;

internal static partial class Program {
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

        Exit codes: 0 done, 1 Ward findings (`why`, `check`) or drift (`gen --check`), 2 bad input;
        `check`: 0 only when Ward ran and found nothing, 3 build failed without Ward findings, 4 with
        them, 5 build succeeded but Ward ran on no project (no WD0000 line).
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
            var old = rule.OldId.Length > 0 ? $"  [ANcpLua.Analyzers {rule.OldId}]" : "";
            Console.WriteLine($"{rule.Id}  {Text.Level(rule.Level),-7}  {rule.Title}{old}");
        }

        Console.WriteLine();
        Console.WriteLine("`ward explain <ID>` for one rule; `ward brief` for the do/don't list.");
        return 0;
    }

    private static int Brief() {
        Console.WriteLine("Ward rules for C# you write. A build reports each as a warning; `ward explain <ID>` has bad and good code.");
        foreach (var rule in Catalog.Rules) {
            Console.WriteLine($"- {rule.Id} {rule.Title}");
            Console.WriteLine($"  reports: {Text.FirstSentence(rule.Catches)}");
            Console.WriteLine($"  instead: {Text.FirstSentence(rule.Fix[0])}");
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
    [GeneratedRegex(@"^(?<path>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<sev>warning|error)\s+(?<id>[A-Z]{2,}\d{3,5}):\s*(?<msg>.*?)(?:\s+\[(?<project>[^\]]+)\])?\s*$")]
    private static partial Regex BuildLine();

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

        // Lines as arguments, or else stdin. An agent's shell often leaves stdin open without writing to
        // it, and 0.1.0 read it after the arguments, so `ward why "<line>"` waited there for good (the
        // 2026-12-11 debunk).
        var lines = new List<string>();
        if (args.Length > 0) {
            lines.AddRange(string.Join(' ', args).Split('\n'));
        } else {
            while (Console.In.ReadLine() is { } line) {
                lines.Add(line);
            }
        }

        return Report(lines, skipTests) > 0 ? 1 : 0;
    }

    // An assembly name may hold spaces; a project the regex missed would read as "Ward did not run" (exit 5).
    [GeneratedRegex(@"warning WD0000: Ward ran on (?<project>.+?) \((?<files>\d+) files\)")]
    private static partial Regex RanLine();

    [GeneratedRegex(@"\[(?<project>[^\]]+\.(?:cs|es|fs|vb)proj)\]\s*$")]
    private static partial Regex ProjectSuffix();

    /// <summary>`ward check [project or solution] [build options]`: a full build, read by <see cref="Report"/>.</summary>
    private static int Check(string[] args) {
        if (args.Contains("--help") || args.Contains("-h")) {
            return Help();
        }

        var skipTests = args.Contains("--skip-tests");
        args = [.. args.Where(static arg => arg != "--skip-tests")];

        // An incremental build prints no warnings for a project that is up to date, so a second
        // `dotnet build | ward why` reads as clean. Warnings as errors would stop dependent projects
        // from building and hide their findings.
        string[] build = ["build", .. args, "--no-incremental", "-c", "Debug", "-p:TreatWarningsAsErrors=false", "-p:WardCheck=true", "-clp:NoSummary", "-nologo"];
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
            .Select(static line => line.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var projects = failed.Select(static line => ProjectSuffix().Match(line))
            .Where(static match => match.Success)
            .Select(static match => Path.GetFileName(match.Groups["project"].Value))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (process.ExitCode == 0) {
            Console.Error.WriteLine("ward check: build succeeded.");
        } else {
            Console.Error.WriteLine($"ward check: build FAILED (exit {process.ExitCode}). Projects with errors: {(projects.Count == 0 ? "see the lines below" : string.Join(", ", projects))}. Their code and the code of projects that depend on them was not analyzed.");
            foreach (var line in failed.Take(10)) {
                Console.Error.WriteLine($"  {Text.RelativePath(line)}");
            }
        }

        var ran = lines.Select(static line => RanLine().Match(line))
            .Where(static match => match.Success)
            .Select(static match => (Project: match.Groups["project"].Value, Files: int.Parse(match.Groups["files"].Value, System.Globalization.CultureInfo.InvariantCulture)))
            .Distinct()
            .ToList();
        Console.WriteLine(ran.Count == 0
            ? "Ward did not run: no compiled project reported WD0000, so none references ANcpLua.Ward 0.0.3 or later and nothing was checked (README, \"Use\"). Exit 5."
            : $"Ward ran on {ran.Count} project(s), {ran.Sum(static entry => entry.Files)} files.");
        var findings = Report(lines, skipTests, rebuilt: true);

        // Exit 0 says Ward ran and found nothing. Until 0.1.0 a build without the analyzer exited 0 too,
        // and a script that reads only the exit code took "not checked" for clean (the 2026-12-11 debunk).
        return (process.ExitCode == 0, findings > 0, ran.Count > 0) switch {
            (true, false, true) => 0,
            (true, true, _) => 1,
            (true, false, false) => 5,
            (false, false, _) => 3,
            (false, true, _) => 4,
        };
    }

    /// <summary>Prints the findings grouped by rule, source projects first; returns how many it printed.</summary>
    private static int Report(List<string> lines, bool skipTests, bool rebuilt = false) {
        // Source projects before test projects, then by path and line number (a text sort put :24 after :237).
        var findings = new Dictionary<string, SortedSet<(bool Test, string Path, int Line, string Place)>>(StringComparer.Ordinal);
        var otherIds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var projects = new Dictionary<string, bool?>(StringComparer.Ordinal);
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in lines) {
            var match = BuildLine().Match(raw.Trim());
            if (!match.Success) {
                continue;
            }

            var id = match.Groups["id"].Value;
            var rule = Catalog.Find(id);
            if (rule is null) {
                if (id != "WD0000") {
                    otherIds[id] = otherIds.GetValueOrDefault(id) + 1;
                }

                continue;
            }

            var path = Text.RelativePath(match.Groups["path"].Value);
            var where = $"{path}:{match.Groups["line"].Value}  {Text.StripHint(match.Groups["msg"].Value)}";
            bool? isTest = null;
            if (TestProjects.ProjectPath(match.Groups["project"].Value) is { } project) {
                if (!projects.TryGetValue(project, out isTest)) {
                    isTest = TestProjects.IsTestProject(project);
                    projects[project] = isTest;
                }
            }

            if (isTest is null) {
                unknown.Add(where);
            }

            var test = isTest == true;
            if (!findings.TryGetValue(rule.Id, out var set)) {
                set = [];
                findings[rule.Id] = set;
            }

            if (test && skipTests) {
                skipped.Add(where);
                continue;
            }

            set.Add((test, path, int.Parse(match.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture), where));
        }

        foreach (var key in findings.Where(static pair => pair.Value.Count == 0).Select(static pair => pair.Key).ToList()) {
            findings.Remove(key);
        }

        var total = findings.Values.Sum(static set => set.Count);
        var inTests = findings.Values.Sum(static set => set.Count(static entry => entry.Test));
        if (total == 0) {
            Console.WriteLine(rebuilt
                ? "No Ward findings."
                : "No Ward findings in the input. An incremental build prints no warnings for a project that is up to date; `ward check` rebuilds.");
        } else {
            var split = skipTests ? $"{skipped.Count} in test projects skipped" : $"{total - inTests} in source projects, {inTests} in test projects; --skip-tests hides those";
            Console.WriteLine($"Ward: {total} finding(s) of {findings.Count} rule(s) ({split}).");
            Console.WriteLine();
        }

        if (skipTests && unknown.Count > 0) {
            Console.WriteLine($"{unknown.Count} finding(s) name no project file Ward could read (the `[...proj]` at the end of a build line), so --skip-tests kept them.");
            Console.WriteLine();
        }

        foreach (var rule in Catalog.Rules) {
            if (!findings.TryGetValue(rule.Id, out var places)) {
                continue;
            }

            Console.WriteLine($"{rule.Id} {rule.Title} ({(places.Count == 1 ? "1 place" : $"{places.Count} places")})");
            foreach (var (_, _, _, place) in places) {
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

        return total;
    }
}
