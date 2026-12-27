using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Fprog;
using Ward.Cli;
using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>Regression tests for Slice C (CLI arg parsing, build output analysis, test project detection, scaffolding, generation).</summary>
[TestClass]
public sealed class SliceCRegressionTests(TestContext testContext) {
    private static readonly TimeSpan s_quick = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_build = TimeSpan.FromMinutes(4);
    private static readonly string s_targetFramework = $"net{Environment.Version.Major}.0";
    private static readonly string[] s_quietBuild = ["-nodeReuse:false", "-p:UseSharedCompilation=false"];

    [TestMethod]
    public void ParseCheckArgs_RespectsUserConfiguration_DashDash_AndCodeAnalysisWarnings() {
        var withRelease = BuildAnalysis.ParseCheckArgs(["-c", "Release"]);
        Assert.IsFalse(withRelease.ShowHelp);
        var releaseArgs = withRelease.BuildArgs.AsImmutableArray();
        Assert.AreEqual(1, releaseArgs.Count(static a => a == "-c"), string.Join(' ', releaseArgs));
        Assert.Contains("Release", releaseArgs);
        Assert.DoesNotContain("Debug", releaseArgs);
        Assert.Contains("-p:CodeAnalysisTreatWarningsAsErrors=false", releaseArgs);
        Assert.Contains("-p:MSBuildTreatWarningsAsErrors=false", releaseArgs);

        var withPropertyConfig = BuildAnalysis.ParseCheckArgs(["-p:Configuration=Release"]);
        Assert.DoesNotContain("-c", withPropertyConfig.BuildArgs.AsImmutableArray());

        var withPublishConfig = BuildAnalysis.ParseCheckArgs(["-p:PublishConfiguration=Release"]);
        Assert.Contains("-c", withPublishConfig.BuildArgs.AsImmutableArray());
        Assert.Contains("Debug", withPublishConfig.BuildArgs.AsImmutableArray());

        var withDashDash = BuildAnalysis.ParseCheckArgs(["App.csproj", "--skip-tests", "--", "-m:1", "--help"]);
        Assert.IsFalse(withDashDash.ShowHelp);
        Assert.IsTrue(withDashDash.SkipTests);
        var args = withDashDash.BuildArgs.AsImmutableArray();
        var dashDashIndex = args.IndexOf("--");
        Assert.IsGreaterThan(0, dashDashIndex, string.Join(' ', args));
        var noIncrementalIndex = args.IndexOf("--no-incremental");
        var wardCheckIndex = args.IndexOf("-p:WardCheck=true");
        Assert.IsGreaterThan(0, noIncrementalIndex, string.Join(' ', args));
        Assert.IsGreaterThan(0, wardCheckIndex, string.Join(' ', args));
        Assert.IsLessThan(dashDashIndex, noIncrementalIndex);
        Assert.IsLessThan(dashDashIndex, wardCheckIndex);
        Assert.AreEqual("-m:1", args[dashDashIndex + 1]);
        Assert.AreEqual("--help", args[dashDashIndex + 2]);
    }

    [TestMethod]
    public void ParseWhyArgs_RejectsUnknownOptionsBeforeDashDash_AndPreservesLiteralAfterDashDash() {
        switch (BuildAnalysis.ParseWhyArgs(["--skip-test"])) {
            case Error<string> err:
                Assert.Contains("unknown option '--skip-test'", err.Reason);
                break;
            case Ok<WhyOptions>:
                Assert.Fail("Unknown flag typo must fail.");
                break;
        }

        switch (BuildAnalysis.ParseWhyArgs(["--", "--help", "--skip-tests"])) {
            case Ok<WhyOptions> ok:
                Assert.IsFalse(ok.Value.ShowHelp);
                Assert.IsFalse(ok.Value.SkipTests);
                Assert.HasCount(2, ok.Value.Lines.AsImmutableArray());
                break;
            case Error<string> err:
                Assert.Fail(err.Reason);
                break;
        }

        // Unquoted build line with a negative number token after the start must stay valid.
        switch (BuildAnalysis.ParseWhyArgs(["src/A.cs(1,1):", "warning", "WD1002:", "-1", "msg", "[src/A.csproj]"])) {
            case Ok<WhyOptions> ok:
                Assert.HasCount(6, ok.Value.Lines.AsImmutableArray());
                break;
            case Error<string> err:
                Assert.Fail(err.Reason);
                break;
        }
    }

