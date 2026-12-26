using System.Collections.Immutable;
using System.Xml;
using System.Xml.Linq;
using Fprog;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class TestProjects {
    public static string? ProjectPath(string suffix) => TestProjectRules.ProjectPath(suffix) switch {
        Some<string> path => path.Value,
        None => null,
    };

    public static bool? IsTestProject(string projectPath) {
        // XDocument.Load(string) treats its argument as a URI and fetches remote URLs
        // (https://learn.microsoft.com/en-us/dotnet/api/system.xml.linq.xdocument.load);
        // opening via File.OpenRead keeps pasted [http://...proj] build suffixes offline.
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

        var sdks = ImmutableArray.CreateBuilder<string>();
        if (project.Attribute("Sdk")?.Value is { Length: > 0 } rootSdk) {
            sdks.Add(rootSdk);
        }

        var properties = ImmutableArray.CreateBuilder<(string Name, string Value)>();
        var packages = ImmutableArray.CreateBuilder<string>();
        foreach (var element in project.Descendants()) {
            var localName = element.Name.LocalName;
            if (localName == "Sdk" && element.Attribute("Name")?.Value is { Length: > 0 } sdkName) {
                sdks.Add(sdkName);
            } else if (localName == "Import" && element.Attribute("Sdk")?.Value is { Length: > 0 } importSdk) {
                sdks.Add(importSdk);
            } else if (localName == "PackageReference" && element.Attribute("Include")?.Value is { Length: > 0 } package) {
                packages.Add(package);
            } else {
                properties.Add((localName, element.Value));
            }
        }

        return TestProjectRules.IsTestProject(new ProjectFacts(sdks.ToImmutable(), properties.ToImmutable(), packages.ToImmutable()));
    }

    public static ImmutableDictionary<string, bool> ProbeAll(ImmutableArray<string> projectPaths) {
        var result = ImmutableDictionary.CreateBuilder<string, bool>(StringComparer.Ordinal);
        foreach (var path in projectPaths) {
            if (IsTestProject(path) is { } isTest) {
                result[path] = isTest;
            }
        }

        return result.ToImmutable();
    }
}
