using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>`ward` as an agent runs it: its own process, its exit code and what it prints.</summary>
[TestClass]
public sealed class CliTests(TestContext testContext) {
    private static readonly TimeSpan s_quick = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_build = TimeSpan.FromMinutes(4);
    private static readonly string s_targetFramework = $"net{Environment.Version.Major}.0";

    // `check` passes these on to its build, so the build leaves no node or compiler server behind.
    private static readonly string[] s_quietBuild = ["-nodeReuse:false", "-p:UseSharedCompilation=false"];

    private const string Finding = "warning WD1002: 'InvalidOperationException' is thrown without a message; say which value was wrong and what was expected (ward explain WD1002)";

    [TestMethod]
    public async Task CheckExitsFiveWhenNoProjectRanWard() {
        using var scratch = new ScratchDirectory();
        scratch.Write("NoWard.csproj", $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>{s_targetFramework}</TargetFramework></PropertyGroup></Project>""");
        scratch.Write("Clean.cs", "namespace NoWard; public static class Clean { public static int One() => 1; }");

        var result = await WardCli.RunAsync(scratch.Path, ["check", .. s_quietBuild], input: "", s_build, testContext.CancellationToken);

        Assert.AreEqual(5, result.ExitCode, result.ToString());
        Assert.Contains("Ward did not run", result.Output);
    }

    [TestMethod]
    public async Task CheckExitsZeroWhenWardRanAndFoundNothing() {
        using var scratch = new ScratchDirectory();
        // The probe line names the assembly, and a name with a space must still count as a run.
        scratch.Write("WithWard.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>{s_targetFramework}</TargetFramework><AssemblyName>With Ward</AssemblyName></PropertyGroup>
              <ItemGroup>
                <Analyzer Include="{typeof(WardAnalyzer).Assembly.Location}" />
                <CompilerVisibleProperty Include="WardCheck" />
              </ItemGroup>
            </Project>
            """);
        scratch.Write("Clean.cs", "namespace WithWard; public static class Clean { public static int One() => 1; }");

        var result = await WardCli.RunAsync(scratch.Path, ["check", .. s_quietBuild], input: "", s_build, testContext.CancellationToken);

        Assert.AreEqual(0, result.ExitCode, result.ToString());
        Assert.Contains("Ward ran on 1 project(s)", result.Output);
    }

    [TestMethod]
    public async Task CheckHelpPrintsTheUsageWithoutBuilding() {
        using var scratch = new ScratchDirectory();

        var result = await WardCli.RunAsync(scratch.Path, ["check", "--help"], input: "", s_quick, testContext.CancellationToken);

        Assert.AreEqual(0, result.ExitCode, result.ToString());
        Assert.Contains("Exit codes", result.Output);
        Assert.DoesNotContain("dotnet build", result.Error);
    }

    // D6.5 of the 2026-12-11 debunk: without a tool manifest `dotnet ward` does not start, so the usage
    // names the command that does, and the brief exists as a file.
    [TestMethod]
    public async Task HelpNamesTheCommandThatRunsWithoutAToolManifest() {
        using var scratch = new ScratchDirectory();

        var result = await WardCli.RunAsync(scratch.Path, ["help"], input: "", s_quick, testContext.CancellationToken);

        Assert.Contains("dnx -y ANcpLua.Ward.Cli <command>", result.Output);
        Assert.Contains("docs/brief.md", result.Output);
    }

    [TestMethod]
    public async Task GenWritesTheBriefThatWardBriefPrints() {
        using var scratch = new ScratchDirectory();
        scratch.Write("Ward.slnx", "<Solution />");

        await WardCli.RunAsync(scratch.Path, ["gen"], input: "", s_quick, testContext.CancellationToken);
        var brief = await WardCli.RunAsync(scratch.Path, ["brief"], input: "", s_quick, testContext.CancellationToken);

        var file = Path.Combine(scratch.Path, "docs", "brief.md");
        Assert.IsTrue(File.Exists(file), "`ward gen` wrote no docs/brief.md.");
        Assert.AreEqual(brief.Output, await File.ReadAllTextAsync(file, testContext.CancellationToken));
    }

