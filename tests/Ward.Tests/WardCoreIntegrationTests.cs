using System.Diagnostics;

namespace Ward.Tests;

/// <summary>Verifies zero double-reporting between general Ward rules and [Ward.FunctionalCore] rules,
/// and verifies buildTransitive WardAttributes ([Microsoft.CodeAnalysis.Embedded]) across InternalsVisibleTo.</summary>
[TestClass]
public sealed class WardCoreIntegrationTests(TestContext testContext) {
    private const string CoreAttr = """
        namespace Ward {
            [System.AttributeUsage(System.AttributeTargets.Assembly | System.AttributeTargets.Class | System.AttributeTargets.Struct | System.AttributeTargets.Interface | System.AttributeTargets.Enum | System.AttributeTargets.Delegate)]
            public sealed class FunctionalCoreAttribute : System.Attribute { }
        }
        """;

    [TestMethod]
    public async Task CoreCode_DoesNotDoubleReportOverlappingGeneralRules() {
        var source = """
            using System;
            using System.Diagnostics.CodeAnalysis;
            using System.Threading.Tasks;

            [Ward.FunctionalCore]
            public sealed class Core(int count) {
                public static DateTime Clock() => DateTime.UtcNow;
                public static int NoMessage() => throw new InvalidOperationException();
                public static int Stub() => throw new NotImplementedException();
                public int MutatePrimary() { count++; return count; }
                public static async void BadAsyncVoid() => await Task.Yield();
                public static async Task<int> Blocking(Task<int> work) { await Task.Yield(); return work.Result; }
                [SuppressMessage("Functional", "WD8301")]
                public static int Suppressed() => 1;
            }
            """ + CoreAttr;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        var ids = findings.Select(static f => f.Id).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("WD8102", ids, "WD8102 must report DateTime.UtcNow in core.");
        Assert.DoesNotContain("WD3001", ids, "WD3001 must not double-report inside [Ward.FunctionalCore].");

        Assert.Contains("WD8301", ids, "WD8301 must report throws in core.");
        Assert.DoesNotContain("WD1002", ids, "WD1002 must not double-report inside [Ward.FunctionalCore].");
        Assert.DoesNotContain("WD1003", ids, "WD1003 must not double-report inside [Ward.FunctionalCore].");

        Assert.Contains("WD8201", ids, "WD8201 must report primary ctor mutation in core.");
        Assert.DoesNotContain("WD3002", ids, "WD3002 must not double-report inside [Ward.FunctionalCore].");

        Assert.Contains("WD8802", ids, "WD8802 must report async work in core.");
        Assert.DoesNotContain("WD2001", ids, "WD2001 must not double-report inside [Ward.FunctionalCore].");
        Assert.DoesNotContain("WD2002", ids, "WD2002 must not double-report inside [Ward.FunctionalCore].");

        Assert.Contains("WD8901", ids, "WD8901 must report [SuppressMessage] for WD rule in core.");
        Assert.DoesNotContain("WD4002", ids, "WD4002 must not double-report WD suppressions inside [Ward.FunctionalCore].");
    }

    [TestMethod]
    public async Task EmbeddedWardAttributes_CompilesCleanlyAcrossInternalsVisibleTo() {
        var repoRoot = FindRepoRoot();
        var attrs = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "src", "Ward.Analyzers", "buildTransitive", "sources", "WardAttributes.cs"),
            testContext.CancellationToken);
        var types = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "src", "Ward.Analyzers", "buildTransitive", "sources", "WardTypes.cs"),
            testContext.CancellationToken);

        var temp = Directory.CreateTempSubdirectory("ward-ivt-");
        try {
            var domainDir = Path.Combine(temp.FullName, "Domain");
            var consumerDir = Path.Combine(temp.FullName, "Consumer");
            Directory.CreateDirectory(domainDir);
            Directory.CreateDirectory(consumerDir);

            await File.WriteAllTextAsync(Path.Combine(domainDir, "WardAttributes.cs"), attrs, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(domainDir, "WardTypes.cs"), types, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(domainDir, "Domain.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup><InternalsVisibleTo Include="Consumer" /></ItemGroup>
                </Project>
                """, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(domainDir, "DomainModel.cs"), """
                using Ward;
                [Ward.FunctionalCore]
                public sealed record DomainModel(EquatableArray<string> Items) {
                    public Option<string> First() => Items.AsSpan() is [var head, ..] ? new Some<string>(head) : new None();
                }
                """, testContext.CancellationToken);

            await File.WriteAllTextAsync(Path.Combine(consumerDir, "WardAttributes.cs"), attrs, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(consumerDir, "Consumer.csproj"), """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup><ProjectReference Include="../Domain/Domain.csproj" /></ItemGroup>
                </Project>
                """, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(consumerDir, "ConsumerApp.cs"), """
                using Ward;
                [Ward.FunctionalCore]
                public static class ConsumerApp {
                    public static string Read(DomainModel model) => model.First() switch {
                        Some<string> s => s.Value,
                        None => "empty",
                    };
                }
                """, testContext.CancellationToken);

            using var process = Process.Start(new ProcessStartInfo("dotnet", $"build \"{Path.Combine(consumerDir, "Consumer.csproj")}\" --no-incremental") {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            var stdout = await process.StandardOutput.ReadToEndAsync(testContext.CancellationToken);
            var stderr = await process.StandardError.ReadToEndAsync(testContext.CancellationToken);
            await process.WaitForExitAsync(testContext.CancellationToken);
            Assert.AreEqual(0, process.ExitCode, $"Build failed with CS0436 or other error:\n{stdout}\n{stderr}");
        } finally {
            temp.Delete(recursive: true);
        }
    }

    private static string FindRepoRoot() {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ward.slnx"))) {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Ward.slnx not found.");
    }
}
