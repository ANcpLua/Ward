using System;
using System.IO;

namespace Ward.Functional.Tests.Shared;

/// <summary>
///     The source files the package compiles into a consuming project via buildTransitive/ANcpLua.Ward.targets,
///     embedded into the test assembly from <c>src/Ward.Analyzers/buildTransitive/sources</c>.
/// </summary>
internal static class PackageSources
{
    private const string GeneratedHeaderEnd = "// </auto-generated>";

    /// <summary><c>WardTypes.cs</c> as the package ships it.</summary>
    public static string WardTypes { get; } = Read("WardTypes.cs");

    /// <summary><c>WardTypes.cs</c> compiled when a domain project opts in via <c>&lt;WardTypes&gt;true&lt;/WardTypes&gt;</c>.</summary>
    public static string WardTypesWithDefine { get; } = WardTypes;

    /// <summary>
    ///     <c>WardTypes.cs</c> without the <c>auto-generated</c> header that keeps a consumer's analyzers off the file,
    ///     so that a test holds its declarations to every rule.
    /// </summary>
    public static string WardTypesAnalyzed { get; } =
        WardTypes[(WardTypes.IndexOf(GeneratedHeaderEnd, StringComparison.Ordinal) + GeneratedHeaderEnd.Length)..];

    private static string Read(string name)
    {
        using var stream = typeof(PackageSources).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"The test assembly embeds no resource '{name}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