    [TestMethod]
    public async Task WhyWithALineEndsWhileStdinStaysOpen() {
        using var scratch = new ScratchDirectory();
        var line = $"/repo/src/App/Orders.cs(3,9): {Finding} [/repo/src/App/App.csproj]";

        var result = await WardCli.RunAsync(scratch.Path, ["why", line], input: null, s_quick, testContext.CancellationToken);

        Assert.AreEqual(1, result.ExitCode, result.ToString());
        Assert.Contains("/repo/src/App/Orders.cs:3", result.Output);
    }

    [TestMethod]
    public async Task WhyReadsPipedLines() {
        using var scratch = new ScratchDirectory();

        var result = await WardCli.RunAsync(scratch.Path, ["why"], $"/repo/src/App/Orders.cs(3,9): {Finding} [/repo/src/App/App.csproj]\n", s_quick, testContext.CancellationToken);

        Assert.AreEqual(1, result.ExitCode, result.ToString());
        Assert.Contains("/repo/src/App/Orders.cs:3", result.Output);
    }

    // The debunk's files: production code whose path holds "test" (AttributeStabilityWire.cs, src/Contest/).
    private static string Lines(ScratchDirectory scratch) {
        var ingestion = scratch.Write("src/nami.collector.ingestion/nami.collector.ingestion.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        var contest = scratch.Write("src/Contest/Contest.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        var tests = scratch.Write("tests/App.Tests/App.Tests.csproj", """<Project Sdk="MSTest.Sdk" />""");
        return string.Join('\n',
            $"{scratch.Path}/src/nami.collector.ingestion/AttributeStabilityWire.cs(12,9): {Finding} [{ingestion}]",
            $"{scratch.Path}/src/Contest/Parser.cs(3,9): {Finding} [{contest}::TargetFramework={s_targetFramework}]",
            $"{scratch.Path}/tests/App.Tests/OrdersTests.cs(5,9): {Finding} [{tests}]") + "\n";
    }

    [TestMethod]
    public async Task SkipTestsDropsFindingsOfTestProjectsOnly() {
        using var scratch = new ScratchDirectory();

        var result = await WardCli.RunAsync(scratch.Path, ["why", "--skip-tests"], Lines(scratch), s_quick, testContext.CancellationToken);

        Assert.AreEqual(1, result.ExitCode, result.ToString());
        Assert.Contains("AttributeStabilityWire.cs:12", result.Output);
        Assert.Contains("src/Contest/Parser.cs:3", result.Output);
        Assert.DoesNotContain("OrdersTests.cs", result.Output);
        Assert.Contains("1 in test projects skipped", result.Output);
    }

    [TestMethod]
    public async Task WhyCountsFindingsBySourceAndTestProject() {
        using var scratch = new ScratchDirectory();

        var result = await WardCli.RunAsync(scratch.Path, ["why"], Lines(scratch), s_quick, testContext.CancellationToken);

        Assert.AreEqual(1, result.ExitCode, result.ToString());
        Assert.Contains("2 in source projects, 1 in test projects", result.Output);
    }

    [TestMethod]
    public async Task GenCheckReportsAnAnalyzerTheCatalogDoesNotName() {
        using var scratch = new ScratchDirectory();
        scratch.Write("Ward.slnx", "<Solution />");
        foreach (var rule in Catalog.Rules) {
            scratch.Write($"src/Ward.Analyzers/Rules/{rule.Id}{rule.Name}Analyzer.cs", "");
        }

        var written = await WardCli.RunAsync(scratch.Path, ["gen"], input: "", s_quick, testContext.CancellationToken);
        Assert.AreEqual(0, written.ExitCode, written.ToString());
        var clean = await WardCli.RunAsync(scratch.Path, ["gen", "--check"], input: "", s_quick, testContext.CancellationToken);
        Assert.AreEqual(0, clean.ExitCode, clean.ToString());

        // The debunk's stray: an analyzer with its own descriptor, marked generated, and no catalog entry.
        scratch.Write("src/Ward.Analyzers/Rules/WD9999StrayAnalyzer.cs", "// <auto-generated/>");
        var stray = await WardCli.RunAsync(scratch.Path, ["gen", "--check"], input: "", s_quick, testContext.CancellationToken);

        Assert.AreEqual(1, stray.ExitCode, stray.ToString());
        Assert.Contains("WD9999StrayAnalyzer.cs", stray.Error);
    }
}
