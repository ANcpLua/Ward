using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Ward.Tests;

/// <summary>Verifies zero double-reporting between general Ward rules and [Ward.FunctionalCore] rules,
/// and verifies WardAttributesGenerator ([Microsoft.CodeAnalysis.Embedded]) across InternalsVisibleTo and sibling generators.</summary>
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

            [assembly: SuppressMessage("Functional", "WD8401")]

            [Ward.FunctionalCore]
            public sealed class Core(int count) {
                public static DateTime Clock() => DateTime.UtcNow;
                public static DateTime Today() => DateTime.Today;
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

        Assert.HasCount(2, findings.Only("WD8102"), "WD8102 must report DateTime.UtcNow and DateTime.Today in core.");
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
    public async Task EmbeddedWardAttributes_CompilesCleanlyAcrossInternalsVisibleToAndPartialEmbeddedAttribute() {
        var repoRoot = FindRepoRoot();
        var analyzerDll = typeof(WardAnalyzer).Assembly.Location;
        var types = await File.ReadAllTextAsync(
            Path.Combine(repoRoot, "src", "Ward.Analyzers", "buildTransitive", "sources", "WardTypes.cs"),
            testContext.CancellationToken);

        var temp = Directory.CreateTempSubdirectory("ward-ivt-");
        try {
            var domainDir = Path.Combine(temp.FullName, "Domain");
            var consumerDir = Path.Combine(temp.FullName, "Consumer");
            Directory.CreateDirectory(domainDir);
            Directory.CreateDirectory(consumerDir);

            await File.WriteAllTextAsync(Path.Combine(domainDir, "WardTypes.cs"), types, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(domainDir, "Domain.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup>
                    <InternalsVisibleTo Include="Consumer" />
                    <Analyzer Include="{analyzerDll}" />
                  </ItemGroup>
                </Project>
                """, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(domainDir, "DomainModel.cs"), """
                using Ward;
                [Ward.FunctionalCore]
                public sealed record DomainModel(EquatableArray<string> Items) {
                    public Option<string> First() => Items.AsSpan() is [var head, ..] ? new Some<string>(head) : new None();
                }
                """, testContext.CancellationToken);

            // Consumer also compiles with a second partial EmbeddedAttribute declaration (simulating xUnit/MTP/Regex generators)
            // plus GeneratedRegex to prove WardAttributesGenerator deduplicates EmbeddedAttribute with zero CS0260/CS0579/CS0436.
            await File.WriteAllTextAsync(Path.Combine(consumerDir, "Consumer.csproj"), $"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net11.0</TargetFramework>
                    <Nullable>enable</Nullable>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Domain/Domain.csproj" />
                    <Analyzer Include="{analyzerDll}" />
                  </ItemGroup>
                </Project>
                """, testContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(consumerDir, "ConsumerApp.cs"), """
                using System.Text.RegularExpressions;
                using Ward;

                namespace Microsoft.CodeAnalysis {
                    internal sealed partial class EmbeddedAttribute : System.Attribute { }
                }

                namespace App {
                    [Ward.FunctionalCore]
                    public static partial class ConsumerApp {
                        public static string Read(DomainModel model) => model.First() switch {
                            Some<string> s => s.Value,
                            None => "empty",
                        };
                    }

                    public static partial class ShellRegex {
                        [GeneratedRegex("^[a-z]+$")]
                        public static partial Regex Word();
                    }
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

    [TestMethod]
    [DataRow("internal sealed class EmbeddedAttribute", true, DisplayName = "post-initialization, not partial")]
    [DataRow("internal sealed partial class EmbeddedAttribute", true, DisplayName = "post-initialization, partial")]
    [DataRow("internal sealed partial class EmbeddedAttribute", false, DisplayName = "source output, partial")]
    public void WardAttributesGenerator_CompilesBesideAGeneratorWithItsOwnEmbeddedAttribute(string declaration, bool postInitialization) {
        var compilation = Compiler.Compile("[Ward.FunctionalCore] public sealed class PureModel { }");
        var driver = CSharpGeneratorDriver.Create(
            generators: [
                new WardAttributesGenerator().AsSourceGenerator(),
                new HandwrittenEmbeddedGenerator(declaration, postInitialization).AsSourceGenerator(),
            ],
            parseOptions: (CSharpParseOptions)compilation.SyntaxTrees[0].Options);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, testContext.CancellationToken);

        var errors = output.GetDiagnostics(testContext.CancellationToken).Where(static d => d.Severity == DiagnosticSeverity.Error);
        Assert.IsEmpty(errors, string.Join('\n', errors));
    }

    [TestMethod]
    public void WardAttributesGenerator_CoexistsWithSiblingEmbeddedAttributeGenerator_AndRespectsNoAttributesSymbol() {
        var compilation = Compiler.Compile("""
            [Ward.FunctionalCore]
            public sealed class PureModel {
                public int Value { get; init; }
            }
            """);

        var driver = CSharpGeneratorDriver.Create(
            generators: [new WardAttributesGenerator().AsSourceGenerator(), new SiblingEmbeddedGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)compilation.SyntaxTrees[0].Options);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var generatorDiagnostics,
            testContext.CancellationToken);

        Assert.IsEmpty(generatorDiagnostics.Where(static d => d.Severity >= DiagnosticSeverity.Warning),
            string.Join('\n', generatorDiagnostics));
        var errors = outputCompilation.GetDiagnostics(testContext.CancellationToken)
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.IsEmpty(errors, string.Join('\n', errors));
        Assert.IsNotNull(outputCompilation.GetTypeByMetadataName("Ward.FunctionalCoreAttribute"));

        // With WARD_NO_ATTRIBUTES defined, FunctionalCoreAttribute is omitted.
        var noAttrOptions = ((CSharpParseOptions)compilation.SyntaxTrees[0].Options).WithPreprocessorSymbols("WARD_NO_ATTRIBUTES");
        var noAttrTree = CSharpSyntaxTree.ParseText("public sealed class Plain { }", noAttrOptions, cancellationToken: testContext.CancellationToken);
        var noAttrCompilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(noAttrTree);
        var noAttrDriver = CSharpGeneratorDriver.Create(
            generators: [new WardAttributesGenerator().AsSourceGenerator()],
            parseOptions: noAttrOptions);
        noAttrDriver.RunGeneratorsAndUpdateCompilation(noAttrCompilation, out var noAttrOutput, out _,
            testContext.CancellationToken);
        Assert.IsNull(noAttrOutput.GetTypeByMetadataName("Ward.FunctionalCoreAttribute"));
    }

    private sealed class SiblingEmbeddedGenerator : IIncrementalGenerator {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterPostInitializationOutput(static post => {
                post.AddEmbeddedAttributeDefinition();
                post.AddSource("Sibling.g.cs", """
                    namespace Sibling {
                        [global::Microsoft.CodeAnalysis.Embedded]
                        internal sealed class SiblingMarkerAttribute : global::System.Attribute { }
                    }
                    """);
            });
    }

    /// <summary>Declares EmbeddedAttribute by hand, as generators older than AddEmbeddedAttributeDefinition do.</summary>
    private sealed class HandwrittenEmbeddedGenerator(string declaration, bool postInitialization) : IIncrementalGenerator {
        public void Initialize(IncrementalGeneratorInitializationContext context) {
            var source = $$"""namespace Microsoft.CodeAnalysis { {{declaration}} : global::System.Attribute { } }""";
            if (postInitialization) {
                context.RegisterPostInitializationOutput(post => post.AddSource("Embedded.g.cs", source));
            } else {
                context.RegisterSourceOutput(context.CompilationProvider.Select(static (_, _) => 0),
                    (output, _) => output.AddSource("Embedded.g.cs", source));
            }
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
