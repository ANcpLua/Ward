using System.Collections.Immutable;
using System.Text.Json;
using Fprog;
using Ward.Cli;
using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>Unit and end-to-end tests for SARIF-backed `ward check` and `--json` output.</summary>
[TestClass]
public sealed class SarifAndJsonTests(TestContext testContext) {
    private static readonly TimeSpan s_quick = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_build = TimeSpan.FromMinutes(4);
    private static readonly string s_targetFramework = $"net{Environment.Version.Major}.0";
    private static readonly string[] s_quietBuild = ["-nodeReuse:false", "-p:UseSharedCompilation=false"];

    [TestMethod]
    public void ParseArgs_HandlesJsonFlag_CustomTargetsDetection_AndSarifArgPlacement() {
        var checkJson = BuildAnalysis.ParseCheckArgs(["App.csproj", "--json", "--skip-tests", "--", "-m:1"]);
        Assert.IsFalse(checkJson.ShowHelp);
        Assert.IsTrue(checkJson.Json);
        Assert.IsTrue(checkJson.SkipTests);
        Assert.IsFalse(checkJson.HasCustomTargets);

        var withSarif = BuildAnalysis.WithSarifArgs(checkJson.BuildArgs.AsImmutableArray(), "/tmp/sarif", "/tmp/sarif/ward.targets");
        var dashDash = withSarif.IndexOf("--");
        var sarifDirIndex = withSarif.IndexOf("-p:WardSarifDir=/tmp/sarif");
        var targetsIndex = withSarif.IndexOf("-p:CustomAfterMicrosoftCommonTargets=/tmp/sarif/ward.targets");
        Assert.IsGreaterThan(0, dashDash, string.Join(' ', withSarif));
        Assert.IsGreaterThan(0, sarifDirIndex, string.Join(' ', withSarif));
        Assert.IsGreaterThan(0, targetsIndex, string.Join(' ', withSarif));
        Assert.IsLessThan(dashDash, sarifDirIndex);
        Assert.IsLessThan(dashDash, targetsIndex);

        // User-provided CustomAfterMicrosoftCommonTargets disables SARIF injection before or after `--`.
        Assert.IsTrue(BuildAnalysis.ParseCheckArgs(["-p:CustomAfterMicrosoftCommonTargets=custom.targets"]).HasCustomTargets);
        Assert.IsTrue(BuildAnalysis.ParseCheckArgs(["-p:Foo=1;CustomAfterMicrosoftCommonTargets=custom.targets"]).HasCustomTargets);
        Assert.IsTrue(BuildAnalysis.ParseCheckArgs(["--", "/property:CustomAfterMicrosoftCommonTargets=custom.targets"]).HasCustomTargets);

        // `ward why --json` parses cleanly and allows literal `--json` after `--`.
        switch (BuildAnalysis.ParseWhyArgs(["--json", "--skip-tests", "line1"])) {
            case Ok<WhyOptions> ok:
                Assert.IsTrue(ok.Value.Json);
                Assert.IsTrue(ok.Value.SkipTests);
                Assert.AreEqual("line1", Assert.ContainsSingle(ok.Value.Lines.AsImmutableArray()));
                break;
            case Error<string> err:
                Assert.Fail(err.Reason);
                break;
        }
    }

