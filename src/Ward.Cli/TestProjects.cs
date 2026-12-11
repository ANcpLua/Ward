using System.Xml;
using System.Xml.Linq;

namespace Ward.Cli;

/// <summary>
/// `--skip-tests` decides by the project a finding's build line names, read from its project file: the
/// MSTest.Sdk project SDK, `IsTestProject` or `IsTestingPlatformApplication` set to true, or a reference
/// to a test framework package. Until 0.1.0 a path segment with "test" in it counted, which hid
/// `AttributeStabilityWire.cs` and everything under `src/Contest/` (the 2026-12-11 debunk). Settings that
/// a Directory.Build.props adds are not read.
/// </summary>
internal static class TestProjects {
    private static readonly HashSet<string> s_frameworkPackages = new(StringComparer.OrdinalIgnoreCase) {
        "Microsoft.NET.Test.Sdk",
        "MSTest", "MSTest.TestFramework", "MSTest.TestAdapter",
        "xunit", "xunit.core", "xunit.v3", "xunit.v3.core", "xunit.v3.mtp-v1", "xunit.v3.mtp-v2", "xunit.v3.mtp-off",
        "xunit.v3.core.mtp-v1", "xunit.v3.core.mtp-v2",
        "NUnit", "TUnit", "TUnit.Core", "TUnit.Engine",
    };

    private static readonly HashSet<string> s_testProperties = new(StringComparer.Ordinal) { "IsTestProject", "IsTestingPlatformApplication" };

    /// <summary>The project path in a build line's `[...]` suffix, without the `::TargetFramework=...` MSBuild adds.</summary>
    public static string? ProjectPath(string suffix) {
        var at = suffix.IndexOf("::", StringComparison.Ordinal);
        var path = (at < 0 ? suffix : suffix[..at]).Trim();
        return path.EndsWith("proj", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    /// <summary>True or false from the project file; null when the file cannot be read.</summary>
    public static bool? IsTestProject(string projectPath) {
        // From a stream: XDocument.Load(string) takes a URI, and a pasted `[http://...proj]` suffix would be fetched.
        XDocument document;
        try {
            using var stream = File.OpenRead(projectPath);
            document = XDocument.Load(stream);
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or XmlException) {
            return null;
        }

        if (document.Root is not { } project) {
            return null;
        }

        var sdks = (project.Attribute("Sdk")?.Value ?? "").Split(';')
            .Concat(project.Descendants().Where(static e => e.Name.LocalName == "Sdk").Select(static e => e.Attribute("Name")?.Value ?? ""))
            .Concat(project.Descendants().Where(static e => e.Name.LocalName == "Import").Select(static e => e.Attribute("Sdk")?.Value ?? ""));
        if (sdks.Any(static sdk => string.Equals(sdk.Split('/')[0].Trim(), "MSTest.Sdk", StringComparison.OrdinalIgnoreCase))) {
            return true;
        }

        foreach (var element in project.Descendants()) {
            if (s_testProperties.Contains(element.Name.LocalName) && string.Equals(element.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }

            if (element.Name.LocalName == "PackageReference" && element.Attribute("Include")?.Value is { } package && s_frameworkPackages.Contains(package.Trim())) {
                return true;
            }
        }

        return false;
    }
}
