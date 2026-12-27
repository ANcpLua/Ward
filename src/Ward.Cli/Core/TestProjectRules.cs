using System.Collections.Immutable;
using Fprog;

namespace Ward.Cli.Core;

[Fprog.FunctionalCore]
internal sealed record ProjectFacts(
    EquatableArray<string> Sdks,
    EquatableArray<(string Name, string Value)> Properties,
    EquatableArray<string> PackageIncludes);

[Fprog.FunctionalCore]
internal static class TestProjectRules {
    private static readonly ImmutableHashSet<string> s_frameworkPackages = ImmutableHashSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "Microsoft.NET.Test.Sdk",
        "MSTest", "MSTest.TestFramework", "MSTest.TestAdapter",
        "xunit", "xunit.core", "xunit.v3", "xunit.v3.core", "xunit.v3.mtp-v1", "xunit.v3.mtp-v2", "xunit.v3.mtp-off",
        "xunit.v3.core.mtp-v1", "xunit.v3.core.mtp-v2", "xunit.v3.core.mtp-off",
        "NUnit", "TUnit", "TUnit.Core", "TUnit.Engine");

    private static readonly ImmutableHashSet<string> s_testProperties = ImmutableHashSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "IsTestProject",
        "IsTestingPlatformApplication");

    public static bool IsTestProperty(string name) => s_testProperties.Contains(name);

    public static Option<string> ProjectPath(string suffix) {
        var trimmed = suffix.Trim();
        if (IsProjectFilePath(trimmed)) {
            return new Some<string>(trimmed);
        }

        var at = trimmed.LastIndexOf("::", StringComparison.Ordinal);
        if (at < 0) {
            return new None();
        }

        var path = trimmed[..at].Trim();
        return IsProjectFilePath(path) ? new Some<string>(path) : new None();
    }

    private static bool IsProjectFilePath(string path) {
        var sep = path.LastIndexOfAny(['/', '\\']);
        var fileName = sep >= 0 ? path[(sep + 1)..] : path;
        var dot = fileName.LastIndexOf('.');
        return dot > 0 && fileName.EndsWith("proj", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsTestProject(ProjectFacts facts) {
        foreach (var rawSdk in facts.Sdks) {
            foreach (var part in rawSdk.Split(';')) {
                var slash = part.IndexOf('/');
                var name = (slash < 0 ? part : part[..slash]).Trim();
                if (string.Equals(name, "MSTest.Sdk", StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
        }

        var propertyValues = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in facts.Properties) {
            if (s_testProperties.Contains(name)) {
                propertyValues[name] = string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        foreach (var isTrue in propertyValues.Values) {
            if (isTrue) {
                return true;
            }
        }

        foreach (var rawPackage in facts.PackageIncludes) {
            foreach (var package in rawPackage.Split(';')) {
                if (s_frameworkPackages.Contains(package.Trim())) {
                    return true;
                }
            }
        }

        return false;
    }
}