    [TestMethod]
    public void SarifReadDirectory_FiltersNotesAndSuppressed_ParsesSpansAndWD0000_AndSkipsCorruptFiles() {
        using var scratch = new ScratchDirectory();
        var csPath = Path.Combine(scratch.Path, "src", "App File.cs");
        var csUri = new Uri(csPath).AbsoluteUri;
        var projectPath = Path.Combine(scratch.Path, "src", "App.csproj");

        scratch.Write("a.project", projectPath + "\n");
        scratch.Write("a.sarif", $$"""
            {
              "version": "2.1.0",
              "runs": [
                {
                  "results": [
                    {
                      "ruleId": "WD0000",
                      "level": "warning",
                      "message": { "text": "Ward ran on App (4 files)" }
                    },
                    {
                      "ruleId": "WD1002",
                      "level": "warning",
                      "message": { "text": "'InvalidOperationException' is thrown without a message" },
                      "locations": [
                        {
                          "physicalLocation": {
                            "artifactLocation": { "uri": "{{csUri}}" },
                            "region": { "startLine": 12, "startColumn": 9, "endLine": 12, "endColumn": 43 }
                          }
                        }
                      ]
                    },
                    {
                      "ruleId": "WD1002",
                      "level": "warning",
                      "message": { "text": "suppressed finding" },
                      "suppressions": [ { "kind": "inSource" } ],
                      "locations": [
                        {
                          "physicalLocation": {
                            "artifactLocation": { "uri": "{{csUri}}" },
                            "region": { "startLine": 20, "startColumn": 9, "endLine": 20, "endColumn": 43 }
                          }
                        }
                      ]
                    },
                    {
                      "ruleId": "CA1050",
                      "level": "note",
                      "message": { "text": "hidden info diagnostic" }
                    },
                    {
                      "ruleId": "CS0168",
                      "level": "warning",
                      "message": { "text": "unused variable" },
                      "locations": [
                        {
                          "physicalLocation": {
                            "artifactLocation": { "uri": "{{csUri}}" },
                            "region": { "startLine": 30, "startColumn": 13, "endLine": 30, "endColumn": 14 }
                          }
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """);
        scratch.Write("corrupt.sarif", "{ not valid json");

        var capture = Sarif.ReadDirectory(scratch.Path);
        Assert.AreEqual(1, capture.FileCount);
        var run = Assert.ContainsSingle(capture.Runs);
        Assert.AreEqual("App", run.AssemblyName);
        Assert.AreEqual(4, run.Files);
        Assert.IsTrue(run.Project is Some<string> { Value: var runProj } && runProj == projectPath);

        Assert.HasCount(2, capture.Diagnostics);
        var wd = capture.Diagnostics.Single(static d => d.Id == "WD1002");
        Assert.AreEqual(csPath, wd.Path);
        Assert.AreEqual(12, wd.Line);
        Assert.AreEqual(9, wd.Column);
        Assert.AreEqual(12, wd.EndLine);
        Assert.AreEqual(43, wd.EndColumn);
        Assert.IsTrue(wd.Project is Some<string> { Value: var diagProj } && diagProj == projectPath);

        var cs = capture.Diagnostics.Single(static d => d.Id == "CS0168");
        Assert.AreEqual("warning", cs.Severity);
    }

