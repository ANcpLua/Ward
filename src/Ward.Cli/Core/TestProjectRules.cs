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
        "xunit.v3.core.mtp-v1", "xunit.v3.core.mtp-v2",
        "NUnit", "TUnit", "TUnit.Core", "TUnit.Engine");

    private static readonly ImmutableHashSet<string> s_testProperties = ImmutableHashSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "IsTestProject",
        "IsTestingPlatformApplication");

    public static Option<string> ProjectPath(string suffix) {
        var at = suffix.IndexOf("::", StringComparison.Ordinal);
        var path = (at < 0 ? suffix : suffix[..at]).Trim();
        return path.EndsWith("proj", StringComparison.OrdinalIgnoreCase) ? new Some<string>(path) : new None();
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

        foreach (var (name, value) in facts.Properties) {
            if (s_testProperties.Contains(name) && string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }

        foreach (var package in facts.PackageIncludes) {
            if (s_frameworkPackages.Contains(package.Trim())) {
                return true;
            }
        }

        return false;
    }
}
