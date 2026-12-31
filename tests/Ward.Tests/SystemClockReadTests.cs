using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Ward.Rules;

namespace Ward.Tests;

/// <summary>WD3001: system clock reads (`DateTime.Now`, `UtcNow`, `Today`, `DateTimeOffset.Now`, `UtcNow`) where `TimeProvider` exists.</summary>
[TestClass]
public sealed class SystemClockReadTests(TestContext testContext) {
    private const string AllFiveClockReads = """
        using System;

        public static class Clock {
            public static DateTime Local() => DateTime.Now;
            public static DateTime Utc() => DateTime.UtcNow;
            public static DateTime Day() => DateTime.Today;
            public static DateTimeOffset OffsetLocal() => DateTimeOffset.Now;
            public static DateTimeOffset OffsetUtc() => DateTimeOffset.UtcNow;
        }
        """;

    private const string WardCoreStub = """
        namespace Ward {
            [System.AttributeUsage(System.AttributeTargets.Assembly | System.AttributeTargets.Class | System.AttributeTargets.Struct | System.AttributeTargets.Interface | System.AttributeTargets.Enum | System.AttributeTargets.Delegate)]
            public sealed class FunctionalCoreAttribute : System.Attribute { }
        }
        """;

    [TestMethod]
    [DataRow("DateTime", "Now", "GetLocalNow()", DisplayName = "DateTime.Now")]
    [DataRow("DateTime", "UtcNow", "GetUtcNow()", DisplayName = "DateTime.UtcNow")]
    [DataRow("DateTime", "Today", "GetLocalNow().Date", DisplayName = "DateTime.Today")]
    [DataRow("DateTimeOffset", "Now", "GetLocalNow()", DisplayName = "DateTimeOffset.Now")]
    [DataRow("DateTimeOffset", "UtcNow", "GetUtcNow()", DisplayName = "DateTimeOffset.UtcNow")]
    public async Task ClockRead_IsReported_WithExpectedMessageAndSpan(string type, string member, string replacement) {
        var source = $$"""
            using System;

            public static class Clock {
                public static {{type}} Read() => {{type}}.{{member}};
            }
            """;

        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3001"));

        Assert.AreEqual(
            $"{type}.{member} reads the system clock, a hidden input; call TimeProvider's {replacement} (ward explain WD3001)",
            finding.GetMessage(CultureInfo.InvariantCulture));
        Assert.AreEqual($"{type}.{member}", source.Substring(finding.Location.SourceSpan.Start, finding.Location.SourceSpan.Length));
    }

    [TestMethod]
    [DataRow("public static DateTime Read() => DateTime.Today;", DisplayName = "expression-bodied method")]
    [DataRow("public static DateTime Read() { var day = DateTime.Today; return day; }", DisplayName = "block method body")]
    [DataRow("private static readonly DateTime s_started = DateTime.Today;", DisplayName = "field initializer")]
    [DataRow("public static DateTime Started { get; } = DateTime.Today;", DisplayName = "property initializer")]
    [DataRow("public static int Year() => DateTime.Today.Year;", DisplayName = "chained member access")]
    [DataRow("public static Func<DateTime> Read() => () => DateTime.Today;", DisplayName = "lambda")]
    [DataRow("public static DateTime Read() { static DateTime Inner() => DateTime.Today; return Inner(); }", DisplayName = "local function")]
    [DataRow("public static System.Linq.Expressions.Expression<Func<DateTime>> Read() => () => DateTime.Today;", DisplayName = "expression tree")]
    public async Task DateTimeToday_InVariousContexts_IsReported(string member) {
        var source = $$"""
            using System;

            public sealed class C {
                {{member}}
            }
            """;

        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3001"));

        Assert.AreEqual(
            "DateTime.Today reads the system clock, a hidden input; call TimeProvider's GetLocalNow().Date (ward explain WD3001)",
            finding.GetMessage(CultureInfo.InvariantCulture));
        Assert.AreEqual("DateTime.Today", source.Substring(finding.Location.SourceSpan.Start, finding.Location.SourceSpan.Length));
    }

