using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ward;

namespace Ward.Cli.Core;

[Ward.FunctionalCore]
internal sealed record GenerationPlan(
    ImmutableSortedDictionary<string, string> FilesToWrite,
    EquatableArray<string> FilesToDelete,
    string Output,
    string Error,
    int ExitCode) {
    public bool Equals(GenerationPlan? other) =>
        other is not null &&
        FilesToWrite.Count == other.FilesToWrite.Count &&
        FilesToWrite.SequenceEqual(other.FilesToWrite) &&
        FilesToDelete.Equals(other.FilesToDelete) &&
        Output == other.Output &&
        Error == other.Error &&
        ExitCode == other.ExitCode;

    public override int GetHashCode() {
        var hash = new HashCode();
        foreach (var (path, content) in FilesToWrite) {
            hash.Add(path, StringComparer.Ordinal);
            hash.Add(content, StringComparer.Ordinal);
        }

        hash.Add(FilesToDelete);
        hash.Add(Output, StringComparer.Ordinal);
        hash.Add(Error, StringComparer.Ordinal);
        hash.Add(ExitCode);
        return hash.ToHashCode();
    }
}

[Ward.FunctionalCore]
internal static class GeneratorCore {
    public static ImmutableSortedDictionary<string, string> CatalogFiles() {
        var files = ImmutableSortedDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        files["src/Ward.Analyzers/Descriptors.g.cs"] = Descriptors();
        files["docs/rules.md"] = Index();
        files["docs/brief.md"] = Text.Brief();
        files["docs/ward.editorconfig"] = EditorConfig();
        foreach (var rule in Catalog.Rules) {
            files[$"docs/rules/{rule.Id}.md"] = RulePage(rule);
        }

        return files.ToImmutable();
    }

    public static GenerationPlan Plan(
        ImmutableSortedDictionary<string, string> files,
        ImmutableDictionary<string, string> existingFiles,
        ImmutableArray<string> existingAnalyzerFiles,
        ImmutableArray<string> existingRuleDocFiles,
        bool check) {
        var existingAnalyzers = existingAnalyzerFiles.ToImmutableHashSet(StringComparer.Ordinal);
        var problems = ImmutableArray.CreateBuilder<string>();

        foreach (var rule in Catalog.Rules) {
            var analyzer = $"{rule.Id}{rule.Name}Analyzer.cs";
            if (!existingAnalyzers.Contains(analyzer)) {
                problems.Add($"{rule.Id}: no analyzer at src/Ward.Analyzers/Rules/{analyzer} (`ward new` writes a skeleton)");
            }
        }

        var expectedAnalyzers = Catalog.Rules.Select(static rule => $"{rule.Id}{rule.Name}Analyzer.cs").ToImmutableHashSet(StringComparer.Ordinal);
        foreach (var file in existingAnalyzerFiles.Order(StringComparer.Ordinal)) {
            if (!expectedAnalyzers.Contains(file)) {
                problems.Add($"src/Ward.Analyzers/Rules/{file} is no catalog rule's analyzer; add its entry with `ward new` or delete the file");
            }
        }

        var stale = existingRuleDocFiles
            .Select(static name => "docs/rules/" + name)
            .Where(path => !files.ContainsKey(path))
            .Order(StringComparer.Ordinal)
            .ToImmutableArray();

        var toWrite = ImmutableSortedDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        var changed = ImmutableArray.CreateBuilder<string>();
        foreach (var (relative, content) in files) {
            if (existingFiles.TryGetValue(relative, out var current) &&
                current.Replace("\r\n", "\n", StringComparison.Ordinal) == content.Replace("\r\n", "\n", StringComparison.Ordinal)) {
                continue;
            }

            changed.Add(relative);
            if (!check) {
                toWrite[relative] = content;
            }
        }

        var changedList = changed.ToImmutable();
        var problemList = problems.ToImmutable();
        var output = new StringBuilder();
        var error = new StringBuilder();
        foreach (var problem in problemList) {
            error.Append(string.Create(CultureInfo.InvariantCulture, $"ward gen: {problem}\n"));
        }

        if (check) {
            foreach (var relative in changedList.Concat(stale)) {
                error.Append(string.Create(CultureInfo.InvariantCulture, $"ward gen --check: {relative} differs from the catalog; run `ward gen`.\n"));
            }

            var drift = changedList.Length + stale.Length + problemList.Length;
            output.Append(drift == 0
                ? string.Create(CultureInfo.InvariantCulture, $"ward gen --check: {Catalog.Rules.Length} rules, generated files match the catalog.\n")
                : string.Create(CultureInfo.InvariantCulture, $"ward gen --check: {drift} problem(s).\n"));
            return new(toWrite.ToImmutable(), [], output.ToString(), error.ToString(), drift == 0 ? 0 : 1);
        }

        output.Append(string.Create(CultureInfo.InvariantCulture,
            $"ward gen: {Catalog.Rules.Length} rules; wrote {changedList.Length} file(s), removed {stale.Length}.\n"));
        foreach (var relative in changedList.Concat(stale)) {
            output.Append(string.Create(CultureInfo.InvariantCulture, $"  {relative}\n"));
        }

        return new(toWrite.ToImmutable(), stale, output.ToString(), error.ToString(), problemList.IsEmpty ? 0 : 1);
    }

