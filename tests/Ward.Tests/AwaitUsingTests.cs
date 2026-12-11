using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>WD2003: its fix, `await using`, compiles wherever the rule reports.</summary>
[TestClass]
public sealed class AwaitUsingTests(TestContext testContext) {
    private static readonly Dictionary<string, string> s_cases = new(StringComparer.Ordinal) {
        // The 2026-12-11 debunk: `await using` in a lock body is CS1996.
        ["DeclarationInLock"] = """
            using System.IO;
            using System.Threading.Tasks;

            public sealed class Writer {
                private readonly object _gate = new();
                public async Task WriteAsync(string path) {
                    await Task.Yield();
                    lock (_gate) {
                        using var stream = new FileStream(path, FileMode.Create);
                        stream.WriteByte(1);
                    }
                }
            }
            """,
        ["StatementInLock"] = """
            using System.IO;
            using System.Threading.Tasks;

            public sealed class Writer {
                private readonly object _gate = new();
                public async Task WriteAsync(string path) {
                    await Task.Yield();
                    lock (_gate) {
                        using (var stream = new FileStream(path, FileMode.Create)) {
                            stream.WriteByte(1);
                        }
                    }
                }
            }
            """,
        // CS4004: no await in an unsafe context.
        ["InUnsafeBlock"] = """
            using System.IO;
            using System.Threading.Tasks;

            public static class Writer {
                public static async Task WriteAsync(string path) {
                    await Task.Yield();
                    unsafe {
                        using var stream = new FileStream(path, FileMode.Create);
                        stream.WriteByte(1);
                    }
                }
            }
            """,
        ["Plain"] = """
            using System.IO;
            using System.Threading.Tasks;

            public static class Writer {
                public static async Task WriteAsync(string path) {
                    using var stream = new FileStream(path, FileMode.Create);
                    await stream.FlushAsync();
                }
            }
            """,
        ["AfterLock"] = """
            using System.IO;
            using System.Threading.Tasks;

            public sealed class Writer {
                private readonly object _gate = new();
                private int _count;
                public async Task WriteAsync(string path) {
                    lock (_gate) {
                        _count++;
                    }

                    using var stream = new FileStream(path, FileMode.Create);
                    await stream.FlushAsync();
                }
            }
            """,
        // The lambda awaits on its own; the lock around where it is created does not hold there.
        ["AsyncLambdaInsideLock"] = """
            using System;
            using System.IO;
            using System.Threading.Tasks;

            public sealed class Writer {
                private readonly object _gate = new();
                private Func<Task>? _pending;
                public void Queue(string path) {
                    lock (_gate) {
                        _pending = async () => {
                            using var stream = new FileStream(path, FileMode.Create);
                            await stream.FlushAsync();
                        };
                    }
                }
            }
            """,
    };

    [TestMethod]
    [DataRow("DeclarationInLock")]
    [DataRow("StatementInLock")]
    [DataRow("InUnsafeBlock")]
    [DataRow("Plain")]
    [DataRow("AfterLock")]
    [DataRow("AsyncLambdaInsideLock")]
    public async Task TheFixOfEveryFindingCompiles(string name) {
        var source = s_cases[name];
        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2003");
        var fixedSource = Compiler.Edit(source, findings.Select(static finding => new TextChange(new TextSpan(finding.Location.SourceSpan.Start, 0), "await ")));

        var errors = Compiler.Errors(Compiler.Compile(fixedSource));
        Assert.IsEmpty(errors, $"WD2003 reported {findings.Count} place(s) whose fix does not compile:\n{string.Join('\n', errors)}\n{fixedSource}");
    }

    [TestMethod]
    public async Task ReportsUsingInAnUnsafeBlockWhereThePreviewLetsItAwait() {
        // With SDK 11.0.101 (2026-12-11), LangVersion preview allows await in an unsafe context.
        var source = s_cases["InUnsafeBlock"];
        var findings = (await Compiler.FindingsAsync(source, LanguageVersion.Preview, testContext.CancellationToken)).Only("WD2003");
        var fixedSource = Compiler.Edit(source, findings.Select(static finding => new TextChange(new TextSpan(finding.Location.SourceSpan.Start, 0), "await ")));

        Assert.HasCount(1, findings);
        Assert.IsEmpty(Compiler.Errors(Compiler.Compile("Test", fixedSource, LanguageVersion.Preview)));
    }

    [TestMethod]
    [DataRow("Plain")]
    [DataRow("AfterLock")]
    [DataRow("AsyncLambdaInsideLock")]
    public async Task ReportsUsingWhereAwaitCompiles(string name) {
        var findings = (await Compiler.FindingsAsync(s_cases[name], testContext.CancellationToken)).Only("WD2003");

        Assert.HasCount(1, findings);
    }
}