    [TestMethod]
    public async Task WhyJson_EmitsStructuredSchemaWithRulesAndOtherDiagnostics() {
        using var scratch = new ScratchDirectory();
        _ = scratch.Write("src/App/App.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        _ = scratch.Write("tests/App.Tests/App.Tests.csproj", """<Project Sdk="MSTest.Sdk" />""");
        // On macOS, temp directories live under /var -> /private/var while the child process sees /private/var as cwd.
        var rootPath = OperatingSystem.IsMacOS() && scratch.Path.StartsWith("/var/", StringComparison.Ordinal) && Directory.Exists("/private" + scratch.Path)
            ? "/private" + scratch.Path
            : scratch.Path;
        var resolvedAppProj = Path.Combine(rootPath, "src", "App", "App.csproj");
        var resolvedTestProj = Path.Combine(rootPath, "tests", "App.Tests", "App.Tests.csproj");
        var input = string.Join('\n',
            $"{rootPath}/src/App/Orders.cs(10,5,10,40): warning WD1002: 'InvalidOperationException' is thrown without a message (ward explain WD1002) [{resolvedAppProj}]",
            $"{rootPath}/tests/App.Tests/OrderTests.cs(4,9): warning WD1002: 'InvalidOperationException' is thrown without a message (ward explain WD1002) [{resolvedTestProj}]",
            $"{rootPath}/src/App/Orders.cs(15,1): warning CS0168: unused [{resolvedAppProj}]") + "\n";

        var result = await WardCli.RunAsync(scratch.Path, ["why", "--json", "--skip-tests"], input, s_quick, testContext.CancellationToken);
        Assert.AreEqual(1, result.ExitCode, result.ToString());

        using var doc = JsonDocument.Parse(result.Output);
        var root = doc.RootElement;
        Assert.AreEqual(1, root.GetProperty("exitCode").GetInt32());
        Assert.AreEqual(1, root.GetProperty("findingCount").GetInt32());
        Assert.AreEqual(1, root.GetProperty("sourceCount").GetInt32());
        Assert.AreEqual(0, root.GetProperty("testCount").GetInt32());
        Assert.AreEqual(1, root.GetProperty("skippedTestCount").GetInt32());
        Assert.AreEqual(0, root.GetProperty("unknownProjectCount").GetInt32());

        var rules = root.GetProperty("rules");
        Assert.AreEqual(1, rules.GetArrayLength());
        var group = rules[0];
        Assert.AreEqual("WD1002", group.GetProperty("id").GetString());
        Assert.IsGreaterThan(0, group.GetProperty("fix").GetArrayLength());
        Assert.IsFalse(string.IsNullOrWhiteSpace(group.GetProperty("leaveAlone").GetString()));

        var finding = group.GetProperty("findings")[0];
        Assert.AreEqual("src/App/Orders.cs", finding.GetProperty("path").GetString());
        Assert.AreEqual(10, finding.GetProperty("line").GetInt32());
        Assert.AreEqual(5, finding.GetProperty("column").GetInt32());
        Assert.AreEqual(10, finding.GetProperty("endLine").GetInt32());
        Assert.AreEqual(40, finding.GetProperty("endColumn").GetInt32());
        Assert.AreEqual("src/App/App.csproj", finding.GetProperty("project").GetString());
        Assert.IsFalse(finding.GetProperty("isTest").GetBoolean());

        Assert.AreEqual(1, root.GetProperty("otherDiagnostics").GetProperty("CS0168").GetInt32());
    }

    [TestMethod]
    public async Task CheckJson_EndToEnd_ReadsSarifSpans_SkipsSuppressedAndTests_AndFallsBackForCustomTargets() {
        using var scratch = new ScratchDirectory();
        var analyzerDll = typeof(WardAnalyzer).Assembly.Location;
        scratch.Write("WardDemo.slnx", """
            <Solution>
              <Project Path="src/App/App.csproj" />
              <Project Path="tests/App.Tests/App.Tests.csproj" />
            </Solution>
            """);
        scratch.Write("src/App/App.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>{s_targetFramework}</TargetFramework></PropertyGroup>
              <ItemGroup>
                <Analyzer Include="{analyzerDll}" />
                <CompilerVisibleProperty Include="WardCheck" />
              </ItemGroup>
            </Project>
            """);
        scratch.Write("src/App/Orders.cs", """
            using System;

            namespace App;

            public static class Orders {
                public static void Active() => throw new InvalidOperationException();

            #pragma warning disable WD1002 // justified suppression must stay excluded from SARIF findings
                public static void Suppressed() => throw new InvalidOperationException();
            #pragma warning restore WD1002
            }
            """);
        scratch.Write("tests/App.Tests/App.Tests.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{s_targetFramework}</TargetFramework>
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
              <ItemGroup>
                <Analyzer Include="{analyzerDll}" />
                <CompilerVisibleProperty Include="WardCheck" />
              </ItemGroup>
            </Project>
            """);
        scratch.Write("tests/App.Tests/OrderTests.cs", """
            using System;

            namespace App.Tests;

            public static class OrderTests {
                public static void InTests() => throw new InvalidOperationException();
            }
            """);

        // 1. Default SARIF-backed JSON run with --skip-tests: 2 projects analyzed, 1 active source finding,
        //    1 suppressed finding excluded, 1 test finding skipped, exact SARIF endLine/endColumn populated.
        var sarifRun = await WardCli.RunAsync(
            scratch.Path,
            ["check", "WardDemo.slnx", "--json", "--skip-tests", .. s_quietBuild],
            input: "",
            s_build,
            testContext.CancellationToken);

        Assert.AreEqual(1, sarifRun.ExitCode, sarifRun.ToString());
        using (var doc = JsonDocument.Parse(sarifRun.Output)) {
            var root = doc.RootElement;
            Assert.AreEqual(1, root.GetProperty("exitCode").GetInt32());
            Assert.IsTrue(root.GetProperty("buildSucceeded").GetBoolean());
            Assert.AreEqual("sarif", root.GetProperty("source").GetString());
            Assert.AreEqual(2, root.GetProperty("projectsAnalyzed").GetInt32());
            Assert.IsGreaterThanOrEqualTo(2, root.GetProperty("filesAnalyzed").GetInt32());
            Assert.AreEqual(1, root.GetProperty("findingCount").GetInt32());
            Assert.AreEqual(1, root.GetProperty("sourceCount").GetInt32());
            Assert.AreEqual(0, root.GetProperty("testCount").GetInt32());
            Assert.AreEqual(1, root.GetProperty("skippedTestCount").GetInt32());
            Assert.AreEqual(0, root.GetProperty("buildErrors").GetArrayLength());

            var group = root.GetProperty("rules")[0];
            Assert.AreEqual("WD1002", group.GetProperty("id").GetString());
            var finding = group.GetProperty("findings")[0];
            Assert.AreEqual("src/App/Orders.cs", finding.GetProperty("path").GetString());
            Assert.AreEqual(6, finding.GetProperty("line").GetInt32());
            Assert.IsGreaterThan(0, finding.GetProperty("column").GetInt32());
            Assert.AreEqual(6, finding.GetProperty("endLine").GetInt32());
            Assert.IsGreaterThan(finding.GetProperty("column").GetInt32(), finding.GetProperty("endColumn").GetInt32());
            Assert.AreEqual("src/App/App.csproj", finding.GetProperty("project").GetString());
            Assert.IsFalse(finding.GetProperty("isTest").GetBoolean());
        }

        // 2. When the user supplies CustomAfterMicrosoftCommonTargets, `ward check` does not clobber it and falls back to console parsing.
        var customTargets = scratch.Write("custom.targets", "<Project />");
        var consoleRun = await WardCli.RunAsync(
            scratch.Path,
            ["check", "src/App/App.csproj", "--json", $"-p:CustomAfterMicrosoftCommonTargets={customTargets}", .. s_quietBuild],
            input: "",
            s_build,
            testContext.CancellationToken);

        Assert.AreEqual(1, consoleRun.ExitCode, consoleRun.ToString());
        using (var doc = JsonDocument.Parse(consoleRun.Output)) {
            var root = doc.RootElement;
            Assert.AreEqual("console", root.GetProperty("source").GetString());
            Assert.AreEqual(1, root.GetProperty("projectsAnalyzed").GetInt32());
            Assert.AreEqual(1, root.GetProperty("findingCount").GetInt32());
        }

        // 3. Projects defaulting MSBuildTreatWarningsAsErrors=true in Release (like ANcpLua.NET.Sdk) must not fail on WD0000.
        scratch.Write("src/Strict/Strict.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{s_targetFramework}</TargetFramework>
                <TreatWarningsAsErrors Condition="'$(TreatWarningsAsErrors)' == ''">true</TreatWarningsAsErrors>
                <MSBuildTreatWarningsAsErrors Condition="'$(MSBuildTreatWarningsAsErrors)' == ''">true</MSBuildTreatWarningsAsErrors>
              </PropertyGroup>
              <ItemGroup>
                <Analyzer Include="{analyzerDll}" />
                <CompilerVisibleProperty Include="WardCheck" />
              </ItemGroup>
            </Project>
            """);
        scratch.Write("src/Strict/Clean.cs", "namespace Strict; public static class Clean { public static int Ok() => 1; }");

        var strictRun = await WardCli.RunAsync(
            scratch.Path,
            ["check", "src/Strict/Strict.csproj", "-c", "Release", "--json", .. s_quietBuild],
            input: "",
            s_build,
            testContext.CancellationToken);

        Assert.AreEqual(0, strictRun.ExitCode, strictRun.ToString());
        using (var doc = JsonDocument.Parse(strictRun.Output)) {
            var root = doc.RootElement;
            Assert.AreEqual(0, root.GetProperty("exitCode").GetInt32());
            Assert.IsTrue(root.GetProperty("buildSucceeded").GetBoolean());
            Assert.AreEqual("sarif", root.GetProperty("source").GetString());
            Assert.AreEqual(1, root.GetProperty("projectsAnalyzed").GetInt32());
            Assert.AreEqual(0, root.GetProperty("findingCount").GetInt32());
        }
    }

