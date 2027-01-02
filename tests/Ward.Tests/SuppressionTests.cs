using Microsoft.CodeAnalysis;

namespace Ward.Tests;

/// <summary>WD4002: a disable of an experimental API's ID is its own reason; other disables need one.</summary>
[TestClass]
public sealed class SuppressionTests(TestContext testContext) {
    // Stand-ins for System.Numerics.Tensors and the OpenAI SDK, which mark their experimental APIs this way.
    private static readonly MetadataReference s_vendor = Compiler.Library("Vendor", """
        using System.Diagnostics.CodeAnalysis;

        namespace System.Numerics.Tensors {
            [Experimental("SYSLIB5001")]
            public sealed class Tensor { public int Rank => 1; }
        }

        namespace OpenAI {
            public sealed class OpenAIClient {
                [Experimental("OPENAI001")]
                public object GetAssistantClient() => new();
            }
        }
        """);

    private static readonly MetadataReference s_previewAssembly = Compiler.Library("Preview", """
        [assembly: System.Diagnostics.CodeAnalysis.Experimental("PREVIEW001")]

        namespace Preview { public static class Widget { public static int Size => 1; } }
        """);

    private static readonly Dictionary<string, string> s_optIns = new(StringComparer.Ordinal) {
        // The 2026-12-11 debunk's two IDs.
        ["SYSLIB5001"] = "public static int Rank() => new System.Numerics.Tensors.Tensor().Rank;",
        ["OPENAI001"] = "public static object Assistant(OpenAI.OpenAIClient client) => client.GetAssistantClient();",
        ["PREVIEW001"] = "public static int Size() => Preview.Widget.Size;",
    };

    private static string OptIn(string id, string pragmaIds) => $$"""
        public static class Use {
        #pragma warning disable {{pragmaIds}}
            {{s_optIns[id]}}
        #pragma warning restore {{pragmaIds}}
        }
        """;

    [TestMethod]
    [DataRow("SYSLIB5001")]
    [DataRow("OPENAI001")]
    [DataRow("PREVIEW001")]
    public async Task ADisableOfAnExperimentalIdTheCodeUsesIsNotReported(string id) {
        // The premise: without the pragma the call does not compile, so the ID is the API's opt-in.
        var withoutPragma = Compiler.Compile($"public static class Use {{ {s_optIns[id]} }}", s_vendor, s_previewAssembly);
        Assert.Contains(id, string.Join(' ', Compiler.Errors(withoutPragma).Select(static error => error.Id)));

        var findings = await Compiler.FindingsAsync(OptIn(id, id), testContext.CancellationToken, s_vendor, s_previewAssembly);

        Assert.IsEmpty(findings.Only("WD4002"));
    }

    [TestMethod]
    public async Task ADisableOfAnIdWithExpInItIsNotReported() {
        const string source = """
            #pragma warning disable MSTESTEXP
            public static class Use { }
            """;

        Assert.IsEmpty((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD4002"));
    }

    [TestMethod]
    public async Task ADisableOfAnExperimentalIdTheCodeDoesNotUseIsReported() {
        const string source = """
            public static class Use {
            #pragma warning disable SYSLIB5001
                public static int One() => 1;
            #pragma warning restore SYSLIB5001
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_vendor)).Only("WD4002");

        Assert.HasCount(1, findings);
        Assert.Contains("SYSLIB5001", findings[0].GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public async Task ADisableThatAlsoNamesAnOrdinaryWarningIsReported() {
        var findings = (await Compiler.FindingsAsync(OptIn("OPENAI001", "OPENAI001, CS0168"), testContext.CancellationToken, s_vendor)).Only("WD4002");

        Assert.HasCount(1, findings);
    }

    [TestMethod]
    public async Task ADisableWithoutAReasonIsReported() {
        const string source = """
            public static class Use {
            #pragma warning disable CA2000
                public static System.IO.Stream Open() => new System.IO.MemoryStream();
            #pragma warning restore CA2000
            }
            """;

        Assert.HasCount(1, (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD4002"));
    }

    [TestMethod]
    public async Task ADisableWithACommentIsNotReported() {
        const string source = """
            public static class Use {
            #pragma warning disable CA2000 // the caller owns the stream
                public static System.IO.Stream Open() => new System.IO.MemoryStream();
            #pragma warning restore CA2000
            }
            """;

        Assert.IsEmpty((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD4002"));
    }

    [TestMethod]
    public async Task ASuppressMessageWithoutJustificationIsReported() {
        const string source = """
            using System.Diagnostics.CodeAnalysis;

            public static class Use {
                [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope")]
                public static System.IO.Stream Open() => new System.IO.MemoryStream();
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD4002");

        Assert.HasCount(1, findings);
        Assert.Contains("CA2000", findings[0].GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public async Task ADisableThatIfLeavesOutIsNotReported() {
        const string source = """
            public static class C {
            #if NET99_0_OR_GREATER
            #pragma warning disable SYSLIB5001
                public static int Rank() => new System.Numerics.Tensors.Tensor().Rank;
            #pragma warning restore SYSLIB5001
            #endif
                public static int One() => 1;
            }
            """;

        Assert.IsEmpty((await Compiler.FindingsAsync(source, testContext.CancellationToken, s_vendor)).Only("WD4002"));
    }
}