    private static string Descriptors() {
        var text = new StringBuilder();
        text.Append("// <auto-generated>\n");
        text.Append("// Written by `ward gen` from src/Ward.Cli/Catalog.cs. Change the catalog and run `ward gen`.\n");
        text.Append("// </auto-generated>\n");
        text.Append("using Microsoft.CodeAnalysis;\n\n");
        text.Append("namespace Ward;\n\n");
        text.Append("internal static class Descriptors {\n");
        foreach (var rule in Catalog.Rules) {
            var description = Plain(rule.Catches) + " Fix: " + Plain(Text.FirstFix(rule));
            var levelName = rule.Level == Level.Error ? "Error" : "Warning";
            text.Append(string.Create(CultureInfo.InvariantCulture, $"    /// <summary>{Xml(rule.Id)}: {Xml(rule.Title)}.</summary>\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"    internal static readonly DiagnosticDescriptor {rule.Id} = new(\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"        id: {Literal(rule.Id)},\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"        title: {Literal(rule.Title)},\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"        messageFormat: {Literal(Text.DescriptorMessage(rule))},\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"        category: {Literal(rule.Category)},\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"        defaultSeverity: DiagnosticSeverity.{levelName},\n"));
            text.Append("        isEnabledByDefault: true,\n");
            text.Append(string.Create(CultureInfo.InvariantCulture, $"        description: {Literal(description)},\n"));
            if (rule.NotConfigurable) {
                text.Append(string.Create(CultureInfo.InvariantCulture, $"        helpLinkUri: {Literal(Catalog.HelpLink(rule.Id))},\n"));
                text.Append("        customTags: WellKnownDiagnosticTags.NotConfigurable);\n\n");
            } else {
                text.Append(string.Create(CultureInfo.InvariantCulture, $"        helpLinkUri: {Literal(Catalog.HelpLink(rule.Id))});\n\n"));
            }
        }

        text.Append("    /// <summary>WD0000: not a rule; `ward check` reads it to tell a clean build from one where Ward did not run.</summary>\n");
        text.Append("    internal static readonly DiagnosticDescriptor WD0000 = new(\n");
        text.Append("        id: \"WD0000\",\n");
        text.Append("        title: \"Ward ran\",\n");
        text.Append("        messageFormat: \"Ward ran on {0} ({1} files)\",\n");
        text.Append("        category: \"Ward\",\n");
        text.Append("        defaultSeverity: DiagnosticSeverity.Warning,\n");
        text.Append("        isEnabledByDefault: true,\n");
        text.Append("        description: \"Reported only when the build sets WardCheck=true, as `ward check` does.\",\n");
        text.Append(string.Create(CultureInfo.InvariantCulture, $"        helpLinkUri: {Literal($"{Catalog.Repository}#use")},\n"));
        text.Append("        customTags: WellKnownDiagnosticTags.CompilationEnd);\n");
        text.Append("}\n");
        return text.ToString();
    }

    private static string RulePage(Rule rule) {
        var text = new StringBuilder();
        text.Append(string.Create(CultureInfo.InvariantCulture, $"# {rule.Id}: {rule.Title}\n\n"));
        text.Append("<!-- Written by `ward gen` from src/Ward.Cli/Catalog.cs. -->\n\n");
        text.Append(string.Create(CultureInfo.InvariantCulture, $"{Text.Level(rule.Level)}, {rule.Category}, {Text.Origin(rule)}. Same text as `ward explain {rule.Id}`.\n\n"));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"**Catches.** {rule.Catches}\n\n"));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"**Why it matters in agent-written code.** {rule.Why}\n\n"));
        text.Append("Bad:\n\n");
        text.Append(CodeFence(rule.Bad));
        text.Append("\nGood:\n\n");
        text.Append(CodeFence(rule.Good));
        text.Append("\n**Fix.**\n\n");
        text.Append(Text.FormatFixSteps(rule, ""));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"\n**Leave alone.** {rule.Silent}\n\n"));
        if (rule.NotConfigurable) {
            text.Append("This rule is tagged `NotConfigurable`: `.editorconfig`, `<NoWarn>` and `#pragma` leave its findings in place.\n");
        } else {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"Off for a project: `dotnet_diagnostic.{rule.Id}.severity = none` in `.editorconfig`, with a comment that says why.\n"));
        }
        return text.ToString();
    }

    private static string Index() {
        var text = new StringBuilder();
        text.Append("# Ward rules\n\n");
        text.Append("<!-- Written by `ward gen` from src/Ward.Cli/Catalog.cs. -->\n\n");
        text.Append("| ID | Severity | Rule | Was |\n");
        text.Append("| --- | --- | --- | --- |\n");
        foreach (var rule in Catalog.Rules) {
            var old = rule.OldId.Length > 0 ? rule.OldId : "new";
            text.Append(string.Create(CultureInfo.InvariantCulture, $"| [{rule.Id}](rules/{rule.Id}.md) | {Text.Level(rule.Level)} | {TableCell(rule.Title)} | {TableCell(old)} |\n"));
        }

        text.Append("\n## ANcpLua.Analyzers rules that did not come along\n\n");
        text.Append(string.Create(CultureInfo.InvariantCulture, $"Read from {Catalog.SourceCommit}; a rule comes back from there if evidence shows agents need it.\n\n"));
        text.Append("| AL IDs | Reason |\n");
        text.Append("| --- | --- |\n");
        foreach (var dropped in Catalog.Dropped) {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"| {TableCell(string.Join(", ", dropped.OldIds))} | {TableCell(dropped.Reason)} |\n"));
        }

        return text.ToString();
    }

    private static string EditorConfig() {
        var sections = Catalog.Rules
            .Where(static rule => !rule.NotConfigurable)
            .Select(static rule =>
                $"# {rule.Id} {rule.Title}. Fix: {Plain(Text.FirstFix(rule))}\ndotnet_diagnostic.{rule.Id}.severity = {Text.Level(rule.Level)}");
        return "# Ward rules at their default severity. Written by `ward gen` from src/Ward.Cli/Catalog.cs.\n"
            + "# Copy a key into a repository's .editorconfig to change it there, with a comment that says why.\n"
            + "is_global = true\n\n"
            + string.Join("\n\n", sections) + "\n";
    }

    private static string TableCell(string text) => Plain(text).Replace("|", "\\|", StringComparison.Ordinal);

    private static string CodeFence(string code) {
        var normalized = code.Replace("\r\n", "\n", StringComparison.Ordinal);
        var fenceLen = 3;
        var run = 0;
        foreach (var c in normalized) {
            if (c == '`') {
                run++;
                if (run >= fenceLen) {
                    fenceLen = run + 1;
                }
            } else {
                run = 0;
            }
        }

        // Explicit non-negative guard proves WD8302's `count >= 0` precondition for `new string(char, int)`.
        var fence = fenceLen >= 0 ? new string('`', fenceLen) : "```";
        return $"{fence}csharp\n{normalized}\n{fence}\n";
    }

    private static string Plain(string text) =>
        text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');

    private static string Xml(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    private static string Literal(string text) {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text) {
            switch (c) {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\0': builder.Append("\\0"); break;
                case '\u0085': builder.Append("\\u0085"); break;
                case '\u2028': builder.Append("\\u2028"); break;
                case '\u2029': builder.Append("\\u2029"); break;
                default: builder.Append(c); break;
            }
        }

        return builder.Append('"').ToString();
    }
}
