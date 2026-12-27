using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Fprog;

namespace Ward.Cli.Core;

[Fprog.FunctionalCore]
internal sealed record WhyReport(string Output, int FindingCount);

[Fprog.FunctionalCore]
internal sealed record WhyOptions(bool ShowHelp, bool SkipTests, EquatableArray<string> Lines);

[Fprog.FunctionalCore]
internal sealed record CheckOptions(bool ShowHelp, bool SkipTests, EquatableArray<string> BuildArgs);

[Fprog.FunctionalCore]
internal static partial class BuildAnalysis {
    private sealed record FindingPlace(bool Test, string Path, int Line, int Column, string Place);

    private static IComparer<FindingPlace> CreatePlaceComparer() =>
        Comparer<FindingPlace>.Create(static (left, right) => {
            var testOrder = left.Test.CompareTo(right.Test);
            if (testOrder != 0) return testOrder;
            var pathOrder = StringComparer.Ordinal.Compare(left.Path, right.Path);
            if (pathOrder != 0) return pathOrder;
            var lineOrder = left.Line.CompareTo(right.Line);
            if (lineOrder != 0) return lineOrder;
            var colOrder = left.Column.CompareTo(right.Column);
            return colOrder != 0 ? colOrder : StringComparer.Ordinal.Compare(left.Place, right.Place);
        });

    [GeneratedRegex(@"(?:\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B\[[0-?]*[ -/]*[@-~])", RegexOptions.CultureInvariant)]
    private static partial Regex AnsiEscape();

