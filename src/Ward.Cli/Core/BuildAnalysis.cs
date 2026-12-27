using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ward;

namespace Ward.Cli.Core;

[Ward.FunctionalCore]
internal sealed record DiagnosticRecord(
    string Id,
    string Severity,
    string Message,
    string Path,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    Option<string> Project);

[Ward.FunctionalCore]
internal sealed record RanRecord(string AssemblyName, int Files, Option<string> Project);

[Ward.FunctionalCore]
internal sealed record FindingEntry(
    string RuleId,
    string Severity,
    string Path,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    string Message,
    Option<string> Project,
    bool IsTest);

[Ward.FunctionalCore]
internal sealed record RuleGroup(
    string RuleId,
    string Title,
    string Severity,
    EquatableArray<FindingEntry> Findings,
    EquatableArray<string> Fix,
    string LeaveAlone);

[Ward.FunctionalCore]
internal sealed record WhyReport(
    string Output,
    int FindingCount,
    int SourceCount,
    int TestCount,
    int SkippedTestCount,
    int UnknownProjectCount,
    EquatableArray<RuleGroup> Rules,
    ImmutableSortedDictionary<string, int> OtherDiagnostics) {
    public bool Equals(WhyReport? other) =>
        other is not null &&
        Output == other.Output &&
        FindingCount == other.FindingCount &&
        SourceCount == other.SourceCount &&
        TestCount == other.TestCount &&
        SkippedTestCount == other.SkippedTestCount &&
        UnknownProjectCount == other.UnknownProjectCount &&
        Rules.Equals(other.Rules) &&
        OtherDiagnostics.Count == other.OtherDiagnostics.Count &&
        OtherDiagnostics.SequenceEqual(other.OtherDiagnostics);

    public override int GetHashCode() {
        var hash = new HashCode();
        hash.Add(Output, StringComparer.Ordinal);
        hash.Add(FindingCount);
        hash.Add(SourceCount);
        hash.Add(TestCount);
        hash.Add(SkippedTestCount);
        hash.Add(UnknownProjectCount);
        hash.Add(Rules);
        foreach (var (id, count) in OtherDiagnostics) {
            hash.Add(id, StringComparer.Ordinal);
            hash.Add(count);
        }

        return hash.ToHashCode();
    }
}

[Ward.FunctionalCore]
internal sealed record CheckReport(
    string Output,
    string Error,
    int ExitCode,
    bool BuildSucceeded,
    int ProjectsAnalyzed,
    int FilesAnalyzed,
    string Source,
    WhyReport Why,
    EquatableArray<string> BuildErrors);

[Ward.FunctionalCore]
internal sealed record WhyOptions(bool ShowHelp, bool SkipTests, bool Json, EquatableArray<string> Lines);

[Ward.FunctionalCore]
internal sealed record CheckOptions(bool ShowHelp, bool SkipTests, bool Json, bool HasCustomTargets, EquatableArray<string> BuildArgs);

[Ward.FunctionalCore]
internal static partial class BuildAnalysis {
    private sealed record FindingPlace(FindingEntry Entry, string Place);

    private static IComparer<FindingPlace> CreatePlaceComparer() =>
        Comparer<FindingPlace>.Create(static (left, right) => {
            var testOrder = left.Entry.IsTest.CompareTo(right.Entry.IsTest);
            if (testOrder != 0) return testOrder;
            var pathOrder = StringComparer.Ordinal.Compare(left.Entry.Path, right.Entry.Path);
            if (pathOrder != 0) return pathOrder;
            var lineOrder = left.Entry.Line.CompareTo(right.Entry.Line);
            if (lineOrder != 0) return lineOrder;
            var colOrder = left.Entry.Column.CompareTo(right.Entry.Column);
            return colOrder != 0 ? colOrder : StringComparer.Ordinal.Compare(left.Place, right.Place);
        });

    [GeneratedRegex(@"(?:\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B\[[0-?]*[ -/]*[@-~])", RegexOptions.CultureInvariant)]
    private static partial Regex AnsiEscape();