    [TestMethod]
    public async Task UsingStaticDateTime_Today_IsReported() {
        const string source = """
            using System;
            using static System.DateTime;

            public static class Clock {
                public static DateTime Day() => Today;
            }
            """;

        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3001"));

        Assert.AreEqual(
            "DateTime.Today reads the system clock, a hidden input; call TimeProvider's GetLocalNow().Date (ward explain WD3001)",
            finding.GetMessage(CultureInfo.InvariantCulture));
        Assert.AreEqual("Today", source.Substring(finding.Location.SourceSpan.Start, finding.Location.SourceSpan.Length));
    }

    [TestMethod]
    [DataRow("public static (DateTime, DateTime, DateTime, DateTime) Constants(DateTime d) => (DateTime.MinValue, DateTime.MaxValue, DateTime.UnixEpoch, d.Date);", DisplayName = "non-clock DateTime properties")]
    [DataRow("public static (DateTimeOffset, DateTimeOffset, DateTime, DateTime, DateTime) Offsets(DateTimeOffset o) => (DateTimeOffset.MinValue, DateTimeOffset.UnixEpoch, o.Date, o.DateTime, o.UtcDateTime);", DisplayName = "non-clock DateTimeOffset properties")]
    [DataRow("public static (long, System.Diagnostics.Stopwatch) Timing() => (System.Diagnostics.Stopwatch.GetTimestamp(), System.Diagnostics.Stopwatch.StartNew());", DisplayName = "Stopwatch")]
    [DataRow("public static (DateTimeOffset, DateTimeOffset, DateTime, DateOnly) FromProvider(TimeProvider tp) => (tp.GetUtcNow(), tp.GetLocalNow(), tp.GetLocalNow().Date, DateOnly.FromDateTime(tp.GetLocalNow().DateTime));", DisplayName = "injected TimeProvider")]
    [DataRow("public static (DateTimeOffset, DateTime) FromSystemProvider() => (TimeProvider.System.GetUtcNow(), TimeProvider.System.GetLocalNow().Date);", DisplayName = "TimeProvider.System")]
    [DataRow("public static string[] Names() => [nameof(DateTime.Now), nameof(DateTime.UtcNow), nameof(DateTime.Today), nameof(DateTimeOffset.Now), nameof(DateTimeOffset.UtcNow)];", DisplayName = "nameof expressions")]
    public async Task NonClockMembersAndReplacements_AreSilent(string member) {
        var source = $$"""
            using System;

            public static class Safe {
                {{member}}
            }
            """;

        Assert.IsEmpty((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3001"));
    }

    [TestMethod]
    public async Task UserDefinedDateTimeLookalikes_AreSilent() {
        const string source = """
            namespace Custom {
                public readonly struct DateTime {
                    public static DateTime Now => default;
                    public static DateTime UtcNow => default;
                    public static DateTime Today => default;
                }

                public readonly struct DateTimeOffset {
                    public static DateTimeOffset Now => default;
                    public static DateTimeOffset UtcNow => default;
                }

                public static class Use {
                    public static (DateTime, DateTime, DateTime, DateTimeOffset, DateTimeOffset) Read() =>
                        (DateTime.Now, DateTime.UtcNow, DateTime.Today, DateTimeOffset.Now, DateTimeOffset.UtcNow);
                }
            }
            """;

        Assert.IsEmpty((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3001"));
    }

    [TestMethod]
    public async Task TimeProviderSubclasses_AreSilent_WhileUnrelatedNestedType_IsReported() {
        const string source = """
            using System;

            public abstract class BaseClock : TimeProvider {
                public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow;
                public DateTime BaseToday() => DateTime.Today;
            }

            public sealed class DerivedClock : BaseClock {
                public DateTime Local() => DateTime.Now;
                public DateTime Utc() => DateTime.UtcNow;
                public DateTimeOffset OffsetLocal() => DateTimeOffset.Now;
                public Func<DateTime> DeferredToday() {
                    static DateTime Read() => DateTime.Today;
                    return () => DateTime.Today > Read() ? DateTime.MinValue : Read();
                }

                public sealed class UnrelatedHelper {
                    public static DateTime Leakage() => DateTime.Today;
                }
            }
            """;

        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3001"));

        Assert.AreEqual(
            "DateTime.Today reads the system clock, a hidden input; call TimeProvider's GetLocalNow().Date (ward explain WD3001)",
            finding.GetMessage(CultureInfo.InvariantCulture));
        const string marker = "Leakage() => ";
        var expectedStart = source.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        Assert.AreEqual(expectedStart, finding.Location.SourceSpan.Start);
        Assert.AreEqual("DateTime.Today", source.Substring(finding.Location.SourceSpan.Start, finding.Location.SourceSpan.Length));
    }

    [TestMethod]
    [DataRow("MSTest.TestFramework")]
    [DataRow("Microsoft.VisualStudio.TestPlatform.TestFramework")]
    [DataRow("xunit.core")]
    [DataRow("xunit.v3.core")]
    [DataRow("nunit.framework")]
    [DataRow("TUnit.Core")]
    public async Task TestAssemblies_AreSilent(string testFrameworkAssembly) {
        var reference = Compiler.Library(testFrameworkAssembly, "");

        var findings = await Compiler.FindingsAsync(AllFiveClockReads, testContext.CancellationToken, reference);

        Assert.IsEmpty(findings.Only("WD3001"), string.Join('\n', findings));
    }

    [TestMethod]
    public async Task CompilationWithoutTimeProvider_IsSilent_AndWithTimeProvider_ReportsAllFive() {
        const string minimalRuntime = """
            namespace System {
                public class Object { }
                public class ValueType { }
                public struct Void { }
                public struct DateTime {
                    public static DateTime Now => default;
                    public static DateTime UtcNow => default;
                    public static DateTime Today => default;
                }
                public struct DateTimeOffset {
                    public static DateTimeOffset Now => default;
                    public static DateTimeOffset UtcNow => default;
                }
            }
            """;

        const string timeProviderStub = "namespace System { public abstract class TimeProvider { } }";

        var withoutProvider = await AnalyzeMinimalAsync(minimalRuntime, AllFiveClockReads);
        Assert.IsEmpty(withoutProvider, string.Join('\n', withoutProvider));

        var withProvider = await AnalyzeMinimalAsync(minimalRuntime, timeProviderStub, AllFiveClockReads);
        Assert.HasCount(5, withProvider, string.Join('\n', withProvider));
    }

    [TestMethod]
    public async Task FunctionalCore_TypeAndAssembly_DeferToWD8102WithoutDoubleReporting() {
        var typeCore = """
            using System;

            [Ward.FunctionalCore]
            public static class CoreClock {
                public static DateTime Local() => DateTime.Now;
                public static DateTime Utc() => DateTime.UtcNow;
                public static DateTime Day() => DateTime.Today;
                public static DateTimeOffset OffsetLocal() => DateTimeOffset.Now;
                public static DateTimeOffset OffsetUtc() => DateTimeOffset.UtcNow;
            }
            """ + WardCoreStub;

        var typeFindings = await Compiler.FindingsAsync(typeCore, testContext.CancellationToken);
        Assert.HasCount(5, typeFindings.Only("WD8102"), string.Join('\n', typeFindings));
        Assert.IsEmpty(typeFindings.Only("WD3001"), string.Join('\n', typeFindings));

        var assemblyCore = """
            using System;

            [assembly: Ward.FunctionalCore]

            public static class CoreClock {
                public static DateTime Day() => DateTime.Today;
            }
            """ + WardCoreStub;

        var assemblyFindings = await Compiler.FindingsAsync(assemblyCore, testContext.CancellationToken);
        Assert.HasCount(1, assemblyFindings.Only("WD8102"), string.Join('\n', assemblyFindings));
        Assert.IsEmpty(assemblyFindings.Only("WD3001"), string.Join('\n', assemblyFindings));
    }

    private async Task<IReadOnlyList<Diagnostic>> AnalyzeMinimalAsync(params string[] sources) {
        var trees = sources.Select(static (source, index) => CSharpSyntaxTree.ParseText(source, path: $"Minimal{index}.cs"));
        var compilation = CSharpCompilation.Create(
            "Minimal",
            trees,
            references: [],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.IsEmpty(Compiler.Errors(compilation), string.Join('\n', Compiler.Errors(compilation)));
        var diagnostics = await compilation
            .WithAnalyzers([new WD3001SystemClockReadAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(testContext.CancellationToken);
        var crashes = diagnostics.Where(static d => d.Id == "AD0001").ToList();
        Assert.IsEmpty(crashes, $"An analyzer threw:\n{string.Join('\n', crashes)}");
        return [.. diagnostics.Where(static d => d.Id == "WD3001")];
    }
}