    [TestMethod]
    public void JsonOutput_SerializesBuildErrors_NullProject_AndCleanExitZero() {
        var failed = BuildAnalysis.SummarizeCheck(
            [
                "/r/App.cs(4,5): warning WD1002: 'InvalidOperationException' is thrown without a message",
                "/r/Broken.cs(9,1): error CS1002: ; expected [/r/Broken.csproj]",
            ],
            buildExitCode: 1,
            "/r",
            skipTests: false,
            ImmutableDictionary<string, bool>.Empty);

        using (var doc = JsonDocument.Parse(JsonOutput.RenderCheck(failed))) {
            var root = doc.RootElement;
            Assert.AreEqual(4, root.GetProperty("exitCode").GetInt32());
            Assert.IsFalse(root.GetProperty("buildSucceeded").GetBoolean());
            Assert.AreEqual("console", root.GetProperty("source").GetString());
            Assert.AreEqual(1, root.GetProperty("unknownProjectCount").GetInt32());
            Assert.AreEqual(JsonValueKind.Null, root.GetProperty("rules")[0].GetProperty("findings")[0].GetProperty("project").ValueKind);
            var err = Assert.ContainsSingle(root.GetProperty("buildErrors").EnumerateArray().Select(static e => e.GetString()!).ToList());
            Assert.Contains("CS1002", err);
        }

        var clean = BuildAnalysis.RenderWhyReport(
            ImmutableArray<string>.Empty,
            "/r",
            skipTests: false,
            rebuilt: false,
            ImmutableDictionary<string, bool>.Empty);
        using (var doc = JsonDocument.Parse(JsonOutput.RenderWhy(clean))) {
            var root = doc.RootElement;
            Assert.AreEqual(0, root.GetProperty("exitCode").GetInt32());
            Assert.AreEqual(0, root.GetProperty("findingCount").GetInt32());
            Assert.AreEqual(0, root.GetProperty("rules").GetArrayLength());
        }
    }
}