    [GeneratedRegex(@"^(?:\d+(?::\d+)?>\s*)?(?<path>.+?)\((?<line>\d+),(?<col>\d+)(?:,(?<endLine>\d+),(?<endCol>\d+))?\):\s*(?<sev>warning|error)\s+(?<id>[A-Za-z]{1,12}\d{3,5}):\s*(?<msg>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex BuildLine();

    [GeneratedRegex(@"^(?:\d+(?::\d+)?>\s*)?(?:CSC|csc|vbc|fsc)\s*:\s*(?:warning|error)\s+WD0000:\s+Ward ran on (?<project>.+) \((?<files>\d+) files\)", RegexOptions.CultureInvariant)]
    private static partial Regex RanLine();

    [GeneratedRegex(@"^Ward ran on (?<project>.+) \((?<files>\d+) files\)", RegexOptions.CultureInvariant)]
    private static partial Regex RanMessage();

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

    public static Option<RanRecord> ParseRanMessage(string message, Option<string> project) {
        var match = RanMessage().Match(message.Trim());
        if (!match.Success) {
            return new None();
        }

        var files = int.TryParse(match.Groups["files"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        return new Some<RanRecord>(new(match.Groups["project"].Value, files, project));
    }

    public static Result<WhyOptions, string> ParseWhyArgs(ImmutableArray<string> args) {
        var skipTests = false;
        var json = false;
        var literal = false;
        var lines = ImmutableArray.CreateBuilder<string>();
        foreach (var arg in args) {
            if (!literal) {
                if (arg == "--") {
                    literal = true;
                    continue;
                }

                if (arg is "--help" or "-h") {
                    return new Ok<WhyOptions>(new(ShowHelp: true, SkipTests: false, Json: false, Lines: []));
                }

                if (arg == "--skip-tests") {
                    skipTests = true;
                    continue;
                }

                if (arg == "--json") {
                    json = true;
                    continue;
                }

                if ((arg.StartsWith("--", StringComparison.Ordinal) || (lines.Count == 0 && arg.StartsWith('-'))) &&
                    !BuildLine().IsMatch(arg.Trim())) {
                    return new Error<string>($"ward why: unknown option '{arg}'. Use `ward why [--skip-tests] [--json] [--] [<line>...]`.\n");
                }
            }

            lines.Add(arg);
        }

        return new Ok<WhyOptions>(new(ShowHelp: false, SkipTests: skipTests, Json: json, Lines: lines.ToImmutable()));
    }

    public static CheckOptions ParseCheckArgs(ImmutableArray<string> args) {
        var skipTests = false;
        var json = false;
        var hasCustomTargets = false;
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
                    return new(ShowHelp: true, SkipTests: false, Json: false, HasCustomTargets: false, BuildArgs: []);
                }

                if (arg == "--skip-tests") {
                    skipTests = true;
                    continue;
                }

                if (arg == "--json") {
                    json = true;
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

                if (SetsProperty(arg, "CustomAfterMicrosoftCommonTargets")) {
                    hasCustomTargets = true;
                }

                before.Add(arg);
            } else {
                if (SetsProperty(arg, "CustomAfterMicrosoftCommonTargets")) {
                    hasCustomTargets = true;
                }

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
        build.Add("-p:MSBuildTreatWarningsAsErrors=false");
        build.Add("-p:WardCheck=true");
        build.Add("-clp:NoSummary");
        if (!hasNoLogo) {
            build.Add("-nologo");
        }

        build.AddRange(after);
        return new(ShowHelp: false, SkipTests: skipTests, Json: json, HasCustomTargets: hasCustomTargets, BuildArgs: build.ToImmutable());
    }

    public static ImmutableArray<string> WithSarifArgs(ImmutableArray<string> buildArgs, string sarifDir, string targetsPath) {
        var extra = ImmutableArray.Create(
            string.Create(CultureInfo.InvariantCulture, $"-p:WardSarifDir={sarifDir}"),
            string.Create(CultureInfo.InvariantCulture, $"-p:CustomAfterMicrosoftCommonTargets={targetsPath}"));
        var result = ImmutableArray.CreateBuilder<string>();
        var inserted = false;
        foreach (var arg in buildArgs) {
            if (!inserted && arg == "--") {
                result.AddRange(extra);
                inserted = true;
            }

            result.Add(arg);
        }

        if (!inserted) {
            result.AddRange(extra);
        }

        return result.ToImmutable();
    }

    private static bool IsConfigurationArg(string arg) =>
        arg.StartsWith("-c:", StringComparison.Ordinal) ||
        arg.StartsWith("-c=", StringComparison.Ordinal) ||
        arg.StartsWith("--configuration:", StringComparison.Ordinal) ||
        arg.StartsWith("--configuration=", StringComparison.Ordinal) ||
        SetsProperty(arg, "Configuration");

    private static bool SetsProperty(string arg, string propertyName) {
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

        var target = propertyName + "=";
        foreach (var segment in arg[prefixLen..].Split(';')) {
            if (segment.TrimStart().StartsWith(target, StringComparison.OrdinalIgnoreCase)) {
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

    public static ImmutableArray<DiagnosticRecord> ParseConsoleDiagnostics(ImmutableArray<string> lines) {
        var result = ImmutableArray.CreateBuilder<DiagnosticRecord>();
        foreach (var raw in lines) {
            var (body, projectOpt) = SplitProjectSuffix(CleanLine(raw));
            var match = BuildLine().Match(body);
            if (!match.Success) {
                continue;
            }

            var lineNumber = int.TryParse(match.Groups["line"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLine) ? parsedLine : 0;
            var colNumber = int.TryParse(match.Groups["col"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCol) ? parsedCol : 0;
            var endLine = match.Groups["endLine"].Success &&
                int.TryParse(match.Groups["endLine"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedEndLine)
                ? parsedEndLine
                : lineNumber;
            var endCol = match.Groups["endCol"].Success &&
                int.TryParse(match.Groups["endCol"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedEndCol)
                ? parsedEndCol
                : colNumber;

            result.Add(new DiagnosticRecord(
                match.Groups["id"].Value,
                match.Groups["sev"].Value,
                match.Groups["msg"].Value,
                match.Groups["path"].Value,
                lineNumber,
                colNumber,
                endLine,
                endCol,
                projectOpt));
        }

        return result.ToImmutable();
    }

    public static ImmutableArray<RanRecord> ParseConsoleRuns(ImmutableArray<string> lines) {
        var result = ImmutableArray.CreateBuilder<RanRecord>();
        foreach (var raw in lines) {
            var (body, projectOpt) = SplitProjectSuffix(CleanLine(raw));
            var match = RanLine().Match(body);
            if (!match.Success) {
                continue;
            }

            var files = int.TryParse(match.Groups["files"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            result.Add(new RanRecord(match.Groups["project"].Value, files, projectOpt));
        }

        return result.ToImmutable();
    }

    public static ImmutableArray<string> ExtractProjectPaths(ImmutableArray<string> lines) =>
        ExtractProjectPaths(ParseConsoleDiagnostics(lines));

    public static ImmutableArray<string> ExtractProjectPaths(ImmutableArray<DiagnosticRecord> diagnostics) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = ImmutableArray.CreateBuilder<string>();
        foreach (var diagnostic in diagnostics) {
            if (!Catalog.FindById(diagnostic.Id).IsSome) {
                continue;
            }

            switch (diagnostic.Project) {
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
        ImmutableDictionary<string, bool> projectIsTest) =>
        RenderWhyReport(ParseConsoleDiagnostics(lines), currentDirectory, skipTests, rebuilt, projectIsTest);

    public static WhyReport RenderWhyReport(
        ImmutableArray<DiagnosticRecord> diagnostics,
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

        foreach (var diagnostic in diagnostics) {
            switch (Catalog.FindById(diagnostic.Id)) {
                case None:
                    if (diagnostic.Id != "WD0000") {
                        var otherKey = string.Create(CultureInfo.InvariantCulture,
                            $"{diagnostic.Id}\0{diagnostic.Path}\0{diagnostic.Line}\0{diagnostic.Column}\0{diagnostic.Message}");
                        if (otherSeen.Add(otherKey)) {
                            otherIds[diagnostic.Id] = otherIds.GetValueOrDefault(diagnostic.Id) + 1;
                        }
                    }

                    break;
                case Some<Rule> found:
                    var rule = found.Value;
                    var path = Text.RelativePath(diagnostic.Path, currentDirectory);
                    var message = Text.StripHint(diagnostic.Message);
                    var where = string.Create(CultureInfo.InvariantCulture, $"{path}:{diagnostic.Line}  {message}");
                    var uniqueSite = string.Create(CultureInfo.InvariantCulture, $"{rule.Id}:{path}:{diagnostic.Line}:{diagnostic.Column}  {message}");
                    var (test, isKnownProject, relativeProject) = diagnostic.Project switch {
                        Some<string> project when projectIsTest.TryGetValue(project.Value, out var knownIsTest) =>
                            (knownIsTest, true, (Option<string>)new Some<string>(Text.RelativePath(project.Value, currentDirectory))),
                        Some<string> project =>
                            (false, false, (Option<string>)new Some<string>(Text.RelativePath(project.Value, currentDirectory))),
                        None => (false, false, (Option<string>)new None()),
                    };
                    if (!isKnownProject) {
                        unknown.Add(uniqueSite);
                    }

                    if (test && skipTests) {
                        skipped.Add(uniqueSite);
                        break;
                    }

                    if (!findings.TryGetValue(rule.Id, out var set)) {
                        set = new SortedSet<FindingPlace>(placeComparer);
                        findings[rule.Id] = set;
                    }

                    var entry = new FindingEntry(
                        rule.Id,
                        diagnostic.Severity,
                        path,
                        diagnostic.Line,
                        diagnostic.Column,
                        diagnostic.EndLine,
                        diagnostic.EndColumn,
                        message,
                        relativeProject,
                        test);
                    set.Add(new FindingPlace(entry, where));
                    break;
            }
        }

        var output = new StringBuilder();
        var total = findings.Values.Sum(static set => set.Count);
        var inTests = findings.Values.Sum(static set => set.Count(static entry => entry.Entry.IsTest));
        var inSource = total - inTests;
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
                : string.Create(CultureInfo.InvariantCulture, $"{inSource} in source projects, {inTests} in test projects; --skip-tests hides those");
            output.Append(string.Create(CultureInfo.InvariantCulture, $"Ward: {total} finding(s) of {findings.Count} rule(s) ({split}).\n\n"));
        }

        if (skipTests && unknown.Count > 0) {
            output.Append(string.Create(CultureInfo.InvariantCulture, $"{unknown.Count} finding(s) name no project file Ward could read (the `[...proj]` at the end of a build line), so --skip-tests kept them.\n\n"));
        }

        var ruleGroups = ImmutableArray.CreateBuilder<RuleGroup>();
        foreach (var rule in Catalog.Rules) {
            if (!findings.TryGetValue(rule.Id, out var places)) {
                continue;
            }

            var groupFindings = places.Select(static place => place.Entry).ToImmutableArray();
            ruleGroups.Add(new RuleGroup(
                rule.Id,
                rule.Title,
                Text.Level(rule.Level),
                groupFindings,
                rule.Fix,
                rule.Silent));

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

        return new(
            output.ToString(),
            total,
            inSource,
            inTests,
            skipped.Count,
            unknown.Count,
            ruleGroups.ToImmutable(),
            ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal).SetItems(otherIds));
    }

    public static CheckReport SummarizeCheck(
        ImmutableArray<string> lines,
        int buildExitCode,
        string currentDirectory,
        bool skipTests,
        ImmutableDictionary<string, bool> projectIsTest) =>
        SummarizeCheck(
            lines,
            ParseConsoleDiagnostics(lines),
            ParseConsoleRuns(lines),
            "console",
            buildExitCode,
            currentDirectory,
            skipTests,
            projectIsTest);

    public static CheckReport SummarizeCheck(
        ImmutableArray<string> consoleLines,
        ImmutableArray<DiagnosticRecord> diagnostics,
        ImmutableArray<RanRecord> runs,
        string source,
        int buildExitCode,
        string currentDirectory,
        bool skipTests,
        ImmutableDictionary<string, bool> projectIsTest) {
        var error = new StringBuilder();
        var buildErrors = ImmutableArray<string>.Empty;
        if (buildExitCode == 0) {
            error.Append("ward check: build succeeded.\n");
        } else {
            var cleaned = consoleLines.Select(static line => CleanLine(line)).ToImmutableArray();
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
            var topErrors = failed.Take(10).Select(line => Text.RelativePath(line, currentDirectory)).ToImmutableArray();
            buildErrors = topErrors;
            foreach (var line in topErrors) {
                error.Append(string.Create(CultureInfo.InvariantCulture, $"  {line}\n"));
            }
        }

        var ranFilesByProject = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var run in runs) {
            var key = run.Project switch {
                Some<string> path => path.Value,
                None => run.AssemblyName,
            };
            if (!ranFilesByProject.TryGetValue(key, out var existing) || run.Files > existing) {
                ranFilesByProject[key] = run.Files;
            }
        }

        var ranCount = ranFilesByProject.Count;
        var ranFiles = ranFilesByProject.Values.Sum();

        var report = RenderWhyReport(diagnostics, currentDirectory, skipTests, rebuilt: true, projectIsTest);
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
        return new(
            output.ToString(),
            error.ToString(),
            exitCode,
            buildExitCode == 0,
            ranCount,
            ranFiles,
            source,
            report,
            buildErrors);
    }

    private static string FileNameOf(string path) {
        var sep = path.LastIndexOfAny(['/', '\\']);
        return sep >= 0 && sep + 1 < path.Length ? path[(sep + 1)..] : path;
    }
}
