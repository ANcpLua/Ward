using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ward;

namespace Ward.Cli.Core;

[Ward.FunctionalCore]
internal sealed record CommandOutput(string Output, string Error, int ExitCode);

[Ward.FunctionalCore]
internal static partial class Text {
    public const string HintPrefix = " (ward explain ";

    [GeneratedRegex(@" \(ward explain WD\d+\)(?: \(https?://[^)\s]+\))?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingHint();

    public static string Level(Level level) => level == Core.Level.Error ? "error" : "warning";

    public static string Origin(Rule rule) =>
        rule.OldId.Length > 0 ? $"was {rule.OldId} in ANcpLua.Analyzers" : "new in Ward";

    public static string DescriptorMessage(Rule rule) => $"{rule.Message}{HintPrefix}{rule.Id})";

    public static string FirstFix(Rule rule) => rule.Fix.AsSpan() is [var first, ..] ? first : "";

    public static string FormatFixSteps(Rule rule, string indent) {
        var text = new StringBuilder();
        var fix = rule.Fix.AsSpan();
        for (var i = 0; i < fix.Length; i++) {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"{indent}{i + 1}. {fix[i]}\n"));
        }

        return text.ToString();
    }

    public static string StripHint(string message) => TrailingHint().Replace(message, "");

    public static string FirstSentence(string text) {
        var at = text.IndexOf(". ", StringComparison.Ordinal);
        return at < 0 ? text : text[..(at + 1)];
    }

    public static string RelativePath(string path, string currentDirectory) {
        var trimmed = currentDirectory.TrimEnd('/', '\\');
        if (trimmed.Length == 0) {
            return path;
        }

        var slashPrefix = trimmed + "/";
        if (path.StartsWith(slashPrefix, StringComparison.Ordinal) && slashPrefix.Length <= path.Length) {
            return path[slashPrefix.Length..];
        }

        var backslashPrefix = trimmed + "\\";
        return path.StartsWith(backslashPrefix, StringComparison.Ordinal) && backslashPrefix.Length <= path.Length
            ? path[backslashPrefix.Length..]
            : path;
    }

    public static string RulesList() {
        var text = new StringBuilder();
        foreach (var rule in Catalog.Rules) {
            var old = rule.OldId.Length > 0 ? $"  [ANcpLua.Analyzers {rule.OldId}]" : "";
            text.Append(string.Create(CultureInfo.InvariantCulture, $"{rule.Id}  {Level(rule.Level),-7}  {rule.Title}{old}\n"));
        }

        text.Append("\n`ward explain <ID>` for one rule; `ward brief` for the do/don't list.\n");
        return text.ToString();
    }

    public static string Brief() {
        var text = new StringBuilder();
        text.Append("Ward rules for C# you write. General and union rules report as warnings, and `[Ward.FunctionalCore]` rules report as errors; `ward explain <ID>` or docs/rules/<ID>.md has bad and good code.\n");
        foreach (var rule in Catalog.Rules) {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"- {rule.Id} {rule.Title}\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"  reports: {FirstSentence(rule.Catches)}\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"  instead: {FirstSentence(FirstFix(rule))}\n"));
        }

        return text.ToString();
    }

    public static string Explain(Rule rule, string askedFor) {
        var text = new StringBuilder();
        if (!string.Equals(askedFor, rule.Id, StringComparison.OrdinalIgnoreCase)) {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"{askedFor.ToUpperInvariant()} is {rule.Id} in Ward.\n"));
        }

        text.Append(string.Create(CultureInfo.InvariantCulture, $"{rule.Id}  {rule.Title}\n"));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"{Level(rule.Level)}, {rule.Category}, {Origin(rule)}\n\n"));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"Catches: {rule.Catches}\n"));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"Why it matters in agent-written code: {rule.Why}\n\n"));
        text.Append("Bad:\n");
        text.Append(FormatCode(rule.Bad));
        text.Append("Good:\n");
        text.Append(FormatCode(rule.Good));
        text.Append("\nFix:\n");
        text.Append(FormatFixSteps(rule, "  "));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"Leave alone: {rule.Silent}\n"));
        if (rule.NotConfigurable) {
            text.Append("This rule is tagged NotConfigurable: .editorconfig, <NoWarn> and #pragma leave its findings in place.\n");
        } else {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"Off for a whole project (.editorconfig, with a comment why): dotnet_diagnostic.{rule.Id}.severity = none\n"));
        }
        return text.ToString();
    }

    public static CommandOutput ExplainAll(ImmutableArray<string> ids) {
        if (ids.IsEmpty) {
            return new("", "ward explain: name a rule, such as `ward explain WD2002` or `ward explain AL1305`.\n", 2);
        }

        var output = new StringBuilder();
        var error = new StringBuilder();
        var status = 0;
        for (var i = 0; i < ids.Length; i++) {
            var id = ids[i].Trim().TrimEnd(':', ',');
            switch (Catalog.Find(id)) {
                case Some<Rule> rule:
                    if (output.Length > 0) {
                        output.Append('\n');
                    }

                    output.Append(Explain(rule.Value, id));
                    break;
                case None:
                    switch (Catalog.FindDropped(id)) {
                        case Some<Dropped> dropped:
                            if (output.Length > 0) {
                                output.Append('\n');
                            }

                            output.Append(string.Create(CultureInfo.InvariantCulture, $"{id.ToUpperInvariant()} is not in Ward: {dropped.Value.Reason}\n"));
                            output.Append(string.Create(CultureInfo.InvariantCulture, $"Its source is in {Catalog.SourceCommit}. Treat a finding of it as that package's, not Ward's.\n"));
                            break;
                        case None:
                            error.Append(string.Create(CultureInfo.InvariantCulture, $"ward explain: no rule '{id}'. `ward rules` lists them.\n"));
                            status = 2;
                            break;
                    }
                    break;
            }
        }

        return new(output.ToString(), error.ToString(), status);
    }

    private static string FormatCode(string code) {
        var text = new StringBuilder();
        foreach (var line in code.Split('\n')) {
            text.Append("    ").Append(line.TrimEnd('\r')).Append('\n');
        }

        return text.ToString();
    }
}