    [TestMethod]
    public void BuildAnalysis_HandlesMultiLineArgs_Columns_Ansi_MultiProc_Brackets_AndSkippedAllTests() {
        var split = BuildAnalysis.SplitArgumentLines([
            "/r/A.cs(1,1): warning WD1002: m1 [/r/A.csproj]\n/r/A.cs(2,1): warning WD1002: m2 [/r/A.csproj]",
            "/r/B.cs(3,1): warning WD1002: m3 [/r/B.csproj]\n/r/B.cs(4,1): warning WD1002: m4 [/r/B.csproj]",
        ]);
        Assert.HasCount(4, split);

        var lines = ImmutableArray.Create(
            // Two findings on the same line, different columns
            "1>/r/App.cs(10,5): warning WD1002: 'InvalidOperationException' is thrown without a message (ward explain WD1002) [/r/App [v2]/App.csproj]",
            "1:7>\x1B[33m/r/App.cs(10,45): warning WD1002: 'InvalidOperationException' is thrown without a message (ward explain WD1002) [/r/App [v2]/App.csproj]\x1B[0m",
            // Bracketed note in message without project suffix must not be stripped
            "/r/App.cs(12,5): warning WD1002: message ends with [note]",
            // Multi-targeted non-Ward findings including 1-letter and mixed-case IDs deduplicate by site
            "/r/App.cs(20,1): warning S1118: static holder [/r/App.csproj::TargetFramework=net10.0]",
            "/r/App.cs(20,1): warning S1118: static holder [/r/App.csproj::TargetFramework=net11.0]",
            "/r/App.cs(21,1): warning xUnit2013: assert count [/r/App.csproj]");

        var extracted = BuildAnalysis.ExtractProjectPaths(lines);
        var singleProject = Assert.ContainsSingle(extracted);
        Assert.AreEqual("/r/App [v2]/App.csproj", singleProject);

        var projectIsTest = ImmutableDictionary<string, bool>.Empty.Add("/r/App [v2]/App.csproj", false);
        var report = BuildAnalysis.RenderWhyReport(lines, "/r", skipTests: false, rebuilt: false, projectIsTest);
        Assert.AreEqual(3, report.FindingCount, report.Output);
        Assert.Contains("3 places", report.Output);
        Assert.Contains("message ends with [note]", report.Output);
        Assert.Contains("S1118 x1", report.Output);
        Assert.Contains("xUnit2013 x1", report.Output);

        // Skipping all findings in test projects still reports the skipped count.
        var allTestLines = ImmutableArray.Create(
            "/r/T.cs(1,1): warning WD1002: m1 [/r/T.Tests.csproj]",
            "/r/T.cs(2,1): warning WD1002: m2 [/r/T.Tests.csproj]");
        var allTestMap = ImmutableDictionary<string, bool>.Empty.Add("/r/T.Tests.csproj", true);
        var skippedReport = BuildAnalysis.RenderWhyReport(allTestLines, "/r", skipTests: true, rebuilt: false, allTestMap);
        Assert.AreEqual(0, skippedReport.FindingCount);
        Assert.Contains("2 in test projects skipped", skippedReport.Output);
    }

    [TestMethod]
    public void SummarizeCheck_DoesNotPrintExit5OnBuildFailure_ShowsCliErrors_AndDeduplicatesMultiTargetRan() {
        var cliFail = BuildAnalysis.SummarizeCheck(
            ["Option '-c' expects a single argument but 2 were provided."],
            buildExitCode: 1,
            "/r",
            skipTests: false,
            ImmutableDictionary<string, bool>.Empty);
        Assert.AreEqual(3, cliFail.ExitCode);
        Assert.DoesNotContain("Exit 5.", cliFail.Output);
        Assert.Contains("Option '-c' expects a single argument", cliFail.Error);

        // A warning whose message contains ": error " or "(2,3): error CS0029:" or spoofed WD0000 must not misclassify.
        var warningWithErrorText = BuildAnalysis.SummarizeCheck(
            [
                "/r/Good.cs(1,1): warning WD1002: saw (2,3): error CS0029: and : warning WD0000: Ward ran on Fake (99 files) [/r/Good.csproj]",
                @"C:\src\WinApp\WinApp.csproj : error NU1101: Unable to find package Foo.",
                "/r/Bad.cs(2,1): error CS0029: cannot convert [/r/Bad.csproj]",
            ],
            buildExitCode: 1,
            "/r",
            skipTests: false,
            ImmutableDictionary<string, bool>.Empty);
        Assert.AreEqual(4, warningWithErrorText.ExitCode);
        Assert.Contains("Bad.csproj", warningWithErrorText.Error);
        Assert.Contains("NU1101", warningWithErrorText.Error);
        Assert.DoesNotContain("Good.csproj", warningWithErrorText.Error);
        Assert.DoesNotContain("Ward ran on 1 project", warningWithErrorText.Output);

        // Multi-targeted project reporting WD0000 as error with differing per-TFM file counts counts once.
        var multiRan = BuildAnalysis.SummarizeCheck(
            [
                "CSC : error WD0000: Ward ran on MyApp (10 files) [/r/MyApp.csproj::TargetFramework=net10.0]",
                "CSC : error WD0000: Ward ran on MyApp (12 files) [/r/MyApp.csproj::TargetFramework=net11.0]",
            ],
            buildExitCode: 0,
            "/r",
            skipTests: false,
            ImmutableDictionary<string, bool>.Empty);
        Assert.AreEqual(0, multiRan.ExitCode);
        Assert.Contains("Ward ran on 1 project(s), 12 files.", multiRan.Output);
    }