    [GeneratedRegex(@"^(?:\d+(?::\d+)?>\s*)?(?<path>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<sev>warning|error)\s+(?<id>[A-Za-z]{1,12}\d{3,5}):\s*(?<msg>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex BuildLine();

    [GeneratedRegex(@"^(?:\d+(?::\d+)?>\s*)?(?:CSC|csc|vbc|fsc)\s*:\s*(?:warning|error)\s+WD0000:\s+Ward ran on (?<project>.+) \((?<files>\d+) files\)", RegexOptions.CultureInvariant)]
    private static partial Regex RanLine();

    [GeneratedRegex(@"^(?:\d+(?::\d+)?>\s*)?(?:(?:[A-Za-z]:)?[^:\r\n]+?\(\d+,\d+(?:,\d+,\d+)?\)|(?:[A-Za-z]:)?[^:\r\n]+?)\s*:\s*error\s+[A-Za-z]+\d+:", RegexOptions.CultureInvariant)]
    private static partial Regex StructuredErrorLine();

    private static string CleanLine(string raw) {
        var trimmed = raw.Trim();
        return trimmed.IndexOf('\x1B') >= 0 ? AnsiEscape().Replace(trimmed, "").Trim() : trimmed;
    }

    private static (string Text, Option<string> Project) SplitProjectSuffix(string line) {
        if (!line.EndsWith(']')) {
            return (line, new None());
        }

        var depth = 0;
        var open = -1;
        for (var i = line.Length - 1; i >= 0; i--) {
            var c = line[i];
            if (c == ']') {
                depth++;
            } else if (c == '[') {
                depth--;
                if (depth == 0) {
                    open = i;
                    break;
                }
            }
        }

        var prev = open - 1;
        var start = open + 1;
        var end = line.Length - 1;
        if (prev >= 0 && prev < line.Length && char.IsWhiteSpace(line[prev]) &&
            start >= 0 && end >= start && end <= line.Length &&
            open >= 0 && open <= line.Length) {
            var candidate = line[start..end];
            return TestProjectRules.ProjectPath(candidate) switch {
                Some<string> project => (line[..open].TrimEnd(), new Some<string>(project.Value)),
                None => (line, new None()),
            };
        }

        return (line, new None());
    }

    public static Result<WhyOptions, string> ParseWhyArgs(ImmutableArray<string> args) {
        var skipTests = false;
        var literal = false;
        var lines = ImmutableArray.CreateBuilder<string>();
        foreach (var arg in args) {
            if (!literal) {
                if (arg == "--") {
                    literal = true;
                    continue;
                }

                if (arg is "--help" or "-h") {
                    return new Ok<WhyOptions>(new(ShowHelp: true, SkipTests: false, Lines: []));
                }

                if (arg == "--skip-tests") {
                    skipTests = true;
                    continue;
                }

                if ((arg.StartsWith("--", StringComparison.Ordinal) || (lines.Count == 0 && arg.StartsWith('-'))) &&
                    !BuildLine().IsMatch(arg.Trim())) {
                    return new Error<string>($"ward why: unknown option '{arg}'. Use `ward why [--skip-tests] [--] [<line>...]`.\n");
                }
            }

            lines.Add(arg);
        }

        return new Ok<WhyOptions>(new(ShowHelp: false, SkipTests: skipTests, Lines: lines.ToImmutable()));
    }

    public static CheckOptions ParseCheckArgs(ImmutableArray<string> args) {
        var skipTests = false;
        var before = ImmutableArray.CreateBuilder<string>();
        var after = ImmutableArray.CreateBuilder<string>();
        var seenDashDash = false;
        var hasConfig = false;
        var hasNoIncremental = false;
        var hasNoLogo = false;

        var expectConfigValue = false;
        foreach (var arg in args) {
            if (!seenDashDash) {
                if (expectConfigValue) {
                    expectConfigValue = false;
                    if (arg == "--") {
                        seenDashDash = true;
                        after.Add(arg);
                    } else {
                        hasConfig = true;
                        before.Add(arg);
                    }

                    continue;
                }

                if (arg == "--") {
                    seenDashDash = true;
                    after.Add(arg);
                    continue;
                }

                if (arg is "--help" or "-h") {
                    return new(ShowHelp: true, SkipTests: false, BuildArgs: []);
                }

                if (arg == "--skip-tests") {
                    skipTests = true;
                    continue;
                }

                if (arg is "-c" or "--configuration") {
                    before.Add(arg);
                    expectConfigValue = true;
                    continue;
                }

                if (IsConfigurationArg(arg)) {
                    hasConfig = true;
                } else if (arg == "--no-incremental") {
                    hasNoIncremental = true;
                } else if (arg is "-nologo" or "--nologo" or "/nologo") {
                    hasNoLogo = true;
                }

                before.Add(arg);
            } else {
                after.Add(arg);
            }
        }

        var build = ImmutableArray.CreateBuilder<string>();
        build.Add("build");
        build.AddRange(before);
        if (!hasNoIncremental) {
            build.Add("--no-incremental");
        }

        if (!hasConfig) {
            build.Add("-c");
            build.Add("Debug");
        }

        build.Add("-p:TreatWarningsAsErrors=false");
        build.Add("-p:CodeAnalysisTreatWarningsAsErrors=false");
        build.Add("-p:WardCheck=true");
        build.Add("-clp:NoSummary");
        if (!hasNoLogo) {
            build.Add("-nologo");
        }

        build.AddRange(after);
        return new(ShowHelp: false, SkipTests: skipTests, BuildArgs: build.ToImmutable());
    }

    private static bool IsConfigurationArg(string arg) {
        if (arg.StartsWith("-c:", StringComparison.Ordinal) ||
            arg.StartsWith("-c=", StringComparison.Ordinal) ||
            arg.StartsWith("--configuration:", StringComparison.Ordinal) ||
            arg.StartsWith("--configuration=", StringComparison.Ordinal)) {
            return true;
        }

        var prefixLen = arg switch {
            _ when arg.StartsWith("-p:", StringComparison.OrdinalIgnoreCase) => 3,
            _ when arg.StartsWith("/p:", StringComparison.OrdinalIgnoreCase) => 3,
            _ when arg.StartsWith("--property:", StringComparison.OrdinalIgnoreCase) => 11,
            _ when arg.StartsWith("/property:", StringComparison.OrdinalIgnoreCase) => 10,
            _ => -1,
        };
        if (prefixLen < 0 || prefixLen > arg.Length) {
            return false;
        }

        foreach (var segment in arg[prefixLen..].Split(';')) {
            if (segment.TrimStart().StartsWith("Configuration=", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }

        return false;
    }

    public static ImmutableArray<string> SplitArgumentLines(ImmutableArray<string> args) {
        if (args.IsEmpty) {
            return [];
        }

        var lines = ImmutableArray.CreateBuilder<string>();
        var separateArgs = args.Length > 1 && args.Any(static arg =>
            arg.Split('\n').Any(static line => BuildLine().IsMatch(CleanLine(line))));
        if (separateArgs) {
            foreach (var arg in args) {
                lines.AddRange(arg.Split('\n'));
            }
        } else {
            lines.AddRange(string.Join(" ", args).Split('\n'));
        }

        return lines.ToImmutable();
    }

    public static ImmutableArray<string> ExtractProjectPaths(ImmutableArray<string> lines) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = ImmutableArray.CreateBuilder<string>();
        foreach (var raw in lines) {
            var (body, projectOpt) = SplitProjectSuffix(CleanLine(raw));
            var match = BuildLine().Match(body);
            if (!match.Success || !Catalog.FindById(match.Groups["id"].Value).IsSome) {
                continue;
            }

            switch (projectOpt) {
                case Some<string> project when seen.Add(project.Value):
                    result.Add(project.Value);
                    break;
                case Some<string> or None:
                    break;
            }
        }

        return result.ToImmutable();
    }

    public static WhyReport RenderWhyReport(
        ImmutableArray<string> lines,
        string currentDirectory,
        bool skipTests,
        bool rebuilt,
        ImmutableDictionary<string, bool> projectIsTest) {
        var placeComparer = CreatePlaceComparer();
        var findings = new Dictionary<string, SortedSet<FindingPlace>>(StringComparer.Ordinal);
        var otherSeen = new HashSet<string>(StringComparer.Ordinal);
        var otherIds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in lines) {
            var (body, projectOpt) = SplitProjectSuffix(CleanLine(raw));
            var match = BuildLine().Match(body);
            if (!match.Success) {
                continue;
            }

            var id = match.Groups["id"].Value;
            switch (Catalog.FindById(id)) {
                case None:
                    if (id != "WD0000") {
                        var otherKey = string.Create(CultureInfo.InvariantCulture,
                            $"{id}\0{match.Groups["path"].Value}\0{match.Groups["line"].Value}\0{match.Groups["col"].Value}\0{match.Groups["msg"].Value}");
                        if (otherSeen.Add(otherKey)) {
                            otherIds[id] = otherIds.GetValueOrDefault(id) + 1;
                        }
                    }
                    break;
                case Some<Rule> found:
                    var rule = found.Value;
                    var path = Text.RelativePath(match.Groups["path"].Value, currentDirectory);
                    var lineText = match.Groups["line"].Value;
                    var colText = match.Groups["col"].Value;
                    var where = $"{path}:{lineText}  {Text.StripHint(match.Groups["msg"].Value)}";
                    var uniqueSite = $"{rule.Id}:{path}:{lineText}:{colText}  {Text.StripHint(match.Groups["msg"].Value)}";
                    var test = false;
                    switch (projectOpt) {
                        case Some<string> project when projectIsTest.TryGetValue(project.Value, out var knownIsTest):
                            test = knownIsTest;
                            break;
                        case Some<string> or None:
                            unknown.Add(uniqueSite);
                            break;
                    }

                    if (test && skipTests) {
                        skipped.Add(uniqueSite);
                        break;
                    }

                    if (!findings.TryGetValue(rule.Id, out var set)) {
                        set = new SortedSet<FindingPlace>(placeComparer);
                        findings[rule.Id] = set;
                    }

                    var lineNumber = int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLine) ? parsedLine : 0;
                    var colNumber = int.TryParse(colText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCol) ? parsedCol : 0;
                    set.Add(new FindingPlace(test, path, lineNumber, colNumber, where));
                    break;
            }
        }

        var output = new StringBuilder();
        var total = findings.Values.Sum(static set => set.Count);
        var inTests = findings.Values.Sum(static set => set.Count(static entry => entry.Test));
        if (total == 0) {
            if (skipTests && skipped.Count > 0) {
                output.Append(rebuilt
                    ? string.Create(CultureInfo.InvariantCulture, $"No Ward findings ({skipped.Count} in test projects skipped).\n")
                    : string.Create(CultureInfo.InvariantCulture, $"No Ward findings in source projects ({skipped.Count} in test projects skipped).\n"));
            } else {
                output.Append(rebuilt
                    ? "No Ward findings.\n"
                    : "No Ward findings in the input. An incremental build prints no warnings for a project that is up to date; `ward check` rebuilds.\n");
            }
        } else {
            var split = skipTests
                ? string.Create(CultureInfo.InvariantCulture, $"{skipped.Count} in test projects skipped")
                : string.Create(CultureInfo.InvariantCulture, $"{total - inTests} in source projects, {inTests} in test projects; --skip-tests hides those");
            output.Append(string.Create(CultureInfo.InvariantCulture, $"Ward: {total} finding(s) of {findings.Count} rule(s) ({split}).\n\n"));
        }

        if (skipTests && unknown.Count > 0) {
            output.Append(string.Create(CultureInfo.InvariantCulture, $"{unknown.Count} finding(s) name no project file Ward could read (the `[...proj]` at the end of a build line), so --skip-tests kept them.\n\n"));
        }

        foreach (var rule in Catalog.Rules) {
            if (!findings.TryGetValue(rule.Id, out var places)) {
                continue;
            }

            var countLabel = places.Count == 1
                ? "1 place"
                : string.Create(CultureInfo.InvariantCulture, $"{places.Count} places");
            output.Append(string.Create(CultureInfo.InvariantCulture, $"{rule.Id} {rule.Title} ({countLabel})\n"));
            foreach (var entry in places) {
                output.Append(string.Create(CultureInfo.InvariantCulture, $"  {entry.Place}\n"));
            }

            output.Append("  Fix:\n");
            output.Append(Text.FormatFixSteps(rule, "    "));
            output.Append(string.Create(CultureInfo.InvariantCulture, $"  Leave alone: {rule.Silent}\n"));
            output.Append(string.Create(CultureInfo.InvariantCulture, $"  Bad and good code: ward explain {rule.Id}\n\n"));
        }

        if (otherIds.Count > 0) {
            output.Append("Not Ward's (no fix text here): ")
                .Append(string.Join(", ", otherIds.Select(static p => string.Create(CultureInfo.InvariantCulture, $"{p.Key} x{p.Value}"))))
                .Append('\n');
        }

        return new(output.ToString(), total);
    }

    public static CommandOutput SummarizeCheck(
        ImmutableArray<string> lines,
        int buildExitCode,
        string currentDirectory,
        bool skipTests,
        ImmutableDictionary<string, bool> projectIsTest) {
        var error = new StringBuilder();
        if (buildExitCode == 0) {
            error.Append("ward check: build succeeded.\n");
        } else {
            var cleaned = lines.Select(static line => CleanLine(line)).ToImmutableArray();
            var failed = cleaned
                .Where(static line => StructuredErrorLine().IsMatch(line) &&
                    !(BuildLine().Match(SplitProjectSuffix(line).Text) is { Success: true } m &&
                      m.Groups["sev"].Value == "warning"))
                .Distinct(StringComparer.Ordinal)
                .ToImmutableArray();
            if (failed.IsEmpty) {
                failed = cleaned
                    .Where(static line => line.Length > 0 && !BuildLine().IsMatch(SplitProjectSuffix(line).Text) && !RanLine().IsMatch(line))
                    .Distinct(StringComparer.Ordinal)
                    .ToImmutableArray();
            }

            var projects = failed
                .Select(static line => SplitProjectSuffix(line).Project)
                .Select(static path => path switch {
                    Some<string> some => FileNameOf(some.Value),
                    None => "",
                })
                .Where(static name => name.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToImmutableArray();

            var projectSummary = projects.IsEmpty ? "see the lines below" : string.Join(", ", projects);
            error.Append(string.Create(CultureInfo.InvariantCulture,
                $"ward check: build FAILED (exit {buildExitCode}). Projects with errors: {projectSummary}. Their code and the code of projects that depend on them was not analyzed.\n"));
            foreach (var line in failed.Take(10)) {
                error.Append(string.Create(CultureInfo.InvariantCulture, $"  {Text.RelativePath(line, currentDirectory)}\n"));
            }
        }

        var ranFilesByProject = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var raw in lines) {
            var (body, projectOpt) = SplitProjectSuffix(CleanLine(raw));
            var match = RanLine().Match(body);
            if (!match.Success) {
                continue;
            }

            var files = int.TryParse(match.Groups["files"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            var key = projectOpt switch {
                Some<string> path => path.Value,
                None => match.Groups["project"].Value,
            };
            if (!ranFilesByProject.TryGetValue(key, out var existing) || files > existing) {
                ranFilesByProject[key] = files;
            }
        }

        var ranCount = ranFilesByProject.Count;
        var ranFiles = ranFilesByProject.Values.Sum();

        var report = RenderWhyReport(lines, currentDirectory, skipTests, rebuilt: true, projectIsTest);
        var exitCode = (buildExitCode == 0, report.FindingCount > 0, ranCount > 0) switch {
            (true, false, true) => 0,
            (true, true, _) => 1,
            (true, false, false) => 5,
            (false, false, _) => 3,
            (false, true, _) => 4,
        };

        var output = new StringBuilder();
        if (ranCount > 0) {
            output.Append(string.Create(CultureInfo.InvariantCulture, $"Ward ran on {ranCount} project(s), {ranFiles} files.\n"));
        } else if (exitCode == 5) {
            output.Append("Ward did not run: no compiled project reported WD0000 (none references ANcpLua.Ward, or <Ward>off</Ward> / NoWarn suppressed WD0000; see README, \"Use\"). Exit 5.\n");
        } else if (buildExitCode != 0) {
            output.Append("Ward did not run on any compiled project before the build failed.\n");
        }

        output.Append(report.Output);
        return new(output.ToString(), error.ToString(), exitCode);
    }

    private static string FileNameOf(string path) {
        var sep = path.LastIndexOfAny(['/', '\\']);
        return sep >= 0 && sep + 1 < path.Length ? path[(sep + 1)..] : path;
    }
}
