using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Fprog;

namespace Ward.Cli.Core;

[Fprog.FunctionalCore]
internal sealed record WhyReport(string Output, int FindingCount);

[Fprog.FunctionalCore]
internal static partial class BuildAnalysis {
    private sealed record FindingPlace(bool Test, string Path, int Line, string Place);

    [GeneratedRegex(@"^(?<path>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s*(?<sev>warning|error)\s+(?<id>[A-Z]{2,}\d{3,5}):\s*(?<msg>.*?)(?:\s+\[(?<project>[^\]]+)\])?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex BuildLine();

    [GeneratedRegex(@"warning WD0000: Ward ran on (?<project>.+?) \((?<files>\d+) files\)", RegexOptions.CultureInvariant)]
    private static partial Regex RanLine();

    [GeneratedRegex(@"\[(?<project>[^\]]+\.(?:cs|es|fs|vb)proj)(?:::[^\]]+)?\]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectSuffix();

    private static IComparer<FindingPlace> CreatePlaceComparer() =>
        Comparer<FindingPlace>.Create(static (left, right) => {
            var testOrder = left.Test.CompareTo(right.Test);
            if (testOrder != 0) return testOrder;
            var pathOrder = StringComparer.Ordinal.Compare(left.Path, right.Path);
            if (pathOrder != 0) return pathOrder;
            var lineOrder = left.Line.CompareTo(right.Line);
            return lineOrder != 0 ? lineOrder : StringComparer.Ordinal.Compare(left.Place, right.Place);
        });

    public static ImmutableArray<string> SplitArgumentLines(ImmutableArray<string> args) {
        if (args.IsEmpty) {
            return [];
        }

        var lines = ImmutableArray.CreateBuilder<string>();
        var separateArgs = args.Length > 1 && args.Any(static arg => BuildLine().IsMatch(arg.Trim()));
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
            var match = BuildLine().Match(raw.Trim());
            if (!match.Success || !Catalog.FindById(match.Groups["id"].Value).IsSome) {
                continue;
            }

            switch (TestProjectRules.ProjectPath(match.Groups["project"].Value)) {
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
        var otherIds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new HashSet<string>(StringComparer.Ordinal);

        foreach (var raw in lines) {
            var match = BuildLine().Match(raw.Trim());
            if (!match.Success) {
                continue;
            }

            var id = match.Groups["id"].Value;
            switch (Catalog.FindById(id)) {
                case None:
                    if (id != "WD0000") {
                        otherIds[id] = otherIds.GetValueOrDefault(id) + 1;
                    }
                    break;
                case Some<Rule> found:
                    var rule = found.Value;
                    var path = Text.RelativePath(match.Groups["path"].Value, currentDirectory);
                    var lineText = match.Groups["line"].Value;
                    var where = $"{path}:{lineText}  {Text.StripHint(match.Groups["msg"].Value)}";
                    var test = false;
                    switch (TestProjectRules.ProjectPath(match.Groups["project"].Value)) {
                        case Some<string> project when projectIsTest.TryGetValue(project.Value, out var knownIsTest):
                            test = knownIsTest;
                            break;
                        case Some<string> or None:
                            unknown.Add(where);
                            break;
                    }

                    if (test && skipTests) {
                        skipped.Add(where);
                        break;
                    }

                    if (!findings.TryGetValue(rule.Id, out var set)) {
                        set = new SortedSet<FindingPlace>(placeComparer);
                        findings[rule.Id] = set;
                    }

                    var lineNumber = int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
                    set.Add(new FindingPlace(test, path, lineNumber, where));
                    break;
            }
        }

        var output = new StringBuilder();
        var total = findings.Values.Sum(static set => set.Count);
        var inTests = findings.Values.Sum(static set => set.Count(static entry => entry.Test));
        if (total == 0) {
            output.Append(rebuilt
                ? "No Ward findings.\n"
                : "No Ward findings in the input. An incremental build prints no warnings for a project that is up to date; `ward check` rebuilds.\n");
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
            var fix = rule.Fix.AsSpan();
            for (var i = 0; i < fix.Length; i++) {
                output.Append(string.Create(CultureInfo.InvariantCulture, $"    {i + 1}. {fix[i]}\n"));
            }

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
        var failed = lines.Where(static line => line.Contains(": error ", StringComparison.Ordinal))
            .Select(static line => line.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToImmutableArray();
        var projects = failed.Select(static line => ProjectSuffix().Match(line))
            .Where(static match => match.Success)
            .Select(static match => FileNameOf(match.Groups["project"].Value))
            .Distinct(StringComparer.Ordinal)
            .ToImmutableArray();

        var error = new StringBuilder();
        if (buildExitCode == 0) {
            error.Append("ward check: build succeeded.\n");
        } else {
            var projectSummary = projects.IsEmpty ? "see the lines below" : string.Join(", ", projects);
            error.Append(string.Create(CultureInfo.InvariantCulture,
                $"ward check: build FAILED (exit {buildExitCode}). Projects with errors: {projectSummary}. Their code and the code of projects that depend on them was not analyzed.\n"));
            foreach (var line in failed.Take(10)) {
                error.Append(string.Create(CultureInfo.InvariantCulture, $"  {Text.RelativePath(line, currentDirectory)}\n"));
            }
        }

        var ranSeen = new HashSet<string>(StringComparer.Ordinal);
        var ranCount = 0;
        var ranFiles = 0;
        foreach (var line in lines) {
            var match = RanLine().Match(line);
            if (!match.Success) {
                continue;
            }

            var project = match.Groups["project"].Value;
            var files = int.TryParse(match.Groups["files"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            var key = string.Create(CultureInfo.InvariantCulture, $"{project}\0{files}");
            if (ranSeen.Add(key)) {
                ranCount++;
                ranFiles += files;
            }
        }

        var output = new StringBuilder();
        output.Append(ranCount == 0
            ? "Ward did not run: no compiled project reported WD0000, so none references ANcpLua.Ward 0.0.3 or later and nothing was checked (README, \"Use\"). Exit 5.\n"
            : string.Create(CultureInfo.InvariantCulture, $"Ward ran on {ranCount} project(s), {ranFiles} files.\n"));

        var report = RenderWhyReport(lines, currentDirectory, skipTests, rebuilt: true, projectIsTest);
        output.Append(report.Output);

        var exitCode = (buildExitCode == 0, report.FindingCount > 0, ranCount > 0) switch {
            (true, false, true) => 0,
            (true, true, _) => 1,
            (true, false, false) => 5,
            (false, false, _) => 3,
            (false, true, _) => 4,
        };
        return new(output.ToString(), error.ToString(), exitCode);
    }

    private static string FileNameOf(string path) {
        var sep = path.LastIndexOfAny(['/', '\\']);
        return sep >= 0 && sep + 1 < path.Length ? path[(sep + 1)..] : path;
    }
}