    [TestMethod]
    public void TextAndTestProjects_EdgeCases() {
        // ExplainAll: no leading or double blank lines when mixing unknown and valid IDs.
        var mixed = Text.ExplainAll(["NOPE", "WD1001", "NOPE2", "WD1002"]);
        Assert.AreEqual(2, mixed.ExitCode);
        Assert.IsFalse(mixed.Output.StartsWith('\n'), mixed.Output);
        Assert.DoesNotContain("\n\n\n", mixed.Output);

        // RelativePath: empty or root directory never strips leading slash.
        Assert.AreEqual("/abs/App.cs", Text.RelativePath("/abs/App.cs", ""));
        Assert.AreEqual("/abs/App.cs", Text.RelativePath("/abs/App.cs", "/"));

        // StripHint: preserves internal text when there is no trailing hint, strips trailing hint + URL.
        Assert.AreEqual("' (ward explain WD5001) x' in SQL", Text.StripHint("' (ward explain WD5001) x' in SQL"));
        Assert.AreEqual(
            "bad code",
            Text.StripHint("bad code (ward explain WD2002) (https://github.com/ANcpLua/Ward/blob/main/docs/rules/WD2002.md)"));

        // ProjectPath rejects non-extension names and uses LastIndexOf("::").
        Assert.IsFalse(TestProjectRules.ProjectPath("BuildProj").IsSome);
        Assert.IsFalse(TestProjectRules.ProjectPath("dir.v1/BuildProj").IsSome);
        Assert.IsTrue(TestProjectRules.ProjectPath("/a::b/App.csproj") is Some<string> { Value: "/a::b/App.csproj" });
        Assert.IsTrue(TestProjectRules.ProjectPath("/a::b/App.csproj::TargetFramework=net11.0") is Some<string> { Value: "/a::b/App.csproj" });

        // TestProjects XML: case-insensitive, Update, semicolon lists, property override, ignores conditional false & item metadata.
        using var scratch = new ScratchDirectory();
        Assert.IsTrue(TestProjects.IsTestProject(scratch.Write("Case.csproj", """<Project><itemgroup><packagereference include="MSTest" /></itemgroup></Project>""")));
        Assert.IsTrue(TestProjects.IsTestProject(scratch.Write("Update.csproj", """<Project><ItemGroup><PackageReference Update="xunit.v3.core.mtp-off" /></ItemGroup></Project>""")));
        Assert.IsTrue(TestProjects.IsTestProject(scratch.Write("MultiPkg.csproj", """<Project><ItemGroup><PackageReference Include="Other; TUnit" /></ItemGroup></Project>""")));
        Assert.IsTrue(TestProjects.IsTestProject(scratch.Write("ImportSdk.csproj", """<Project><Import Project="Sdk.props" Sdk="MSTest.Sdk" /></Project>""")));
        Assert.IsTrue(TestProjects.IsTestProject(scratch.Write("ConditionalFalse.csproj", """<Project><PropertyGroup><IsTestProject>true</IsTestProject><IsTestProject Condition="'$(IsTestProject)' == ''">false</IsTestProject></PropertyGroup></Project>""")));
        Assert.IsFalse(TestProjects.IsTestProject(scratch.Write("OverrideFalse.csproj", """<Project><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup><PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup></Project>""")));
        Assert.IsFalse(TestProjects.IsTestProject(scratch.Write("ItemMetadata.csproj", """<Project><ItemGroup><None Include="x.txt"><IsTestProject>true</IsTestProject></None></ItemGroup></Project>""")));
    }

