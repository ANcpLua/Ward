using Fprog;
using Ward.Cli;
using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>`--skip-tests` reads test-ness from the project file, never from the path.</summary>
[TestClass]
public sealed class TestProjectsTests {
    [TestMethod]
    [DataRow("""<Project Sdk="MSTest.Sdk" />""")]
    [DataRow("""<Project Sdk="MSTest.Sdk/4.5.3" />""")]
    [DataRow("""<Project><Sdk Name="MSTest.Sdk" Version="4.5.3" /></Project>""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestingPlatformApplication>true</IsTestingPlatformApplication></PropertyGroup></Project>""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="xunit.v3.mtp-v2" /></ItemGroup></Project>""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" /><PackageReference Include="NUnit" /></ItemGroup></Project>""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="TUnit" /></ItemGroup></Project>""")]
    [DataRow("""<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><ItemGroup><PackageReference Include="MSTest.TestFramework" /></ItemGroup></Project>""")]
    public void ATestProjectIsOne(string project) {
        using var scratch = new ScratchDirectory();

        Assert.IsTrue(TestProjects.IsTestProject(scratch.Write("Any.csproj", project)));
    }

    [TestMethod]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk" />""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup></Project>""")]
    [DataRow("""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="Latest.Contest.Attestation" /></ItemGroup></Project>""")]
    public void ASourceProjectIsNone(string project) {
        using var scratch = new ScratchDirectory();

        Assert.IsFalse(TestProjects.IsTestProject(scratch.Write("Tests.csproj", project)));
    }

    [TestMethod]
    public void AProjectNamedByAUrlIsUnknownAndNotFetched() {
        // A pasted line can end in `[http://.../x.csproj]`; XDocument.Load(string) would open the URL and
        // throw an HttpRequestException out of `ward why`. Port 1 refuses at once, offline.
        Assert.IsNull(TestProjects.IsTestProject("http://127.0.0.1:1/App.Tests.csproj"));
    }

    [TestMethod]
    public void AProjectFileThatCannotBeReadIsUnknown() {
        using var scratch = new ScratchDirectory();

        Assert.IsNull(TestProjects.IsTestProject(Path.Combine(scratch.Path, "Missing.Tests.csproj")));
    }

    [TestMethod]
    [DataRow("/r/src/App/App.csproj", "/r/src/App/App.csproj")]
    [DataRow("/r/src/App/App.csproj::TargetFramework=net10.0", "/r/src/App/App.csproj")]
    [DataRow("SomeTarget", null)]
    public void TheProjectPathComesFromTheBuildLineSuffix(string suffix, string? expected) {
        var actual = TestProjectRules.ProjectPath(suffix) switch {
            Some<string> path => path.Value,
            None => null,
        };
        Assert.AreEqual(expected, actual);
    }
}
