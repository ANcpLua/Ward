using System;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests;

/// <summary>
///     Pins how the compiler reads the switches in source that WD8901 reports (docs/rules/WD8901.md),
///     measured with Roslyn 5.12.0 on 2026-12-01. Each test runs WD8301 or WD8302 under one switch: the
///     finding in the markup stays when the switch leaves the rule on, and no markup means the switch removed it.
/// </summary>
[TestClass]
public sealed class CompilerSwitchTests(TestContext testContext)
{
    [TestMethod]
    public Task PragmaRuleNameInLowercase_LeavesRuleOn()
    {
        return VerifyAsync("WD8302", """
                                     [Ward.FunctionalCore]
                                     public static class Sharing
                                     {
                                     #pragma warning disable fp0302
                                         public static int Each(int total, int parts) => total {|WD8302:/|} parts;
                                     }
                                     """);
    }

    [TestMethod]
    public Task PragmaWarningEnable_LeavesRuleOff()
    {
        return VerifyAsync("WD8302", """
                                     [Ward.FunctionalCore]
                                     public static class Sharing
                                     {
                                     #pragma warning disable WD8302
                                     #pragma warning enable WD8302
                                         public static int Each(int total, int parts) => total / parts;
                                     }
                                     """);
    }

    [TestMethod]
    public Task CheckIdWithTitle_SwitchesRuleOff()
    {
        return VerifyAsync("WD8301", """
                                     [Ward.FunctionalCore]
                                     public static class Checks
                                     {
                                         [System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8301:Return failures as values in the functional core")]
                                         public static int Positive(int value) => value > 0 ? value : throw new System.Exception();
                                     }
                                     """);
    }

    [TestMethod]
    public Task CheckIdInLowercase_LeavesRuleOn()
    {
        return VerifyAsync("WD8301", """
                                     [Ward.FunctionalCore]
                                     public static class Checks
                                     {
                                         [System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "fp0301")]
                                         public static int Positive(int value) => value > 0 ? value : {|WD8301:throw|} new System.Exception();
                                     }
                                     """);
    }

    [TestMethod]
    public Task SuppressMessageOnLambda_LeavesRuleOn()
    {
        return VerifyAsync("WD8301", """
                                     [Ward.FunctionalCore]
                                     public static class Checks
                                     {
                                         public static System.Func<int, int> Positive()
                                             => [System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8301")] (int value)
                                                 => value > 0 ? value : {|WD8301:throw|} new System.Exception();
                                     }
                                     """);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(", Scope = \"module\"")]
    public Task AssemblySuppressionWithoutTarget_SwitchesRuleOffEverywhere(string scope)
    {
        return VerifyAsync("WD8301", $$"""
                                       [assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8301"{{scope}})]

                                       [Ward.FunctionalCore]
                                       public static class Checks
                                       {
                                           public static int Positive(int value) => value > 0 ? value : throw new System.Exception();
                                       }
                                       """);
    }

    [TestMethod]
    [DataRow("Member", "~M:Domain.Shell.Rules.Positive(System.Int32)~System.Int32")]
    [DataRow("member", "Domain.Shell+Rules.#Positive(System.Int32)")]
    [DataRow("type", "~T:Domain.Shell")]
    [DataRow("member", "~T:Domain.Shell")]
    [DataRow("namespaceanddescendants", "~N:Domain")]
    public Task AssemblySuppressionWithScopeAndTarget_SwitchesRuleOff(string scope, string target)
    {
        return VerifyAsync("WD8301", $$"""
                                       [assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8301", Scope = "{{scope}}", Target = "{{target}}")]

                                       namespace Domain
                                       {
                                           public static class Shell
                                           {
                                               [Ward.FunctionalCore]
                                               public static class Rules
                                               {
                                                   public static int Positive(int value) => value > 0 ? value : throw new System.Exception();
                                               }
                                           }
                                       }
                                       """);
    }

