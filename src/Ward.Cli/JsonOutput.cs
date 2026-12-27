using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Fprog;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class JsonOutput {
    private static readonly JsonWriterOptions s_options = new() {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string RenderWhy(WhyReport report) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, s_options)) {
            writer.WriteStartObject();
            writer.WriteNumber("exitCode", report.FindingCount > 0 ? 1 : 0);
            WriteWhyFields(writer, report);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    public static string RenderCheck(CheckReport report) {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, s_options)) {
            writer.WriteStartObject();
            writer.WriteNumber("exitCode", report.ExitCode);
            writer.WriteBoolean("buildSucceeded", report.BuildSucceeded);
            writer.WriteNumber("projectsAnalyzed", report.ProjectsAnalyzed);
            writer.WriteNumber("filesAnalyzed", report.FilesAnalyzed);
            writer.WriteString("source", report.Source);
            WriteWhyFields(writer, report.Why);
            writer.WritePropertyName("buildErrors");
            writer.WriteStartArray();
            foreach (var err in report.BuildErrors.AsImmutableArray()) {
                writer.WriteStringValue(err);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteWhyFields(Utf8JsonWriter writer, WhyReport report) {
        writer.WriteNumber("findingCount", report.FindingCount);
        writer.WriteNumber("sourceCount", report.SourceCount);
        writer.WriteNumber("testCount", report.TestCount);
        writer.WriteNumber("skippedTestCount", report.SkippedTestCount);
        writer.WriteNumber("unknownProjectCount", report.UnknownProjectCount);

        writer.WritePropertyName("rules");
        writer.WriteStartArray();
        foreach (var group in report.Rules.AsImmutableArray()) {
            writer.WriteStartObject();
            writer.WriteString("id", group.RuleId);
            writer.WriteString("title", group.Title);
            writer.WriteString("severity", group.Severity);

            writer.WritePropertyName("findings");
            writer.WriteStartArray();
            foreach (var finding in group.Findings.AsImmutableArray()) {
                writer.WriteStartObject();
                writer.WriteString("path", finding.Path);
                writer.WriteNumber("line", finding.Line);
                writer.WriteNumber("column", finding.Column);
                writer.WriteNumber("endLine", finding.EndLine);
                writer.WriteNumber("endColumn", finding.EndColumn);
                writer.WriteString("severity", finding.Severity);
                writer.WriteString("message", finding.Message);
                switch (finding.Project) {
                    case Some<string> project:
                        writer.WriteString("project", project.Value);
                        break;
                    case None:
                        writer.WriteNull("project");
                        break;
                }

                writer.WriteBoolean("isTest", finding.IsTest);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WritePropertyName("fix");
            writer.WriteStartArray();
            foreach (var step in group.Fix.AsImmutableArray()) {
                writer.WriteStringValue(step);
            }

            writer.WriteEndArray();

            writer.WriteString("leaveAlone", group.LeaveAlone);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WritePropertyName("otherDiagnostics");
        writer.WriteStartObject();
        foreach (var (id, count) in report.OtherDiagnostics) {
            writer.WriteNumber(id, count);
        }

        writer.WriteEndObject();
    }
}
