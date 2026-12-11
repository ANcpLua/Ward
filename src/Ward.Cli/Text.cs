using System.Text;

namespace Ward.Cli;

/// <summary>Plain text for an agent's context: short lines, code indented by four spaces, no colour.</summary>
internal static class Text {
    public const string HintPrefix = " (ward explain ";

    public static string Level(Level level) => level == Cli.Level.Error ? "error" : "warning";

    public static string Origin(Rule rule) =>
        rule.OldId.Length > 0 ? $"was {rule.OldId} in ANcpLua.Analyzers" : "new in Ward";

    /// <summary>The descriptor's message: the catalog's sentence plus the command that explains it.</summary>
    public static string DescriptorMessage(Rule rule) => $"{rule.Message}{HintPrefix}{rule.Id})";

    public static string StripHint(string message) {
        var at = message.IndexOf(HintPrefix, StringComparison.Ordinal);
        return at < 0 ? message : message[..at];
    }

    public static string FirstSentence(string text) {
        var at = text.IndexOf(". ", StringComparison.Ordinal);
        return at < 0 ? text : text[..(at + 1)];
    }

    public static string RelativePath(string path) {
        var cwd = Environment.CurrentDirectory.TrimEnd('/') + "/";
        return path.StartsWith(cwd, StringComparison.Ordinal) ? path[cwd.Length..] : path;
    }

    /// <summary>`ward brief`, and docs/brief.md, which `ward gen` writes so an agent without the CLI can read it.</summary>
    public static string Brief() {
        var text = new StringBuilder();
        text.AppendLine("Ward rules for C# you write. A build reports each as a warning; `ward explain <ID>` or docs/rules/<ID>.md has bad and good code.");
        foreach (var rule in Catalog.Rules) {
            text.AppendLine($"- {rule.Id} {rule.Title}");
            text.AppendLine($"  reports: {FirstSentence(rule.Catches)}");
            text.AppendLine($"  instead: {FirstSentence(rule.Fix[0])}");
        }

        return text.ToString();
    }

    public static string Explain(Rule rule, string askedFor) {
        var text = new StringBuilder();
        if (!string.Equals(askedFor, rule.Id, StringComparison.OrdinalIgnoreCase)) {
            text.AppendLine($"{askedFor.ToUpperInvariant()} is {rule.Id} in Ward.");
        }

        text.AppendLine($"{rule.Id}  {rule.Title}");
        text.AppendLine($"{Level(rule.Level)}, {rule.Category}, {Origin(rule)}");
        text.AppendLine();
        text.AppendLine($"Catches: {rule.Catches}");
        text.AppendLine($"Why it matters in agent-written code: {rule.Why}");
        text.AppendLine();
        text.AppendLine("Bad:");
        AppendCode(text, rule.Bad);
        text.AppendLine("Good:");
        AppendCode(text, rule.Good);
        text.AppendLine();
        text.AppendLine("Fix:");
        for (var i = 0; i < rule.Fix.Length; i++) {
            text.AppendLine($"  {i + 1}. {rule.Fix[i]}");
        }

        text.AppendLine($"Leave alone: {rule.Silent}");
        text.AppendLine($"Off for a whole project (.editorconfig, with a comment why): dotnet_diagnostic.{rule.Id}.severity = none");
        return text.ToString();
    }

    private static void AppendCode(StringBuilder text, string code) {
        foreach (var line in code.Split('\n')) {
            text.AppendLine("    " + line.TrimEnd('\r'));
        }
    }
}
