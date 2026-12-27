using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8901Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8901_PragmaNamingRuleOverCoreCode_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable {|WD8901:WD8302|}
                               public static int Each(int total, int parts) => total / parts;
                           #pragma warning restore WD8302
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaNamingSeveralIds_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable CS0618, {|WD8901:WD8302|}, IDE0060, {|WD8901:WD8301|}
                               public static int Each(int total, int parts) => total / parts;
                           #pragma warning restore CS0618, WD8302, IDE0060, WD8301
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_BarePragmaOverCoreCode_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning {|WD8901:disable|}
                               public static int Each(int total, int parts) => total / parts;
                           #pragma warning restore
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaWithoutRestoreReachesLaterCoreType_Reports()
    {
        return VerifyAsync("""
                           #pragma warning disable {|WD8901:WD8803|}
                           public sealed class Shell : ICounter
                           {
                               public int Get() => 1;
                           }

                           [Ward.FunctionalCore]
                           public interface ICounter
                           {
                               int Get();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_RestoreOfAnotherRuleLeavesRegionOpen_Reports()
    {
        return VerifyAsync("""
                           #pragma warning disable {|WD8901:WD8302|}
                           public static class Shell
                           {
                               public static int Half(int value) => value / 2;
                           }
                           #pragma warning restore WD8301

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_BarePragmaRestoredForOneRuleOnly_Reports()
    {
        return VerifyAsync("""
                           #pragma warning {|WD8901:disable|}
                           public static class Shell
                           {
                               public static int Half(int value) => value / 2;
                           }
                           #pragma warning restore WD8302

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaRegionWithoutCoreCode_NoReport()
    {
        return VerifyAsync("""
                           #pragma warning disable WD8803
                           public sealed class Shell : ICounter
                           {
                               public int Get() => 1;
                           }
                           #pragma warning restore WD8803

                           #pragma warning disable
                           public static class Tools
                           {
                               public static int Half(int value) => value / 2;
                           }
                           #pragma warning restore

                           [Ward.FunctionalCore]
                           public interface ICounter
                           {
                               int Get();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaWithoutCodeBeforeRestore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable WD8302
                               // Nothing but a comment until the restore.
                           #pragma warning restore WD8302
                               public static int Twice(int value) => value * 2;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaNamingOtherIds_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable CS0618, IDE0060, CA1822, 0168
                               public static int Each(int total, int parts) => parts != 0 ? total / parts : 0;
                           #pragma warning restore CS0618, IDE0060, CA1822, 0168
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_LowercaseRuleNameSwitchesNothingOff_NoReport()
    {
        // The compiler matches pragma ids case-sensitively: fp0302 leaves WD8302 switched on.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable fp0302
                               public static int Each(int total, int parts) => parts != 0 ? total / parts : 0;
                           #pragma warning restore fp0302
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaInInactiveRegion_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #if NEVER_DEFINED
                           #pragma warning disable WD8302
                           #endif
                               public static int Each(int total, int parts) => parts != 0 ? total / parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           #pragma warning disable WD7001
                           public static class Shell
                           {
                               public static int Half(int value) => value / 2;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaInNestedCoreTypeOfShellType_Reports()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                           #pragma warning disable WD8302
                               public static int Half(int value) => value / 2;
                           #pragma warning restore WD8302

                               [Ward.FunctionalCore]
                               public static class Rules
                               {
                           #pragma warning disable {|WD8901:WD8302|}
                                   public static int Each(int total, int parts) => total / parts;
                           #pragma warning restore WD8302
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaUnderAssemblyCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public enum Kind
                           {
                           #pragma warning disable {|WD8901:WD8101|}
                               First,
                           }

                           public delegate int Pick(int value);
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaInTopLevelStatementsUnderAssemblyCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           {|CS8805:int parts = 0;|}
                           #pragma warning disable {|WD8901:WD8302|}
                           System.Console.WriteLine(10 / parts);
                           """);
    }

    [TestMethod]
    public Task WD8901_PragmaNamingItselfStays_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable {|WD8901:WD8901|}
                           #pragma warning disable {|WD8901:WD8302|}
                               public static int Each(int total, int parts) => total / parts;
                           #pragma warning restore WD8302
                           #pragma warning restore WD8901
                           }
                           """);
    }

    [TestMethod]
    [DataRow("[*.cs]\ndotnet_diagnostic.WD8901.severity = none")]
    [DataRow("[*.cs]\ndotnet_analyzer_diagnostic.category-Functional.severity = none")]
    [DataRow("is_global = true\ndotnet_diagnostic.WD8901.severity = none")]
    [DataRow("is_global = true\ndotnet_analyzer_diagnostic.category-Functional.severity = none")]
    public Task WD8901_SeverityNoneInAnalyzerConfig_Reports(string analyzerConfig)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8901", """
            [Ward.FunctionalCore]
            public static class Sharing
            {
            #pragma warning disable {|WD8901:WD8302|}
                public static int Each(int total, int parts) => total / parts;
            }
            """, analyzerConfig, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_PragmaWithReferencedMarker_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8901", """
            [Ward.FunctionalCore]
            public static class Sharing
            {
            #pragma warning disable {|WD8901:WD8302|}
                public static int Each(int total, int parts) => total / parts;
            #pragma warning restore WD8302

                [System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8301")]
                public static int Positive(int value) => value;
            }
            """, ReferencedAssemblySources.CoreTypes, testContext.CancellationToken,
            Unlocated("'[SuppressMessage]' at /0/Test0.cs(8,6)", "WD8301"));
    }

    [TestMethod]
    public Task WD8901_SuppressMessageOnCoreType_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           [SuppressMessage("Functional", "WD8401")]
                           public class Open;
                           """, Unlocated("'[SuppressMessage]' at /0/Test0.cs(4,2)", "WD8401"));
    }

    [TestMethod]
    public Task WD8901_SuppressMessageOnMemberOfCoreType_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           public static class Checks
                           {
                               [SuppressMessage("Functional", "WD8301")]
                               public static int Positive(int value) => value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
                           }
                           """, Unlocated("'[SuppressMessage]' at /0/Test0.cs(7,6)", "WD8301"));
    }

    [TestMethod]
    public Task WD8901_UnconditionalSuppressMessageOnCoreType_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           [UnconditionalSuppressMessage("Functional", "WD8401")]
                           public class Open;
                           """, Unlocated("'[UnconditionalSuppressMessage]' at /0/Test0.cs(4,2)", "WD8401"));
    }

    [TestMethod]
    public Task WD8901_UnconditionalSuppressMessageOnMemberOfCoreType_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           public static class Checks
                           {
                               [UnconditionalSuppressMessage("Functional", "WD8301")]
                               public static int Positive(int value) => value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
                           }
                           """, Unlocated("'[UnconditionalSuppressMessage]' at /0/Test0.cs(7,6)", "WD8301"));
    }

    [TestMethod]
    public Task WD8901_SuppressMessageAtAssemblyLevel_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Functional", "WD8302")]

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """, Unlocated("'[assembly: SuppressMessage]' at /0/Test0.cs(3,12)", "WD8302"));
    }

    [TestMethod]
    public Task WD8901_UnconditionalSuppressMessageAtAssemblyLevel_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: UnconditionalSuppressMessage("Functional", "WD8302")]

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """, Unlocated("'[assembly: UnconditionalSuppressMessage]' at /0/Test0.cs(3,12)", "WD8302"));
    }

    [TestMethod]
    public Task WD8901_SuppressMessageAtModuleLevel_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [module: SuppressMessage("Functional", "WD8302", Scope = "module")]

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """, Unlocated("'[module: SuppressMessage]' at /0/Test0.cs(3,10)", "WD8302"));
    }

    [TestMethod]
    public Task WD8901_CheckIdWithTitle_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               [SuppressMessage("Functional", "WD8302:Use total operations in the functional core", Justification = "<Pending>")]
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """, Unlocated("'[SuppressMessage]' at /0/Test0.cs(6,6)", "WD8302"));
    }

    [TestMethod]
    public Task WD8901_AliasNamedArgumentsAndConstant_Reports()
    {
        return VerifyAsync("""
                           using Quiet = System.Diagnostics.CodeAnalysis.SuppressMessageAttribute;

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               private const string Rule = "WD83" + "02";

                               [Quiet(checkId: Rule, category: "Functional")]
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """, Unlocated("'[SuppressMessage]' at /0/Test0.cs(8,6)", "WD8302"));
    }

    [TestMethod]
    public Task WD8901_SuppressMessageOnPartsOfACoreMember_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           public sealed class Account
                           {
                               public int Balance
                               {
                                   [SuppressMessage("Functional", "WD8301")]
                                   get => throw new InvalidOperationException();
                               }

                               public static int Run([SuppressMessage("Functional", "WD8103")] ref int value)
                               {
                                   [SuppressMessage("Functional", "WD8301")]
                                   static int Fail() => throw new InvalidOperationException();

                                   Func<int> later = [SuppressMessage("Functional", "WD8301")] () => Fail();
                                   return later() + value;
                               }
                           }
                           """,
            Unlocated("'[SuppressMessage]' at /0/Test0.cs(9,10)", "WD8301"),
            Unlocated("'[SuppressMessage]' at /0/Test0.cs(13,28)", "WD8103"),
            Unlocated("'[SuppressMessage]' at /0/Test0.cs(15,10)", "WD8301"),
            Unlocated("'[SuppressMessage]' at /0/Test0.cs(18,28)", "WD8301"));
    }

    [TestMethod]
    public Task WD8901_SuppressMessageNamingOtherIds_NoReport()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Performance", "CA1822")]
                           [assembly: SuppressMessage("Functional", "fp0302")]

                           [Ward.FunctionalCore]
                           [SuppressMessage("Style", "IDE0060:Remove unused parameter")]
                           public static class Sharing
                           {
                               [SuppressMessage("Functional", "FP03")]
                               [SuppressMessage("Functional", "FPX0302")]
                               public static int Each(int total, int parts) => parts != 0 ? total / parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_UnconditionalSuppressMessageNamingOtherIds_NoReport()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: UnconditionalSuppressMessage("Trimming", "IL2026")]

                           [Ward.FunctionalCore]
                           [UnconditionalSuppressMessage("AOT", "IL3050")]
                           public static class Sharing
                           {
                               [UnconditionalSuppressMessage("Trimming", "IL2026:Members annotated with RequiresUnreferencedCode")]
                               public static int Each(int total, int parts) => parts != 0 ? total / parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_SuppressMessageOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [SuppressMessage("Functional", "WD8803")]
                           public sealed class Shell : ICounter
                           {
                               [SuppressMessage("Unions", "WD7001")]
                               public int Get() => 1;
                           }

                           [Ward.FunctionalCore]
                           public interface ICounter
                           {
                               int Get();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_AssemblySuppressionWithoutCoreTypes_NoReport()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Unions", "WD7001")]

                           public static class Shell
                           {
                               public static int Half(int value) => value / 2;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_AssemblySuppressionTargetingCoreMember_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Functional", "WD8301", Scope = "member", Target = "~M:Domain.Checks.Positive(System.Int32)~System.Int32")]

                           namespace Domain
                           {
                               [Ward.FunctionalCore]
                               public static class Checks
                               {
                                   public static int Positive(int value) => value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
                               }
                           }
                           """, Unlocated("'[assembly: SuppressMessage]' at /0/Test0.cs(4,12)", "WD8301"));
    }

    [TestMethod]
    public Task WD8901_AssemblySuppressionTargetingTypeOrNamespaceWithCore_Reports()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "Type", Target = "~T:Domain.Shell")]
                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "namespaceanddescendants", Target = "~N:Domain")]
                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "member", Target = "Domain.Shell+Rules.#Each(System.Int32,System.Int32)")]
                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "member", Target = "~T:Domain.Shell")]

                           namespace Domain
                           {
                               public static class Shell
                               {
                                   [Ward.FunctionalCore]
                                   public static class Rules
                                   {
                                       public static int Each(int total, int parts) => total / parts;
                                   }
                               }
                           }
                           """,
            Unlocated("'[assembly: SuppressMessage]' at /0/Test0.cs(3,12)", "WD8302"),
            Unlocated("'[assembly: SuppressMessage]' at /0/Test0.cs(4,12)", "WD8302"),
            Unlocated("'[assembly: SuppressMessage]' at /0/Test0.cs(5,12)", "WD8302"),
            Unlocated("'[assembly: SuppressMessage]' at /0/Test0.cs(6,12)", "WD8302"));
    }

    [TestMethod]
    public Task WD8901_AssemblySuppressionTargetingShellCode_NoReport()
    {
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Functional", "WD8803", Scope = "type", Target = "~T:Domain.Shell")]
                           [assembly: SuppressMessage("Functional", "WD7001", Scope = "member", Target = "~M:Domain.Shell.Get")]
                           [assembly: SuppressMessage("Functional", "WD7001", Scope = "namespaceanddescendants", Target = "~N:Tools")]

                           namespace Domain
                           {
                               public sealed class Shell : ICounter
                               {
                                   public int Get() => 1;
                               }

                               [Ward.FunctionalCore]
                               public interface ICounter
                               {
                                   int Get();
                               }
                           }

                           namespace Tools
                           {
                               public static class Helpers;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_AssemblySuppressionThatSuppressesNothing_NoReport()
    {
        // As CompilerSwitchTests pins for Roslyn 5.12.0: a scope without a target, a target without a scope, a target
        // under the scope module or an unknown one, and a target that names nothing leave every diagnostic in place.
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "type")]
                           [assembly: SuppressMessage("Functional", "WD8302", Target = "~T:Sharing")]
                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "module", Target = "~T:Sharing")]
                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "everything", Target = "~T:Sharing")]
                           [assembly: SuppressMessage("Functional", "WD8302", Scope = "member", Target = "~M:Sharing.Missing")]

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                               public static int Each(int total, int parts) => parts != 0 ? total / parts : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_SuppressMessageOfItselfOnCoreType_Reports()
    {
        // The type-level attribute removes the pragma's finding, which has a location inside the type. The attribute's
        // own finding has no location, so it stays.
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           [SuppressMessage("Functional", "WD8901")]
                           public static class Sharing
                           {
                           #pragma warning disable WD8302
                               public static int Each(int total, int parts) => total / parts;
                           }
                           """, Unlocated("'[SuppressMessage]' at /0/Test0.cs(4,2)", "WD8901"));
    }

    [TestMethod]
    public Task WD8901_AssemblySuppressionOfItselfSilencesTheRule_NoReport()
    {
        // The open exit (docs/BOUNDARIES.md): a suppression of WD8901 for the whole compilation also removes the
        // findings without a location, its own among them. The README gives the CI check for it.
        return VerifyAsync("""
                           using System.Diagnostics.CodeAnalysis;

                           [assembly: SuppressMessage("Functional", "WD8901")]

                           [Ward.FunctionalCore]
                           public static class Sharing
                           {
                           #pragma warning disable WD8302
                               public static int Each(int total, int parts) => total / parts;

                               [SuppressMessage("Functional", "WD8301")]
                               public static int Positive(int value) => value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnCoreType_Reports()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           [{|WD8901:GeneratedCode("hand-written", "1.0")|}]
                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               public static int Each(int total, int people) => total / people;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnCoreTypeMessage_Reports()
    {
        return VerifyAsync("""
                           using Gen = System.CodeDom.Compiler.GeneratedCodeAttribute;

                           [Gen("hand-written", "1.0")]
                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               public static int Each(int total, int people) => total / people;
                           }
                           """,
            new DiagnosticResult("WD8901", DiagnosticSeverity.Error)
                .WithSpan(3, 2, 3, 28)
                .WithMessage(
                    "'[GeneratedCode]' on 'Shares' switches off every rule in the functional core; remove the attribute, then change the code as the findings say (ward explain WD8901)"));
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnCoreUnion_Reports()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           public readonly record struct Cat;
                           public readonly record struct Dog;

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public union Pet(Cat, Dog)
                           {
                               public static int Each(int total, int people) => total / people;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnCoreMembersAndNestedType_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.CodeDom.Compiler;

                           [Ward.FunctionalCore]
                           public sealed class Shares
                           {
                               [{|WD8901:GeneratedCode("tool", "1.0")|}]
                               public Shares() { }

                               [{|WD8901:GeneratedCode("tool", "1.0")|}]
                               public static readonly int BaseShare = 10;

                               [{|WD8901:GeneratedCode("tool", "1.0")|}]
                               public static int Each(int total, int people) => total / people;

                               public static int Value
                               {
                                   [{|WD8901:GeneratedCode("tool", "1.0")|}]
                                   get => BaseShare;
                               }

                               public static event Action? Changed
                               {
                                   [{|WD8901:GeneratedCode("tool", "1.0")|}]
                                   add { }
                                   remove { }
                               }

                               public static class Deep
                               {
                                   [{|WD8901:GeneratedCode("tool", "1.0")|}]
                                   public static class Nested
                                   {
                                       public static int Twice(int value) => value * 2;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnEnclosingTypeOfCoreType_Reports()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           public static class Outer
                           {
                               public static class Middle
                               {
                                   [Ward.FunctionalCore]
                                   public static class Shares
                                   {
                                       public static int Each(int total, int people) => total / people;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnCoreTypeUnderGeneratedCodeFalse_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              using System.CodeDom.Compiler;

                              [{|WD8901:GeneratedCode("tool", "1.0")|}]
                              [Ward.FunctionalCore]
                              public static class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """)
            ], "root = true\n\n[*.cs]\ngenerated_code = false\n", testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("{|WD8901:// <auto-generated/>|}\n")]
    [DataRow("{|WD8901:/* <autogenerated> */|}\n")]
    [DataRow("#nullable enable\n{|WD8901:// <auto-generated/>|}\n")]
    [DataRow("//------------------------------------------------------------------------------\n{|WD8901:// <auto-generated>|}\n//     This code was generated by a tool.\n// </auto-generated>\n//------------------------------------------------------------------------------\n")]
    public Task WD8901_AutoGeneratedHeaderOverCoreType_Reports(string header)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", header + """
                                       [Ward.FunctionalCore]
                                       public static class Shares
                                       {
                                           public static int Each(int total, int people) => total / people;
                                       }
                                       """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_AutoGeneratedHeaderOverNestedCoreTypeInShellType_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              // <auto-generated/>
                              public static class Shell
                              {
                                  [Ward.FunctionalCore]
                                  public static class Shares
                                  {
                                      public static int Each(int total, int people) => total / people;
                                  }
                              }
                              """)
            ], null, testContext.CancellationToken,
            new DiagnosticResult("WD8901", DiagnosticSeverity.Error)
                .WithSpan("/0/Shares.cs", 1, 1, 1, 21)
                .WithMessage(
                    "The '<auto-generated>' comment of 'Shares.cs' switches off every rule in the functional core; remove the comment, then change the code as the findings say, or, when a tool writes the file, set generated_code = true for it in .editorconfig, where the owner sees it (ward explain WD8901)"));
    }

    [TestMethod]
    [DataRow("Shares.g.cs")]
    [DataRow("TemporaryGeneratedFile_Shares.cs")]
    public Task WD8901_GeneratedFileNameOverCoreType_Reports(string fileName)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                (fileName, """
                           {|WD8901:[|}Ward.FunctionalCore]
                           public static class Shares
                           {
                               public static int Each(int total, int people) => total / people;
                           }
                           """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedFileNameMessage_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.designer.cs", """
                                       [Ward.FunctionalCore]
                                       public static class Shares
                                       {
                                           public static int Each(int total, int people) => total / people;
                                       }
                                       """)
            ], null, testContext.CancellationToken,
            new DiagnosticResult("WD8901", DiagnosticSeverity.Error)
                .WithSpan("/0/Shares.designer.cs", 1, 1, 1, 2)
                .WithMessage(
                    "The file name 'Shares.designer.cs' switches off every rule in the functional core; rename the file, then change the code as the findings say, or, when a tool writes the file, set generated_code = true for it in .editorconfig, where the owner sees it (ward explain WD8901)"));
    }

    [TestMethod]
    public Task WD8901_AutoGeneratedHeaderAndGeneratedFileNameTogether_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.g.cs", """
                                {|WD8901:// <auto-generated/>|}
                                {|WD8901:[|}Ward.FunctionalCore]
                                public static class Shares
                                {
                                    public static int Each(int total, int people) => total / people;
                                }
                                """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("root = true\n\n[*.cs]\ngenerated_code = true\n")]
    [DataRow("is_global = true\n\n[/0/Shares.g.cs]\ngenerated_code = true\n")]
    public Task WD8901_GeneratedCodeOptionTrue_NoReport(string analyzerConfig)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.g.cs", """
                                // <auto-generated/>
                                using System.CodeDom.Compiler;

                                [GeneratedCode("tool", "1.0")]
                                [Ward.FunctionalCore]
                                public static class Shares
                                {
                                    public static int Each(int total, int people) => total / people;
                                }
                                """)
            ], analyzerConfig, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("Shares.cs", "// <auto-generated/>\n")]
    [DataRow("Shares.g.cs", "")]
    public Task WD8901_GeneratedCodeOptionFalseWithHeaderOrName_NoReport(string fileName, string header)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                (fileName, header + """
                                    [Ward.FunctionalCore]
                                    public static class Shares
                                    {
                                        public static int Each(int total, int people) => total / people;
                                    }
                                    """)
            ], "root = true\n\n[*.cs]\ngenerated_code = false\n", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratorOutputPartialPartAndSuppressions_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  public static int Twice(int value) => value * 2;
                              }
                              """),
                ("Shares.g.cs", """
                                // <auto-generated/>
                                #pragma warning disable
                                using System.CodeDom.Compiler;
                                using System.Diagnostics.CodeAnalysis;

                                [GeneratedCode("generator", "1.0")]
                                public static partial class Shares
                                {
                                    [GeneratedCode("generator", "1.0")]
                                    [SuppressMessage("Functional", "WD8302")]
                                    public static int Each(int total, int people) => total / people;
                                }
                                """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_SuppressMessageInsideGeneratedCodeMember_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  public static int Twice(int value) => value * 2;
                              }
                              """),
                ("Shares.Part.cs", """
                                   using System.CodeDom.Compiler;
                                   using System.Diagnostics.CodeAnalysis;

                                   public static partial class Shares
                                   {
                                       [GeneratedCode("generator", "1.0")]
                                       [SuppressMessage("Functional", "WD8302")]
                                       public static int Each(int total, int people) => total / people;
                                   }
                                   """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnCoreTypeKinds_Reports()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public readonly struct Money(decimal Amount);

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public sealed record Order(int Id);

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public interface ICounter
                           {
                               int Get();
                           }

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public enum Kind { First }

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public delegate int Pick(int value);
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnSiblingMemberOfShellType_NoReport()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           public static class Shell
                           {
                               [GeneratedCode("tool", "1.0")]
                               public static int Helper(int value) => value * 2;

                               [Ward.FunctionalCore]
                               public static class Shares
                               {
                                   public static int Each(int total, int people) => people != 0 ? total / people : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_SuppressMessageInsideGeneratedCodeCoreType_Reports()
    {
        // R1 reports [GeneratedCode]; N4 leaves [SuppressMessage] inside a [GeneratedCode] declaration unreported.
        return VerifyAsync("""
                           using System.CodeDom.Compiler;
                           using System.Diagnostics.CodeAnalysis;

                           [{|WD8901:GeneratedCode("tool", "1.0")|}]
                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               [SuppressMessage("Functional", "WD8302")]
                               public static int Each(int total, int people) => total / people;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedMarksUnderAssemblyCoreAlone_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("AssemblyInfo.cs", "[assembly: Ward.FunctionalCore]\n"),
                ("Shares.g.cs", """
                                // <auto-generated/>
                                using System.CodeDom.Compiler;

                                [GeneratedCode("tool", "1.0")]
                                public static class Shares
                                {
                                    public static int Each(int total, int people) => total / people;
                                }
                                """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeWithMemberTarget_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.CodeDom.Compiler;

                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               [property: {|WD8901:GeneratedCode("tool", "1.0")|}]
                               public static int Value { get; } = 1;

                               [event: {|WD8901:GeneratedCode("tool", "1.0")|}]
                               public static event Action? Changed;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnPositionalProperty_Reports()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Basket([property: GeneratedCode("tool", "1.0")] List<int> Items);
                           """,
            new DiagnosticResult("WD8901", DiagnosticSeverity.Error)
                .WithSpan(5, 40, 5, 68)
                .WithMessage(
                    "'[GeneratedCode]' on 'Items' switches off every rule in the functional core; remove the attribute, then change the code as the findings say (ward explain WD8901)"));
    }

    [TestMethod]
    [DataRow("assembly", "'[GeneratedCode]' on the assembly switches off every rule in the functional core; remove the attribute, then change the code as the findings say (ward explain WD8901)")]
    [DataRow("module", "'[GeneratedCode]' on the module switches off every rule in the functional core; remove the attribute, then change the code as the findings say (ward explain WD8901)")]
    public Task WD8901_GeneratedCodeOnAssemblyOrModuleNextToCoreType_Reports(string target, string message)
    {
        var attribute = "GeneratedCode(\"tool\", \"1.0\")";
        var startColumn = target.Length + 4;
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Info.cs", "using System.CodeDom.Compiler;\n\n[" + target + ": " + attribute + "]\n"),
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """)
            ], null, testContext.CancellationToken,
            new DiagnosticResult("WD8901", DiagnosticSeverity.Error)
                .WithSpan("/0/Info.cs", 3, startColumn, 3, startColumn + attribute.Length)
                .WithMessage(message));
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnAssemblyInGeneratedConfigFile_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Info.cs", """
                            using System.CodeDom.Compiler;

                            [assembly: GeneratedCode("tool", "1.0")]
                            """),
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """)
            ], "root = true\n\n[Info.cs]\ngenerated_code = true\n", testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("assembly")]
    [DataRow("module")]
    public Task WD8901_GeneratedCodeOnAssemblyOrModuleWithAssemblyCoreAlone_NoReport(string target)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Info.cs", "[assembly: Ward.FunctionalCore]\n[" + target
                            + ": System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n"),
                ("Shares.cs", """
                              public static class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("assembly")]
    [DataRow("module")]
    public Task WD8901_GeneratedCodeOnAssemblyOrModuleWithoutCoreType_NoReport(string target)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Info.cs", "[" + target + ": System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n"),
                ("Shell.cs", """
                             public static class Shell
                             {
                                 public static int Each(int total, int people) => total / people;
                             }
                             """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnBackingField_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.CodeDom.Compiler;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               [field: GeneratedCode("tool", "1.0")]
                               public static List<int> Items { get; } = [];

                               [field: GeneratedCode("tool", "1.0")]
                               public static event Action? Changed;
                           }

                           [Ward.FunctionalCore]
                           public sealed record Basket([field: GeneratedCode("tool", "1.0")] List<int> Items);
                           """);
    }

    [TestMethod]
    [DataRow("class")]
    [DataRow("record")]
    public Task WD8901_GeneratedCodeOnPrimaryConstructor_NoReport(string kind)
    {
        return VerifyAsync($$"""
                             using System.CodeDom.Compiler;

                             [Ward.FunctionalCore]
                             [method: GeneratedCode("tool", "1.0")]
                             public sealed {{kind}} Shares(int People)
                             {
                                 public int Each(int total) => People != 0 ? total / People : 0;
                             }
                             """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnForeignTarget_NoReport()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               [method: GeneratedCode("tool", "1.0")]
                               public static int Value => 1;

                               [type: GeneratedCode("tool", "1.0")]
                               public static int Each(int total, int people) => people != 0 ? total / people : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnParamTargetOrPositionalParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               public static int Each([param: GeneratedCode("tool", "1.0")] int total, int people)
                                   => people != 0 ? total / people : 0;
                           }

                           [Ward.FunctionalCore]
                           public sealed record Basket(
                               [param: GeneratedCode("tool", "1.0")] List<int> Items,
                               [GeneratedCode("tool", "1.0")] int Limit);
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnPositionalPropertyOfShellRecordWithNestedCoreType_NoReport()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           public sealed record Shell([property: GeneratedCode("tool", "1.0")] int Count)
                           {
                               [Ward.FunctionalCore]
                               public static class Shares
                               {
                                   public static int Twice(int value) => value * 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnParameterReturnLocalFunctionOrLambda_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.CodeDom.Compiler;

                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                               [return: GeneratedCode("tool", "1.0")]
                               public static int Each([GeneratedCode("tool", "1.0")] int total, int people)
                               {
                                   [GeneratedCode("tool", "1.0")]
                                   int Share() => people != 0 ? total / people : 0;

                                   Func<int, int> twice = [GeneratedCode("tool", "1.0")] (int value) => value * 2;
                                   return twice(Share());
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeFromAnotherNamespace_NoReport()
    {
        return VerifyAsync("""
                           namespace Tool
                           {
                               public sealed class GeneratedCodeAttribute(string tool, string version) : System.Attribute;
                           }

                           namespace Domain
                           {
                               using Tool;

                               [GeneratedCode("tool", "1.0")]
                               [Ward.FunctionalCore]
                               public static class Shares
                               {
                                   public static int Each(int total, int people) => people != 0 ? total / people : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    [DataRow("Shares.cs", "/// <auto-generated/>\n")]
    [DataRow("Shares.cs", "using System;\n// <auto-generated/>\n")]
    [DataRow("Shares.cs", "// <Auto-Generated>\n")]
    [DataRow("Shares.cs", "// auto-generated\n")]
    [DataRow("Shares.gen.cs", "")]
    public Task WD8901_NonGeneratedHeaderOrFileName_NoReport(string fileName, string prefix)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                (fileName, prefix + """
                                    [Ward.FunctionalCore]
                                    public static class Shares
                                    {
                                        public static int Each(int total, int people) => people != 0 ? total / people : 0;
                                    }
                                    """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_PragmaInLeadingTriviaOfGeneratedCodeMember_Reports()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           [Ward.FunctionalCore]
                           public static class Shares
                           {
                           #pragma warning disable {|WD8901:WD8302|}
                               [{|WD8901:GeneratedCode("tool", "1.0")|}]
                               public static int Each(int total, int people) => total / people;
                           #pragma warning restore WD8302
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnTwoPartCoreType_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              using System.CodeDom.Compiler;

                              [GeneratedCode("tool", "1.0")]
                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """),
                ("Shares.Part.cs", """
                                   public static partial class Shares
                                   {
                                   }
                                   """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnTwoPartEnclosingType_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Outer.cs", """
                             using System.CodeDom.Compiler;

                             [GeneratedCode("tool", "1.0")]
                             public static partial class Outer
                             {
                                 [Ward.FunctionalCore]
                                 public static class Shares
                                 {
                                     public static int Each(int total, int people) => total / people;
                                 }
                             }
                             """),
                ("Outer.Part.cs", """
                                  public static partial class Outer
                                  {
                                  }
                                  """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnEnclosingTypeBlockedByNestedTwoPartType_NoReport()
    {
        return VerifyAsync("""
                           using System.CodeDom.Compiler;

                           [GeneratedCode("tool", "1.0")]
                           public static class Outer
                           {
                               [Ward.FunctionalCore]
                               public static partial class Shares
                               {
                                   public static int Each(int total, int people) => total / people;
                               }

                               public static partial class Shares
                               {
                               }

                               public static partial class Middle
                               {
                                   [Ward.FunctionalCore]
                                   public static class Nested
                                   {
                                       public static int Twice(int value) => value * 2;
                                   }
                               }

                               public static partial class Middle
                               {
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnAssemblyWhenEveryCoreTypeHasTwoParts_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Info.cs", "[assembly: System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n"),
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """),
                ("Shares.Part.cs", """
                                   public static partial class Shares
                                   {
                                   }
                                   """),
                ("Outer.cs", """
                             public static partial class Outer
                             {
                                 [Ward.FunctionalCore]
                                 public static class Nested
                                 {
                                     public static int Twice(int value) => value * 2;
                                 }
                             }
                             """),
                ("Outer.Part.cs", """
                                  public static partial class Outer
                                  {
                                  }
                                  """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnMemberOfTwoPartCoreType_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              using System.CodeDom.Compiler;

                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  [{|WD8901:GeneratedCode("tool", "1.0")|}]
                                  public static int Each(int total, int people) => total / people;
                              }
                              """),
                ("Shares.Part.cs", """
                                   public static partial class Shares
                                   {
                                   }
                                   """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("[{|WD8901:GeneratedCode(\"tool\", \"1.0\")|}]", "")]
    [DataRow("", "[{|WD8901:GeneratedCode(\"tool\", \"1.0\")|}]")]
    public Task WD8901_GeneratedCodeOnEitherPartOfPartialMethod_Reports(string onDefinition, string onImplementation)
    {
        return VerifyAsync($$"""
                             using System.CodeDom.Compiler;

                             [Ward.FunctionalCore]
                             public static partial class Shares
                             {
                                 {{onDefinition}}
                                 public static partial int Each(int total, int people);

                                 {{onImplementation}}
                                 public static partial int Each(int total, int people) => total / people;
                             }
                             """);
    }

    [TestMethod]
    public Task WD8901_GeneratedCodeOnModuleWhenOneCoreTypeHasOneDeclaration_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Info.cs", """
                            using System.CodeDom.Compiler;

                            [module: {|WD8901:GeneratedCode("tool", "1.0")|}]
                            """),
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  public static int Each(int total, int people) => total / people;
                              }
                              """),
                ("Shares.Part.cs", """
                                   public static partial class Shares
                                   {
                                   }
                                   """),
                ("Pricing.cs", """
                               [Ward.FunctionalCore]
                               public static class Pricing
                               {
                                   public static int Each(int total, int people) => total / people;
                               }
                               """)
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8901_PragmaInGeneratedCodePartialPartInUnmarkedFile_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8901",
            [
                ("Shares.cs", """
                              [Ward.FunctionalCore]
                              public static partial class Shares
                              {
                                  public static int Twice(int value) => value * 2;
                              }
                              """),
                ("Shares.Part.cs", """
                                   using System.CodeDom.Compiler;

                                   [GeneratedCode("tool", "1.0")]
                                   public static partial class Shares
                                   {
                                   #pragma warning disable {|WD8901:WD8302|}
                                       public static int Each(int total, int people) => total / people;
                                   #pragma warning restore WD8302
                                   }
                                   """)
            ], null, testContext.CancellationToken);
    }

    private static DiagnosticResult Unlocated(string where, string id)
    {
        return new DiagnosticResult("WD8901", DiagnosticSeverity.Error)
            .WithNoLocation()
            .WithArguments(where, id,
                "remove it and change the code as the finding says: a rule is switched off in .editorconfig, where the owner sees it");
    }

    private Task VerifyAsync(string source, params DiagnosticResult[] expected)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8901", source, testContext.CancellationToken, expected);
    }
}