    [TestMethod]
    [DataRow("Scope = \"type\"")]
    [DataRow("Target = \"~T:Domain.Checks\"")]
    [DataRow("Scope = \"module\", Target = \"~T:Domain.Checks\"")]
    [DataRow("Scope = \"everything\", Target = \"~T:Domain.Checks\"")]
    [DataRow("Scope = \"namespace\", Target = \"Domain\"")]
    [DataRow("Target = \"\"")]
    public Task AssemblySuppressionThatAppliesNowhere_LeavesRuleOn(string arguments)
    {
        return VerifyAsync("WD8301", $$"""
                                       [assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8301", {{arguments}})]

                                       namespace Domain
                                       {
                                           [Ward.FunctionalCore]
                                           public static class Checks
                                           {
                                               public static int Positive(int value) => value > 0 ? value : {|WD8301:throw|} new System.Exception();
                                           }
                                       }
                                       """);
    }

    [TestMethod]
    public Task AssemblySuppressionOnNamedIndexerViaIndexerNameDocId_LeavesRuleOn()
    {
        // Roslyn 5.12.0 emits P:Domain.Box.Chars(System.Int32) from GetDocumentationCommentId() on an
        // [IndexerName("Chars")] indexer, yet resolves ~P:Domain.Box.Chars(System.Int32) to 0 symbols while
        // ~P:Domain.Box.Item(System.Int32) resolves to the indexer.
        return VerifyAsync("WD8302", """
                                     [assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8302", Scope = "member", Target = "~P:Domain.Box.Chars(System.Int32)")]

                                     namespace Domain
                                     {
                                         [Ward.FunctionalCore]
                                         public sealed class Box
                                         {
                                             [System.Runtime.CompilerServices.IndexerName("Chars")]
                                             public int this[int i] => 10 {|WD8302:/|} i;
                                         }
                                     }
                                     """);
    }

    [TestMethod]
    public Task AssemblySuppressionOnNamedIndexerViaItemDocId_SwitchesRuleOff()
    {
        return VerifyAsync("WD8302", """
                                     [assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8302", Scope = "member", Target = "~P:Domain.Box.Item(System.Int32)")]

                                     namespace Domain
                                     {
                                         [Ward.FunctionalCore]
                                         public sealed class Box
                                         {
                                             [System.Runtime.CompilerServices.IndexerName("Chars")]
                                             public int this[int i] => 10 / i;
                                         }
                                     }
                                     """);
    }

    // Generated code, measured with Roslyn 5.12.0 on 2026-12-04: WD8302 passes GeneratedCodeAnalysisFlags.None, as
    // every rule does, so a mark that takes code out of analysis removes its finding at the division.

    [TestMethod]
    [DataRow("[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]", "", "")]
    [DataRow("[System.CodeDom.Compiler.GeneratedCodeAttribute(\"tool\", \"1.0\")]", "", "")]
    [DataRow("", "[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]", "")]
    [DataRow("", "", "[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]")]
    public Task GeneratedCodeAttribute_SwitchesRuleOff(string onType, string onMember, string onEnclosingType)
    {
        return VerifyAsync("WD8302", Shares(onType, onMember, onEnclosingType, false));
    }

    [TestMethod]
    public Task GeneratedCodeAttributeThroughAlias_SwitchesRuleOff()
    {
        return VerifyAsync("WD8302", "using Made = System.CodeDom.Compiler.GeneratedCodeAttribute;\n\n"
                                     + Shares("[Made(\"tool\", \"1.0\")]", "", "", false));
    }

    [TestMethod]
    [DataRow("[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]", "")]
    [DataRow("", "[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]")]
    public Task GeneratedCodeAttributeOnUnionOrItsMember_SwitchesRuleOff(string onUnion, string onMember)
    {
        return VerifyAsync("WD8302", $$"""
                                       [Ward.FunctionalCore]
                                       public sealed record Cat(int Lives);

                                       [Ward.FunctionalCore]
                                       public sealed record Dog(int Legs);

                                       {{onUnion}}
                                       [Ward.FunctionalCore]
                                       public union Pet(Cat, Dog)
                                       {
                                           {{onMember}}
                                           public static int Each(int total, int people) => total / people;
                                       }
                                       """);
    }

