using System.Collections.Immutable;
using System.Text.Json;
using Ward;
using Ward.Cli.Core;

namespace Ward.Cli;

internal sealed class SarifCapture(
    ImmutableArray<DiagnosticRecord> diagnostics,
    ImmutableArray<RanRecord> runs,
    int fileCount) {
    public ImmutableArray<DiagnosticRecord> Diagnostics { get; } = diagnostics;
    public ImmutableArray<RanRecord> Runs { get; } = runs;
    public int FileCount { get; } = fileCount;
}

internal sealed class SarifSession : IDisposable {
    private const string TargetsContent = """
        <Project>
          <Target Name="_WardSarifErrorLog" BeforeTargets="CoreCompile" Condition="'$(WardSarifDir)' != ''">
            <PropertyGroup>
              <_WardSarifId>$([System.Guid]::NewGuid().ToString("N"))</_WardSarifId>
              <ErrorLog>$(WardSarifDir)/$(_WardSarifId).sarif,version=2.1</ErrorLog>
            </PropertyGroup>
            <WriteLinesToFile File="$(WardSarifDir)/$(_WardSarifId).project" Lines="$(MSBuildProjectFullPath)" Overwrite="true" />
          </Target>
        </Project>
        """;

    public string DirectoryPath { get; }
    public string TargetsPath { get; }

    private SarifSession(string directoryPath, string targetsPath) {
        DirectoryPath = directoryPath;
        TargetsPath = targetsPath;
    }

    public static SarifSession Create() {
        var dir = Directory.CreateTempSubdirectory("ward-sarif-").FullName;
        var targets = Path.Combine(dir, "ward-sarif.targets");
        File.WriteAllText(targets, TargetsContent);
        return new SarifSession(dir, targets);
    }

    public SarifCapture Read() => Sarif.ReadDirectory(DirectoryPath);

    public void Dispose() {
        try {
            if (Directory.Exists(DirectoryPath)) {
                Directory.Delete(DirectoryPath, recursive: true);
            }
        } catch (IOException) {
            // Best-effort cleanup of temp scratch directory.
        } catch (UnauthorizedAccessException) {
            // Best-effort cleanup of temp scratch directory.
        }
    }
}

internal static class Sarif {
    public static SarifCapture ReadDirectory(string directoryPath) {
        if (!Directory.Exists(directoryPath)) {
            return new([], [], 0);
        }

        var files = Directory.GetFiles(directoryPath, "*.sarif");
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0) {
            return new([], [], 0);
        }

        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticRecord>();
        var runs = ImmutableArray.CreateBuilder<RanRecord>();
        var validFiles = 0;

        foreach (var sarifPath in files) {
            var projectPath = ReadCompanionProject(sarifPath);
            try {
                using var stream = File.OpenRead(sarifPath);
                using var document = JsonDocument.Parse(stream);
                if (!document.RootElement.TryGetProperty("runs", out var runsElement) ||
                    runsElement.ValueKind != JsonValueKind.Array) {
                    continue;
                }

                validFiles++;
                foreach (var run in runsElement.EnumerateArray()) {
                    if (!run.TryGetProperty("results", out var resultsElement) ||
                        resultsElement.ValueKind != JsonValueKind.Array) {
                        continue;
                    }

                    foreach (var result in resultsElement.EnumerateArray()) {
                        if (IsSuppressed(result)) {
                            continue;
                        }

                        var level = GetString(result, "level");
                        if (level is not ("warning" or "error")) {
                            continue;
                        }

                        var ruleId = GetString(result, "ruleId");
                        if (string.IsNullOrEmpty(ruleId)) {
                            continue;
                        }

                        var message = result.TryGetProperty("message", out var msgObj)
                            ? GetString(msgObj, "text") ?? ""
                            : "";

                        if (string.Equals(ruleId, "WD0000", StringComparison.Ordinal)) {
                            switch (BuildAnalysis.ParseRanMessage(message, projectPath)) {
                                case Some<RanRecord> ran:
                                    runs.Add(ran.Value);
                                    break;
                                case None:
                                    break;
                            }

                            continue;
                        }

                        var (path, startLine, startCol, endLine, endCol) = ReadLocation(result);
                        diagnostics.Add(new DiagnosticRecord(
                            ruleId,
                            level,
                            message,
                            path,
                            startLine,
                            startCol,
                            endLine,
                            endCol,
                            projectPath));
                    }
                }
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) {
                // Skip unreadable or truncated SARIF files; console fallback covers partial builds.
            }
        }

        return new(diagnostics.ToImmutable(), runs.ToImmutable(), validFiles);
    }

    private static Option<string> ReadCompanionProject(string sarifPath) {
        var sidecar = Path.ChangeExtension(sarifPath, ".project");
        if (!File.Exists(sidecar)) {
            return new None();
        }

        try {
            var text = File.ReadAllText(sidecar).Trim();
            return text.Length > 0 ? new Some<string>(text) : new None();
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            return new None();
        }
    }

    private static bool IsSuppressed(JsonElement result) =>
        result.TryGetProperty("suppressions", out var suppressions) &&
        suppressions.ValueKind == JsonValueKind.Array &&
        suppressions.GetArrayLength() > 0;

    private static (string Path, int StartLine, int StartCol, int EndLine, int EndCol) ReadLocation(JsonElement result) {
        if (!result.TryGetProperty("locations", out var locations) ||
            locations.ValueKind != JsonValueKind.Array ||
            locations.GetArrayLength() == 0) {
            return ("", 0, 0, 0, 0);
        }

        var first = locations[0];
        if (!first.TryGetProperty("physicalLocation", out var physical) ||
            physical.ValueKind != JsonValueKind.Object) {
            return ("", 0, 0, 0, 0);
        }

        var path = "";
        if (physical.TryGetProperty("artifactLocation", out var artifact) &&
            GetString(artifact, "uri") is { Length: > 0 } uriText) {
            path = Uri.TryCreate(uriText, UriKind.Absolute, out var uri) && uri.IsFile
                ? uri.LocalPath
                : uriText;
        }

        var startLine = 0;
        var startCol = 0;
        var endLine = 0;
        var endCol = 0;
        if (physical.TryGetProperty("region", out var region) && region.ValueKind == JsonValueKind.Object) {
            startLine = GetInt(region, "startLine");
            startCol = GetInt(region, "startColumn");
            endLine = GetInt(region, "endLine");
            endCol = GetInt(region, "endColumn");
            if (endLine == 0) {
                endLine = startLine;
            }

            if (endCol == 0) {
                endCol = startCol;
            }
        }

        return (path, startLine, startCol, endLine, endCol);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int GetInt(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number)
            ? number
            : 0;
}
