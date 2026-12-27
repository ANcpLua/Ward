using System.Collections.Immutable;
using System.Xml;
using System.Xml.Linq;
using Ward.Cli.Core;

namespace Ward.Cli;

internal static class TestProjects {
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
        if (AttributeValue(project, "Sdk") is { Length: > 0 } rootSdk) {
            sdks.Add(rootSdk);
        }

        var properties = ImmutableArray.CreateBuilder<(string Name, string Value)>();
        var packages = ImmutableArray.CreateBuilder<string>();
        foreach (var element in project.Descendants()) {
            var localName = element.Name.LocalName;
            if (string.Equals(localName, "Sdk", StringComparison.OrdinalIgnoreCase) &&
                AttributeValue(element, "Name") is { Length: > 0 } sdkName) {
                sdks.Add(sdkName);
            } else if (string.Equals(localName, "Import", StringComparison.OrdinalIgnoreCase) &&
                       AttributeValue(element, "Sdk") is { Length: > 0 } importSdk) {
                sdks.Add(importSdk);
            } else if (string.Equals(localName, "PackageReference", StringComparison.OrdinalIgnoreCase)) {
                if (AttributeValue(element, "Include") is { Length: > 0 } include) {
                    packages.Add(include);
                }

                if (AttributeValue(element, "Update") is { Length: > 0 } update) {
                    packages.Add(update);
                }
            } else if (!element.HasElements &&
                       element.Parent is { } parent &&
                       string.Equals(parent.Name.LocalName, "PropertyGroup", StringComparison.OrdinalIgnoreCase) &&
                       TestProjectRules.IsTestProperty(localName)) {
                var unconditionalTopLevel = parent.Parent == project &&
                    AttributeValue(element, "Condition") is null &&
                    AttributeValue(parent, "Condition") is null;
                if (unconditionalTopLevel || string.Equals(element.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase)) {
                    properties.Add((localName, element.Value));
                }
            }
        }

        return TestProjectRules.IsTestProject(new ProjectFacts(sdks.ToImmutable(), properties.ToImmutable(), packages.ToImmutable()));
    }

    private static string? AttributeValue(XElement element, string name) {
        foreach (var attribute in element.Attributes()) {
            if (string.Equals(attribute.Name.LocalName, name, StringComparison.OrdinalIgnoreCase)) {
                return attribute.Value;
            }
        }

        return null;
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