    [TestMethod]
    public Task UnionWithoutGeneratedCodeAttribute_LeavesRuleOn()
    {
        return VerifyAsync("WD8302", """
                                     [Ward.FunctionalCore]
                                     public sealed record Cat(int Lives);

                                     [Ward.FunctionalCore]
                                     public sealed record Dog(int Legs);

                                     [Ward.FunctionalCore]
                                     public union Pet(Cat, Dog)
                                     {
                                         public static int Each(int total, int people) => total {|WD8302:/|} people;
                                     }
                                     """);
    }

    [TestMethod]
    [DataRow("[GeneratedCode(\"tool\", \"1.0\")]", "", "")]
    [DataRow("", "", "")]
    public Task GeneratedCodeAttribute_LeavesRuleOn(string onType, string onMember, string onEnclosingType)
    {
        return VerifyAsync("WD8302", """
                                     namespace Tool
                                     {
                                         public sealed class GeneratedCodeAttribute(string tool, string version) : System.Attribute;
                                     }

                                     """ + "namespace Probe\n{\n    using Tool;\n\n" + Shares(onType, onMember, onEnclosingType, true) + "\n}\n");
    }

    [TestMethod]
    [DataRow("    [GeneratedCode]\n    public static int P => Total() / People();")]
    [DataRow("    public static int P { [GeneratedCode] get => Total() / People(); }")]
    [DataRow("    [GeneratedCode]\n    static Shares() { var share = Total() / People(); }")]
    [DataRow("    [GeneratedCode]\n    public static readonly int Share = Total() / People();")]
    [DataRow("    [GeneratedCode]\n    public static event System.Func<int> Changed { add { var share = Total() / People(); } remove { } }")]
    [DataRow("    [GeneratedCode]\n    public static class Inner { public static int Each(int people) => Total() / people; }")]
    public Task GeneratedCodeAttributeOnMemberOrAccessor_SwitchesRuleOff(string member)
    {
        return VerifyAsync("WD8302", Members(member));
    }

    [TestMethod]
    [DataRow("    public static int Each([GeneratedCode] int people) => Total() {|WD8302:/|} people;")]
    [DataRow("    [return: GeneratedCode]\n    public static int Each(int people) => Total() {|WD8302:/|} people;")]
    [DataRow("    public static int Each(int people) { [GeneratedCode] int Share() => Total() {|WD8302:/|} people; return Share(); }")]
    [DataRow("    public static System.Func<int, int> Each() => [GeneratedCode] (int people) => Total() {|WD8302:/|} people;")]
    public Task GeneratedCodeAttributeOnParameterReturnLocalFunctionOrLambda_LeavesRuleOn(string member)
    {
        return VerifyAsync("WD8302", Members(member));
    }

    [TestMethod]
    [DataRow("    [property: GeneratedCode]\n    public static int P { get; } = Total() / People();")]
    [DataRow("    [event: GeneratedCode]\n    public static event System.Func<int>? Changed = () => Total() / People();")]
    public Task GeneratedCodeAttributeWithTheDeclarationsOwnTarget_SwitchesRuleOff(string member)
    {
        return VerifyAsync("WD8302", Members(member));
    }

    [TestMethod]
    [DataRow("    [field: GeneratedCode]\n    public static int P { get; } = Total() {|WD8302:/|} People();")]
    [DataRow("    [field: GeneratedCode]\n    public static event System.Func<int>? Changed = () => Total() {|WD8302:/|} People();")]
    [DataRow("    [method: GeneratedCode]\n    public static int P => Total() {|WD8302:/|} People();")]
    [DataRow("    [type: GeneratedCode]\n    public static int Each() => Total() {|WD8302:/|} People();")]
    public Task GeneratedCodeAttributeOnBackingFieldOrForeignTarget_LeavesRuleOn(string member)
    {
        // [field:] lands on the backing field; [method:] on a property and [type:] on a method name a target the
        // declaration does not have, so the compiler ignores the attribute (CS0657).
        return VerifyAsync("WD8302", Members(member));
    }

    [TestMethod]
    public Task GeneratedCodeAttributeOnBackingField_LeavesRuleOnAtTheName()
    {
        return VerifyAsync("WD8203", Members(
            "    [field: GeneratedCode]\n    public static System.Collections.Generic.List<int> {|WD8203:Items|} { get; } = [];"));
    }

