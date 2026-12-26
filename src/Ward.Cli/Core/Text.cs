using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Fprog;

namespace Ward.Cli.Core;

[Fprog.FunctionalCore]
internal sealed record CommandOutput(string Output, string Error, int ExitCode);

[Fprog.FunctionalCore]
internal static class Text {
    public const string HintPrefix = " (ward explain ";

    public static string Level(Level level) => level == Core.Level.Error ? "error" : "warning";

    public static string Origin(Rule rule) =>
        rule.OldId.Length > 0 ? $"was {rule.OldId} in ANcpLua.Analyzers" : "new in Ward";

    public static string DescriptorMessage(Rule rule) => $"{rule.Message}{HintPrefix}{rule.Id})";

    public static string StripHint(string message) {
        var at = message.LastIndexOf(HintPrefix, StringComparison.Ordinal);
        return at < 0 ? message : message[..at];
    }

    public static string FirstSentence(string text) {
        var at = text.IndexOf(". ", StringComparison.Ordinal);
        return at < 0 ? text : text[..(at + 1)];
    }

    public static string RelativePath(string path, string currentDirectory) {
        var trimmed = currentDirectory.TrimEnd('/', '\\');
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
        text.Append("Ward rules for C# you write. A build reports each as a warning; `ward explain <ID>` or docs/rules/<ID>.md has bad and good code.\n");
        foreach (var rule in Catalog.Rules) {
            var firstFix = rule.Fix.AsSpan() is [var first, ..] ? first : "";
            text.Append(string.Create(CultureInfo.InvariantCulture, $"- {rule.Id} {rule.Title}\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"  reports: {FirstSentence(rule.Catches)}\n"));
            text.Append(string.Create(CultureInfo.InvariantCulture, $"  instead: {FirstSentence(firstFix)}\n"));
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
        var fix = rule.Fix.AsSpan();
        for (var i = 0; i < fix.Length; i++) {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"  {i + 1}. {fix[i]}\n"));
        }

        text.Append(string.Create(CultureInfo.InvariantCulture, $"Leave alone: {rule.Silent}\n"));
        text.Append(string.Create(CultureInfo.InvariantCulture, $"Off for a whole project (.editorconfig, with a comment why): dotnet_diagnostic.{rule.Id}.severity = none\n"));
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
            if (i > 0) {
                output.Append('\n');
            }

            var id = ids[i].Trim().TrimEnd(':', ',');
            switch (Catalog.Find(id)) {
                case Some<Rule> rule:
                    output.Append(Explain(rule.Value, id));
                    break;
                case None:
                    switch (Catalog.FindDropped(id)) {
                        case Some<Dropped> dropped:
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