    [TestMethod]
    public void ScaffoldAndGenerator_DuplicateNames_FirstMarker_AndCrlfCheck() {
        Assert.IsTrue(ScaffoldCore.ParseArgs(["MyRule", "--band=+2"]) is Error<string>);

        Assert.IsTrue(ScaffoldCore.Build(ScaffoldCore.Marker, new("SwallowedException", 1)) is Error<string>);

        var doubleMarker = $"{ScaffoldCore.Marker}\n// second\n{ScaffoldCore.Marker}\n";
        var built = ScaffoldCore.Build(doubleMarker, new("UniqueBrandNewRule", 9)) switch {
            Ok<ScaffoldResult> ok => ok.Value,
            Error<string> err => throw new InvalidOperationException(err.Reason),
        };
        Assert.HasCount(2, built.UpdatedCatalog.Split("UniqueBrandNewRule"));
        Assert.IsTrue(ScaffoldCore.Build(built.UpdatedCatalog, new("UniqueBrandNewRule", 9)) is Error<string>);

        // CRLF existing files match LF catalog output in GeneratorCore.Plan.
        var expected = GeneratorCore.CatalogFiles();
        var crlfExisting = expected.ToImmutableDictionary(
            static kv => kv.Key,
            static kv => kv.Value.Replace("\n", "\r\n", StringComparison.Ordinal),
            StringComparer.Ordinal);
        var analyzers = Catalog.Rules.Select(static r => $"{r.Id}{r.Name}Analyzer.cs").ToImmutableArray();
        var ruleDocs = Catalog.Rules.Select(static r => $"{r.Id}.md").ToImmutableArray();
        var plan = GeneratorCore.Plan(expected, crlfExisting, analyzers, ruleDocs, check: true);
        Assert.AreEqual(0, plan.ExitCode, plan.Error);
    }

    [TestMethod]
    public async Task Cli_EndToEnd_FlagsHelpAndWardOffProps() {
        using var scratch = new ScratchDirectory();

        var whyTypo = await WardCli.RunAsync(scratch.Path, ["why", "--skip-test"], input: "", s_quick, testContext.CancellationToken);
        Assert.AreEqual(2, whyTypo.ExitCode, whyTypo.ToString());
        Assert.Contains("unknown option '--skip-test'", whyTypo.Error);

        var explainHelp = await WardCli.RunAsync(scratch.Path, ["explain", "--help"], input: "", s_quick, testContext.CancellationToken);
        Assert.AreEqual(0, explainHelp.ExitCode, explainHelp.ToString());
        Assert.Contains("ward explain", explainHelp.Output);

        var newHelp = await WardCli.RunAsync(scratch.Path, ["new", "--help"], input: "", s_quick, testContext.CancellationToken);
        Assert.AreEqual(0, newHelp.ExitCode, newHelp.ToString());
        Assert.Contains("Usage: ward new", newHelp.Output);

        var rulesExtra = await WardCli.RunAsync(scratch.Path, ["rules", "--bogus"], input: "", s_quick, testContext.CancellationToken);
        Assert.AreEqual(2, rulesExtra.ExitCode, rulesExtra.ToString());

        var repoRoot = FindRepoRoot();
        Assert.IsNotNull(repoRoot, "Could not locate Ward.slnx.");
        var propsPath = Path.Combine(repoRoot, "src", "Ward.Analyzers", "buildTransitive", "ANcpLua.Ward.props");
        Assert.IsTrue(File.Exists(propsPath), $"Missing {propsPath}");
        scratch.Write("WardOff.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{s_targetFramework}</TargetFramework>
                <Ward>off</Ward>
              </PropertyGroup>
              <ItemGroup>
                <Analyzer Include="{typeof(WardAnalyzer).Assembly.Location}" />
              </ItemGroup>
              <Import Project="{propsPath}" />
            </Project>
            """);
        scratch.Write("Bad.cs", "using System; public static class Bad { public static void Go() => throw new InvalidOperationException(); }");

        var offCheck = await WardCli.RunAsync(scratch.Path, ["check", "-c", "Release", .. s_quietBuild, "--", "-m:1"], input: "", s_build, testContext.CancellationToken);
        Assert.AreEqual(5, offCheck.ExitCode, offCheck.ToString());
        Assert.Contains("Ward did not run", offCheck.Output);
    }

    private static string? FindRepoRoot([CallerFilePath] string callerPath = "") {
        string?[] candidates = [AppContext.BaseDirectory, Environment.CurrentDirectory, Path.GetDirectoryName(callerPath)];
        foreach (var start in candidates) {
            if (string.IsNullOrEmpty(start) || !Directory.Exists(start)) {
                continue;
            }

            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent) {
                if (File.Exists(Path.Combine(dir.FullName, "Ward.slnx"))) {
                    return dir.FullName;
                }
            }
        }

        return null;
    }
}