    [TestMethod]
    public Task GeneratedCodeAttributeOnRefParameter_LeavesRuleOnAtTheParameter()
    {
        return VerifyAsync("WD8103", Members("    public static int Read([GeneratedCode] ref int {|WD8103:value|}) => value;"));
    }

    [TestMethod]
    [DataRow("class")]
    [DataRow("record")]
    public Task GeneratedCodeAttributeOnPrimaryConstructor_LeavesRuleOn(string kind)
    {
        return VerifyAsync("WD8302", $$"""
                                       [Ward.FunctionalCore]
                                       [method: System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                                       public sealed {{kind}} Shares(int People)
                                       {
                                           public static int Total() => 12;

                                           public int Each() => Total() {|WD8302:/|} People;
                                       }
                                       """);
    }

    [TestMethod]
    public Task GeneratedCodeAttributeOnPositionalProperty_SwitchesRuleOff()
    {
        return VerifyAsync("WD8203", """
                                     [Ward.FunctionalCore]
                                     public sealed record Basket([property: System.CodeDom.Compiler.GeneratedCode("tool", "1.0")] System.Collections.Generic.List<int> Items);
                                     """);
    }

    [TestMethod]
    [DataRow("field")]
    [DataRow("param")]
    public Task GeneratedCodeAttributeOnPositionalFieldOrParameter_LeavesRuleOn(string target)
    {
        return VerifyAsync("WD8203", "[Ward.FunctionalCore]\npublic sealed record Basket([" + target
                                     + ": System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")] "
                                     + "System.Collections.Generic.List<int> {|WD8203:Items|});\n");
    }

    [TestMethod]
    [DataRow("assembly")]
    [DataRow("module")]
    public Task GeneratedCodeAttributeOnAssemblyOrModule_SwitchesRuleOffInEveryFile(string target)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302",
            [
                ("Info.cs", "[" + target + ": System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n"),
                ("Shares.cs", Members("    public static int Each() => Total() / People();"))
            ], null, testContext.CancellationToken);
    }

    // A symbol with more than one declaration counts as not generated, and the walk to the enclosing symbols stops at
    // it: [GeneratedCode] on a part of a two-part type, or on a two-part type around the core type, removes nothing,
    // and neither does one on the assembly for members of such a type. One on a single member inside it still does.

    [TestMethod]
    [DataRow("[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n", "")]
    [DataRow("", "[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n")]
    public Task GeneratedCodeAttributeOnTwoPartType_LeavesRuleOn(string onCorePart, string onOtherPart)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302",
            [
                ("Shares.cs", onCorePart + "[Ward.FunctionalCore]\npublic static partial class Shares\n{\n"
                              + "    public static int Each(int total, int people) => total {|WD8302:/|} people;\n}\n"),
                ("Shares.Part.cs", onOtherPart + "public static partial class Shares\n{\n}\n")
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task GeneratedCodeAttributeOnTwoPartEnclosingType_LeavesRuleOn()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302",
            [
                ("Outer.cs", "[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\npublic static partial class Outer\n{\n"
                             + "    [Ward.FunctionalCore]\n    public static class Shares\n    {\n"
                             + "        public static int Each(int total, int people) => total {|WD8302:/|} people;\n    }\n}\n"),
                ("Outer.Part.cs", "public static partial class Outer\n{\n}\n")
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task GeneratedCodeAttributeOnAssembly_LeavesRuleOnInTwoPartType()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302",
            [
                ("Info.cs", "[assembly: System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n"),
                ("Shares.cs", "[Ward.FunctionalCore]\npublic static partial class Shares\n{\n"
                              + "    public static int Each(int total, int people) => total {|WD8302:/|} people;\n}\n"),
                ("Shares.Part.cs", "public static partial class Shares\n{\n}\n")
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    public Task GeneratedCodeAttributeOnMemberOfTwoPartType_SwitchesRuleOff()
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302",
            [
                ("Shares.cs", "[Ward.FunctionalCore]\npublic static partial class Shares\n{\n"
                              + "    [System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]\n"
                              + "    public static int Each(int total, int people) => total / people;\n}\n"),
                ("Shares.Part.cs", "public static partial class Shares\n{\n}\n")
            ], null, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow("[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]", "")]
    [DataRow("", "[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]")]
    public Task GeneratedCodeAttributeOnEitherPartOfPartialMethod_SwitchesRuleOff(string onDefinition,
        string onImplementation)
    {
        // Each part of a partial method is a symbol with one declaration, and both carry the attributes of both.
        return VerifyAsync("WD8302", $$"""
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
    [DataRow("[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]")]
    public Task GeneratedCodeAttributeOnSiblingMember_LeavesRuleOn(string onSibling)
    {
        return VerifyAsync("WD8302", $$"""
                                       [Ward.FunctionalCore]
                                       public static class Shares
                                       {
                                           {{onSibling}}
                                           public static int Twice(int value) => value * 2;

                                           public static int Each(int total, int people) => total {|WD8302:/|} people;
                                       }
                                       """);
    }

    [TestMethod]
    [DataRow("// <auto-generated>\n")]
    [DataRow("// <auto-generated/>\n")]
    [DataRow("// <autogenerated>\n")]
    [DataRow("/* <auto-generated> */\n")]
    [DataRow("// Copyright\n\n// <auto-generated/>\n")]
    [DataRow("#nullable enable\n// <auto-generated/>\n")]
    [DataRow("//------------------------------------------------------------------------------\n// <auto-generated>\n//     This code was generated by a tool.\n// </auto-generated>\n//------------------------------------------------------------------------------\n")]
    public Task AutoGeneratedHeader_SwitchesRuleOff(string header)
    {
        return VerifyInFileAsync("Shares.cs", header + Shares("", "", "", false), null);
    }

    [TestMethod]
    [DataRow("// <Auto-Generated>\n")]
    [DataRow("// auto-generated\n")]
    [DataRow("/// <auto-generated/>\n")]
    [DataRow("using System;\n// <auto-generated/>\n")]
    public Task AutoGeneratedHeader_LeavesRuleOn(string header)
    {
        return VerifyInFileAsync("Shares.cs", header + Shares("", "", "", true), null);
    }

    [TestMethod]
    [DataRow("Shares.g.cs")]
    [DataRow("Shares.g.i.cs")]
    [DataRow("Shares.designer.cs")]
    [DataRow("Shares.generated.cs")]
    [DataRow("Shares.G.CS")]
    [DataRow("TemporaryGeneratedFile_Shares.cs")]
    public Task GeneratedFileName_SwitchesRuleOff(string name)
    {
        return VerifyInFileAsync(name, Shares("", "", "", false), null);
    }

    [TestMethod]
    [DataRow("Shares.cs")]
    [DataRow("Shares.gen.cs")]
    [DataRow("Generated.cs")]
    [DataRow("Shares.g.cs.cs")]
    public Task GeneratedFileName_LeavesRuleOn(string name)
    {
        return VerifyInFileAsync(name, Shares("", "", "", true), null);
    }

    [TestMethod]
    [DataRow("Shares.cs", "", "root = true\n\n[*.cs]\ngenerated_code = true\n")]
    [DataRow("Shares.cs", "", "is_global = true\n\n[/0/Shares.cs]\ngenerated_code = true\n")]
    public Task GeneratedCodeOption_SwitchesRuleOff(string name, string header, string config)
    {
        return VerifyInFileAsync(name, header + Shares("", "", "", false), config);
    }

    [TestMethod]
    [DataRow("Shares.cs", "// <auto-generated/>\n", "root = true\n\n[*.cs]\ngenerated_code = false\n")]
    [DataRow("Shares.g.cs", "", "root = true\n\n[*.cs]\ngenerated_code = false\n")]
    public Task GeneratedCodeOptionFalse_LeavesRuleOn(string name, string header, string config)
    {
        return VerifyInFileAsync(name, header + Shares("", "", "", true), config);
    }

    [TestMethod]
    public Task GeneratedCodeOptionFalse_LeavesGeneratedCodeAttributeInPlace()
    {
        return VerifyInFileAsync("Shares.cs",
            Shares("[System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]", "", "", false),
            "root = true\n\n[*.cs]\ngenerated_code = false\n");
    }

    // M2: an analyzer that opts in with GeneratedCodeAnalysisFlags.Analyze | ReportDiagnostics keeps an error at the
    // [GeneratedCode] attribute, at the <auto-generated> comment and at the first token of a generated file.

    [TestMethod]
    public Task FindingAtGeneratedCodeAttribute_Stays()
    {
        return VerifyProbeAsync(ProbeAnalyzers.Locations, "Shares.cs", """
            {|LOCFIRST:public|} static class Outer
            {
                [{|LOCATTR:System.CodeDom.Compiler.GeneratedCode("tool", "1.0")|}]
                [Ward.FunctionalCore]
                public static class Shares
                {
                    [{|LOCATTR:System.CodeDom.Compiler.GeneratedCode("tool", "1.0")|}]
                    public static int Each(int total, int people) => total / people;
                }
            }
            """, null);
    }

    [TestMethod]
    [DataRow("Shares.cs", "{|LOCHEADER:// <auto-generated/>|}\n", null)]
    [DataRow("Shares.cs", "{|LOCHEADER:/* <autogenerated> */|}\n", null)]
    [DataRow("Shares.g.cs", "", null)]
    [DataRow("Shares.cs", "", "root = true\n\n[Shares.cs]\ngenerated_code = true\n")]
    public Task FindingInGeneratedFile_Stays(string name, string header, string? config)
    {
        return VerifyProbeAsync(ProbeAnalyzers.Locations, name, header + """
            [Ward.FunctionalCore]
            public static class Shares
            {
                public static int Each(int total, int people) => total / people;
            }
            """.Replace("[Ward", "{|LOCFIRST:[|}Ward", StringComparison.Ordinal), config);
    }

    // M3: what the analysis contexts and the options say about each mark. GENNODE marks a class or method for which
    // SyntaxNodeAnalysisContext.IsGeneratedCode is true, GENMODEL and GENTREE the first token of a tree for which
    // SemanticModelAnalysisContext and SyntaxTreeAnalysisContext say so; MARKEDGEN and NOTGEN carry
    // SyntaxTreeOptionsProvider.IsGenerated, CONFIGGEN the value of generated_code in the tree's AnalyzerConfigOptions.

    [TestMethod]
    public Task IsGeneratedCode_GeneratedCodeAttributeMarksItsSymbolsOnly()
    {
        return VerifyProbeAsync(ProbeAnalyzers.GeneratedFlags, "Shares.cs", """
            [assembly: System.Reflection.AssemblyMetadata("probe", "1")]

            public static class Plain
            {
                [{|GENNODE:System.CodeDom.Compiler.GeneratedCode|}("tool", "1.0")]
                [{|GENNODE:System.Diagnostics.CodeAnalysis.SuppressMessage|}("Functional", "WD8302")]
                public static int {|GENNODE:Each|}(int total, int people) => total / people;

                [System.Diagnostics.CodeAnalysis.SuppressMessage("Functional", "WD8302")]
                public static int Twice(int value) => value * 2;
            }

            [{|GENNODE:System.CodeDom.Compiler.GeneratedCode|}("tool", "1.0")]
            public static class {|GENNODE:Outer|}
            {
                [{|GENNODE:Ward.FunctionalCore|}]
                public static class {|GENNODE:Shares|}
                {
                    [{|GENNODE:System.Diagnostics.CodeAnalysis.SuppressMessage|}("Functional", "WD8302")]
                    public static int {|GENNODE:Each|}(int total, int people) => total / people;
                }
            }
            """, null);
    }

    [TestMethod]
    [DataRow("Shares.cs", "// <auto-generated/>\n", null)]
    [DataRow("Shares.g.cs", "", null)]
    public Task IsGeneratedCode_HeaderAndFileNameMarkTheTree(string name, string header, string? config)
    {
        return VerifyProbeAsync(ProbeAnalyzers.GeneratedFlags, name, header + """
            {|GENMODEL:{|GENTREE:using|}|} System;

            [assembly: {|GENNODE:System.Reflection.AssemblyMetadata|}("probe", "1")]

            public static class {|GENNODE:Shares|}
            {
                [{|GENNODE:System.Diagnostics.CodeAnalysis.SuppressMessage|}("Functional", "WD8302")]
                public static int {|GENNODE:Each|}(int total, int people) => total / people;
            }
            """, config);
    }

    [TestMethod]
    public Task IsGeneratedCode_GeneratedCodeOptionTrueMarksTheTree()
    {
        return VerifyProbeAsync(ProbeAnalyzers.GeneratedFlags, "Shares.cs", """
            {|GENMODEL:{|GENTREE:{|MARKEDGEN:{|CONFIGGEN:public|}|}|}|} static class {|GENNODE:Shares|}
            {
                public static int {|GENNODE:Each|}(int total, int people) => total / people;
            }
            """, "root = true\n\n[Shares.cs]\ngenerated_code = true\n");
    }

    [TestMethod]
    public Task IsGeneratedCode_GeneratedCodeOptionFalseOverridesHeaderNotAttribute()
    {
        return VerifyProbeAsync(ProbeAnalyzers.GeneratedFlags, "Shares.g.cs", """
            // <auto-generated/>
            {|NOTGEN:{|CONFIGGEN:public|}|} static class Plain
            {
                public static int Twice(int value) => value * 2;
            }

            [{|GENNODE:System.CodeDom.Compiler.GeneratedCode|}("tool", "1.0")]
            public static class {|GENNODE:Shares|}
            {
                public static int {|GENNODE:Each|}(int total, int people) => total / people;
            }
            """, "root = true\n\n[Shares.g.cs]\ngenerated_code = false\n");
    }

    [TestMethod]
    public Task IsGeneratedCode_GlobalConfigSetsTheOption()
    {
        return VerifyProbeAsync(ProbeAnalyzers.GeneratedFlags, "Shares.cs", """
            {|GENMODEL:{|GENTREE:{|MARKEDGEN:{|CONFIGGEN:public|}|}|}|} static class {|GENNODE:Shares|}
            {
            }
            """, "is_global = true\n\n[/0/Shares.cs]\ngenerated_code = true\n");
    }

    /// <summary>
    ///     A core type that divides by a parameter, so WD8302 reports the division unless a mark takes it out of
    ///     analysis. <paramref name="reported" /> puts the markup on the division.
    /// </summary>
    private static string Shares(string onType, string onMember, string onEnclosingType, bool reported)
    {
        var division = reported ? "total {|WD8302:/|} people" : "total / people";
        return $$"""
                 {{onEnclosingType}}
                 public static class Outer
                 {
                     {{onType}}
                     [Ward.FunctionalCore]
                     public static class Shares
                     {
                         {{onMember}}
                         public static int Each(int total, int people) => {{division}};
                     }
                 }
                 """;
    }

    /// <summary>A core type with <paramref name="member" />, where <c>[GeneratedCode]</c> stands for the attribute.</summary>
    private static string Members(string member)
    {
        return "[Ward.FunctionalCore]\npublic static class Shares\n{\n    public static int Total() => 12;\n\n"
               + "    public static int People() => 3;\n\n"
               + member.Replace("GeneratedCode]", "System.CodeDom.Compiler.GeneratedCode(\"tool\", \"1.0\")]",
                   StringComparison.Ordinal) + "\n}\n";
    }

    private Task VerifyProbeAsync(ImmutableArray<DiagnosticAnalyzer> probe,
        string name, string source, string? analyzerConfig)
    {
        return WardFunctionalTestHost.VerifyAnalyzersInFilesAsync(probe, [(name, source)], analyzerConfig,
            testContext.CancellationToken);
    }

    private Task VerifyInFileAsync(string name, string source, string? analyzerConfig)
    {
        return WardFunctionalTestHost.VerifyRuleInFilesAsync("WD8302", [(name, source)], analyzerConfig,
            testContext.CancellationToken);
    }

    private Task VerifyAsync(string ruleId, string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync(ruleId, source, testContext.CancellationToken);
    }
}
