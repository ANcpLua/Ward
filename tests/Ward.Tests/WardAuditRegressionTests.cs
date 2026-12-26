using System.Collections.Immutable;
using Fprog;
using Microsoft.CodeAnalysis;
using Ward.Cli.Core;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Tests;

/// <summary>Regression tests for the 2026-12-25 analyzer and CLI audit findings.</summary>
[TestClass]
public sealed class AuditRegressionTests(TestContext testContext) {
    private static readonly MetadataReference s_aspNetStub = Compiler.Library("AspNetStub", """
        namespace Microsoft.AspNetCore.Http {
            public interface IResult { }
            public static class Results {
                public static IResult BadRequest(object? error = null) => null!;
                public static IResult Problem(string? detail = null) => null!;
                public static IResult Json(object? data) => null!;
            }
        }
        namespace Microsoft.AspNetCore.Mvc {
            public abstract class ControllerBase { }
        }
        namespace Microsoft.AspNetCore.Mvc.RazorPages {
            public abstract class PageModel { }
        }
        """);

    private static readonly MetadataReference s_optionalExceptionLib = Compiler.Library("OptionalExceptionLib", """
        using System;
        namespace ThirdParty {
            public sealed class OptionalMessageException(string? message = null) : Exception(message);
            public sealed class NotImplementedException : Exception {
                public NotImplementedException() { }
                public NotImplementedException(string message) : base(message) { }
            }
        }
        """);

    private static readonly MetadataReference s_experimentalCtorAndIndexerLib = Compiler.Library("ExpMemberLib", """
        using System.Diagnostics.CodeAnalysis;
        namespace ExpVendor {
            public sealed class Widget {
                [Experimental("VND0001")]
                public Widget() { }
                public Widget(int x) { }
                [Experimental("VND0002")]
                public int this[int i] => i;
                [Experimental("VND0003")]
                public static Widget operator +(Widget a, Widget b) => a;
            }
        }
        """);

    private static readonly MetadataReference s_resultStub = Compiler.Library("ResultStub", """
        using System;
        using System.Threading.Tasks;
        namespace ErrorOr {
            public readonly struct ErrorOr<T> {
                public bool IsError => false;
                public Task<ErrorOr<T>> ThenDoAsync(Func<T, Task> action) => Task.FromResult(this);
                public Task<ErrorOr<T>> NextAsync() => Task.FromResult(this);
            }
        }
        """);

    // Findings #1, #2, #3, #8, #21: SQL hole detection (parenthesized write, +=, object initializer, ??, composite +, source!, collection expression join)
    [TestMethod]
    public async Task SqlHoles_ParenthesizedWrite_ObjectInitializer_CompoundAssign_Coalesce_CompositeAdd_AndJoin() {
        const string source = """
            using System.Collections.Generic;
            using System.Data.Common;

            public sealed class FakeCommand : DbCommand {
                public override string CommandText { get; set; } = "";
                public override int CommandTimeout { get; set; }
                public override System.Data.CommandType CommandType { get; set; }
                public override bool DesignTimeVisible { get; set; }
                public override System.Data.UpdateRowSource UpdatedRowSource { get; set; }
                protected override DbConnection? DbConnection { get; set; }
                protected override DbParameterCollection DbParameterCollection => null!;
                protected override DbTransaction? DbTransaction { get; set; }
                public override void Cancel() { }
                public override int ExecuteNonQuery() => 0;
                public override object? ExecuteScalar() => null;
                public override void Prepare() { }
                protected override DbParameter CreateDbParameter() => null!;
                protected override DbDataReader ExecuteDbDataReader(System.Data.CommandBehavior behavior) => null!;
            }

            public static class SqlAudit {
                private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

                public static void ParenthesizedReassign(DbCommand cmd, string table) {
                    var source = Quote(table);
                    (source) = table;
                    cmd.CommandText = $"SELECT id FROM {source}";
                }

                public static void ObjectInitializer(string name) {
                    _ = new FakeCommand { CommandText = $"SELECT id FROM users WHERE name = '{name}'" };
                }

                public static void CompoundAssign(DbCommand cmd, string name) {
                    cmd.CommandText += $" WHERE name = '{name}'";
                }

                public static void CoalesceAndComposite(DbCommand cmd, string? overrideSql, string name, bool cond) {
                    cmd.CommandText = overrideSql ?? $"SELECT id FROM users WHERE name = '{name}'";
                    cmd.CommandText = (cond ? "SELECT 1" : $"SELECT id FROM users WHERE name = '{name}'") + " LIMIT 1";
                }

                public static void NonMutatingNullForgivingAndCollectionJoin(DbCommand cmd, string table, string a, string b) {
                    var source = Quote(table);
                    _ = source!.Length;
                    cmd.CommandText = $"SELECT id FROM {source}";
                    cmd.CommandText = $"SELECT {string.Join(", ", [Quote(a), Quote(b)])} FROM users";
                    cmd.CommandText = $"SELECT {string.Join(", ", (IEnumerable<string>)new[] { Quote(a), Quote(b) })} FROM users";
                }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        var wd5001 = findings.Only("WD5001");
        var wd5002 = findings.Only("WD5002");

        Assert.HasCount(4, wd5001, string.Join('\n', wd5001));
        Assert.HasCount(1, wd5002, string.Join('\n', wd5002));
        Assert.Contains("'source'", wd5002[0].GetMessage(CultureInfo.InvariantCulture));
    }

    // Finding #4: AsyncVoid overload returning Func<int> and generic async void method group
    [TestMethod]
    public async Task AsyncVoid_NonTaskOverloadAndGenericMethodGroup_ReportWD2005NotWD2001() {
        const string source = """
            using System;
            using System.Threading.Tasks;

            public static class Runner {
                public static void Run(Action a) => a();
                public static int Run(Func<int> f) => f();
            }

            public sealed class Worker {
                public void Start() => Runner.Run(Process);
                private async void Process() => await Task.Yield();
                public Action Make() => Handle<int>;
                private async void Handle<T>() => await Task.Yield();
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        Assert.IsEmpty(findings.Only("WD2001"), string.Join('\n', findings));
        Assert.HasCount(2, findings.Only("WD2005"), string.Join('\n', findings));
    }

    // Findings #5, #6, #11, #12: WD2002 named args, nameof, static lambda CancellationToken, synchronous top-level with nested async lambda
    [TestMethod]
    public async Task BlockingWait_NamedArgs_Nameof_StaticLambdaToken_AndTopLevelSync() {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public static class BlockingAudit {
                public static async Task NamedWaitAll(Task[] all) {
                    await Task.Yield();
                    Task.WaitAll(millisecondsTimeout: 500, tasks: all);
                }

                public static async Task NamedWait(Task t, CancellationToken stop) {
                    await Task.Yield();
                    t.Wait(cancellationToken: stop, millisecondsTimeout: 500);
                }

                public static async Task<string> NameOfResult(Task<int> task) {
                    await Task.Yield();
                    return nameof(Task<int>.Result) + nameof(task.Result);
                }

                public static Task StaticLambdaNoOuterToken(CancellationToken stop) =>
                    Task.Run(static () => Thread.Sleep(5));
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2002");
        Assert.HasCount(3, findings, string.Join('\n', findings));
        Assert.Contains("await Task.WhenAll(all).WaitAsync(TimeSpan.FromMilliseconds(500))", findings[0].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("await t.WaitAsync(TimeSpan.FromMilliseconds(500), stop)", findings[1].GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("await Task.Delay(5)", findings[2].GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("stop", findings[2].GetMessage(CultureInfo.InvariantCulture));

        // Finding #12: top-level sync statements with nested async lambda must not trigger WD2002
        const string topLevel = """
            using System;
            using System.Threading.Tasks;
            Func<Task> work = async () => await Task.Yield();
            Console.WriteLine(Task.FromResult(1).Result);
            """;
        var topCompilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "TopLevelTest",
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(topLevel, path: "Program.cs")],
            Compiler.Compile("public static class Dummy {}").References,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(OutputKind.ConsoleApplication, nullableContextOptions: NullableContextOptions.Enable));
        Assert.IsEmpty(Compiler.Errors(topCompilation));
        var topDiagnostics = await topCompilation.WithAnalyzers(Compiler.Analyzers).GetAnalyzerDiagnosticsAsync(testContext.CancellationToken);
        Assert.IsEmpty(topDiagnostics.Where(static d => d.Id == "WD2002"));
    }

    // Finding #7: WD1004 wrapped call, parenthesized (ex), using static Results
    [TestMethod]
    public async Task ExceptionDetailsInResponse_WrappedCall_Parenthesized_AndUsingStatic() {
        const string source = """
            using System;
            using Microsoft.AspNetCore.Http;
            using static Microsoft.AspNetCore.Http.Results;

            public static class Endpoints {
                public static IResult Wrapped() {
                    try { throw new InvalidOperationException("boom"); }
                    catch (Exception ex) { return Results.BadRequest(string.Concat("Failed: ", ex.Message)); }
                }

                public static IResult Parenthesized() {
                    try { throw new InvalidOperationException("boom"); }
                    catch (Exception ex) { return Results.BadRequest((ex).Message); }
                }

                public static IResult UsingStatic() {
                    try { throw new InvalidOperationException("boom"); }
                    catch (Exception ex) { return Problem(ex.Message); }
                }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_aspNetStub)).Only("WD1004");
        Assert.HasCount(3, findings, string.Join('\n', findings));
    }

    // Review follow-up on 2a014a2: 24-arm switch arms beyond 16 still report WD5001, and capped `+` products cover every branch.
    [TestMethod]
    public async Task SqlHoles_ManySwitchArmsAndCappedAddProduct_CoverEveryBranch() {
        static string SwitchWithHole(int armIndex) =>
            "using System.Data.Common;\npublic static class Q {\n public static void Many(DbCommand cmd, int kind, string name) {\n  cmd.CommandText = kind switch {\n" +
            string.Join("\n", Enumerable.Range(1, 24).Select(i => i == armIndex ? $"   {i} => $\"SELECT * FROM t WHERE name = '{{name}}'\"," : $"   {i} => \"SELECT {i}\",")) +
            "\n   _ => \"SELECT 0\",\n  };\n }\n}\n";

        var early = (await Compiler.FindingsAsync(SwitchWithHole(3), testContext.CancellationToken)).Only("WD5001");
        var late = (await Compiler.FindingsAsync(SwitchWithHole(20), testContext.CancellationToken)).Only("WD5001");
        Assert.HasCount(1, early, string.Join('\n', early));
        Assert.HasCount(1, late, string.Join('\n', late));

        const string productSource = """
            using System.Data.Common;
            public static class ProductSql {
                public static void Build(DbCommand cmd, int a, int b, string name) {
                    var prefix = a switch {
                        1 => "SELECT 1", 2 => "SELECT 2", 3 => "SELECT 3", 4 => "SELECT 4",
                        5 => "SELECT 5", 6 => "SELECT 6", 7 => "SELECT 7", _ => "SELECT 8"
                    };
                    var suffix = b switch {
                        1 => " WHERE 1=1", 2 => " WHERE 2=2", 3 => " WHERE 3=3", 4 => " WHERE 4=4",
                        _ => $" WHERE name = '{name}'"
                    };
                    cmd.CommandText = (a switch {
                        1 => "SELECT 1", 2 => "SELECT 2", 3 => "SELECT 3", 4 => "SELECT 4",
                        5 => "SELECT 5", _ => "SELECT 6"
                    }) + (b switch {
                        1 => " WHERE 1=1", 2 => " WHERE 2=2", 3 => " WHERE 3=3", 4 => " WHERE 4=4",
                        _ => $" WHERE name = '{name}'"
                    });
                    _ = prefix + suffix;
                }
            }
            """;

        var productFindings = (await Compiler.FindingsAsync(productSource, testContext.CancellationToken)).Only("WD5001");
        Assert.IsNotEmpty(productFindings);
    }

    // Review follow-up on 2a014a2: WD1004 walks through string forwarding calls, not custom helpers or non-string projections.
    [TestMethod]
    public async Task ExceptionDetailsInResponse_ForwardsStringMethodsOnly_IgnoresHashAndLength() {
        const string source = """
            using System;
            using System.Security.Cryptography;
            using System.Text;
            using Microsoft.AspNetCore.Http;

            public static class SafeEndpoints {
                private static string HashTag(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..8];
                private static string Record(Exception ex) { Console.Error.WriteLine(ex); return "id"; }

                public static IResult Direct() { try { return Results.Json(1); } catch (Exception ex) { return Results.Problem(ex.Message); } }
                public static IResult Concat() { try { return Results.Json(1); } catch (Exception ex) { return Results.Problem(string.Concat("x ", ex.Message)); } }
                public static IResult Trimmed() { try { return Results.Json(1); } catch (Exception ex) { return Results.Problem(ex.Message.Trim()); } }
                public static IResult Hashed() { try { return Results.Json(1); } catch (Exception ex) { return Results.Problem("Error " + HashTag(ex.Message)); } }
                public static IResult Logged() { try { return Results.Json(1); } catch (Exception ex) { return Results.Problem("Error " + Record(ex)); } }
                public static IResult MinLength() { try { return Results.Json(1); } catch (Exception ex) { return Results.Json(Math.Min(ex.Message.Length, 5)); } }
                public static IResult RawLength() { try { return Results.Json(1); } catch (Exception ex) { return Results.Json(ex.Message.Length); } }
                public static IResult ContainsFlag() { try { return Results.Json(1); } catch (Exception ex) { return Results.Json(ex.Message.Contains("timeout")); } }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_aspNetStub)).Only("WD1004");
        Assert.HasCount(3, findings, string.Join('\n', findings));
    }

    // Finding #20: WD7003 flags `new Pet() { }`
    [TestMethod]
    public async Task UnionRules_EmptyObjectInitializer() {
        const string source = """
            public sealed record Cat;
            public sealed record Dog;
            public union Pet(Cat, Dog);

            public static class UnionAudit {
                public static Pet EmptyInit() => new Pet() { };
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        Assert.HasCount(1, findings.Only("WD7003"));
    }

    // Finding #10: WD1101 unwraps ConfigureAwait for tap exemption and real method name
    [TestMethod]
    public async Task DiscardedResult_UnwrapsConfigureAwait() {
        const string source = """
            using System.Threading.Tasks;
            using ErrorOr;

            public static class ResultAudit {
                public static async Task Run(ErrorOr<int> r) {
                    await r.ThenDoAsync(_ => Task.CompletedTask).ConfigureAwait(false);
                    await r.NextAsync().ConfigureAwait(false);
                }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_resultStub)).Only("WD1101");
        var single = Assert.ContainsSingle(findings);
        Assert.Contains("'NextAsync'", single.GetMessage(CultureInfo.InvariantCulture));
    }

    // Findings #13 & #14: WD2003 using(File.OpenRead(path)) and WD2004 static/private controller/page helpers
    [TestMethod]
    public async Task AwaitUsing_ExpressionOpenRead_AndTaskRun_StaticAndPrivateHelpers() {
        const string source = """
            using System.IO;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using Microsoft.AspNetCore.Mvc.RazorPages;

            public static class Reader {
                public static async Task ReadAsync(string path) {
                    using (File.OpenRead(path)) { await Task.Yield(); }
                }
            }

            public sealed class HomeController : ControllerBase {
                public static Task<int> Helper() => Task.Run(() => 1);
            }

            public sealed class IndexModel : PageModel {
                private Task<int> OnGetHelper() => Task.Run(() => 1);
                public static Task<int> OnGetStatic() => Task.Run(() => 1);
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken, s_aspNetStub);
        Assert.IsEmpty(findings.Only("WD2003"), string.Join('\n', findings));
        Assert.IsEmpty(findings.Only("WD2004"), string.Join('\n', findings));
    }

    // Findings #15, #16, #18, #19: WD1001, WD1002, WD3002 ref/out, WD6001 reverse covariance
    [TestMethod]
    public async Task SwallowedException_OptionalMessageException_PrimaryCtorRefOut_AndReverseCovariance() {
        const string source = """
            using System;
            using System.Collections.Generic;
            using System.Collections.Immutable;

            public sealed class MiscAudit(int start) {
                public static string? NullForgiving() { try { return "ok"; } catch (Exception) { return null!; } }
                public static string? CastNull() { try { return "ok"; } catch (Exception) { return (string?)null; } }
                public static int NegatedParen() { try { return 1; } catch (Exception) { return -(1); } }
                public static IEnumerable<int> YieldBreak() {
                    int value;
                    try { value = 1; } catch (Exception) { yield break; }
                    yield return value;
                }

                public static void OptionalCtor() => throw new ThirdParty.OptionalMessageException();
                public static void ThirdPartyNotImpl() => throw new ThirdParty.NotImplementedException();

                public void WriteOut() => int.TryParse("0", out start);
                public void WriteRef() => Bump(ref start);
                private static void Bump(ref int x) => x++;

                public static bool CovariantArray(ImmutableList<string> a, object[] b) => a.Equals(b);
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken, s_optionalExceptionLib);
        Assert.HasCount(4, findings.Only("WD1001"), string.Join('\n', findings.Only("WD1001")));
        Assert.HasCount(2, findings.Only("WD1002"), string.Join('\n', findings.Only("WD1002")));
        Assert.HasCount(2, findings.Only("WD3002"), string.Join('\n', findings.Only("WD3002")));
        Assert.HasCount(1, findings.Only("WD6001"), string.Join('\n', findings.Only("WD6001")));
    }

    // Findings #17 & #23: WD4002 experimental ctor/indexer/operator + global::SuppressMessage + custom MyApp.System
    [TestMethod]
    public async Task Suppression_ExperimentalCtorIndexerOperator_AndAliasQualifiedSuppressMessage() {
        const string source = """
            using ExpVendor;
            using sda = System.Diagnostics.CodeAnalysis;

            public static class ExpUse {
            #pragma warning disable VND0001
                public static Widget Make() => new Widget();
            #pragma warning restore VND0001

            #pragma warning disable VND0002
                public static int Index(Widget w) => w[0];
            #pragma warning restore VND0002

            #pragma warning disable VND0003
                public static Widget Add(Widget a, Widget b) => a + b;
            #pragma warning restore VND0003

                [sda::SuppressMessage("Design", "CA1000")]
                public static void Unjustified() { }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_experimentalCtorAndIndexerLib)).Only("WD4002");
        var single = Assert.ContainsSingle(findings);
        Assert.Contains("CA1000", single.GetMessage(CultureInfo.InvariantCulture));
    }

    // Finding #22 & #23: Ward.Cli help mentions .NET 11 and ProjectSuffix matches multi-targeted builds
    [TestMethod]
    public async Task Cli_HelpTargetsNet11_AndCheckReportsMultiTargetedProjectErrors() {
        using var scratch = new ScratchDirectory();
        var help = await WardCli.RunAsync(scratch.Path, ["help"], input: "", TimeSpan.FromSeconds(30), testContext.CancellationToken);
        Assert.Contains(".NET 11 SDK or later", help.Output);

        scratch.Write("Multi.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup>
            </Project>
            """);
        scratch.Write("Broken.cs", "public static class Broken { public static int X => \"not an int\"; }");
        var check = await WardCli.RunAsync(scratch.Path, ["check", "-nodeReuse:false", "-p:UseSharedCompilation=false"], input: "", TimeSpan.FromMinutes(4), testContext.CancellationToken);
        Assert.AreEqual(3, check.ExitCode, check.ToString());
        Assert.Contains("Multi.csproj", check.Error);
    }

    [TestMethod]
    public async Task WD7001_CustomNonNullableUnion_OrPrecedence_AndSingleLeafClosedClass() {
        const string source = """
            using System;
            public readonly record struct Some<T>(T Value) where T : notnull;
            public readonly record struct None;
            [System.Runtime.CompilerServices.Union]
            public readonly struct NonNullOption<T> : System.Runtime.CompilerServices.IUnion where T : notnull {
                private static readonly object s_none = new None();
                private readonly bool _isSome;
                private readonly T? _value;
                public NonNullOption(Some<T> some) { _isSome = true; _value = some.Value; }
                public NonNullOption(None none) { }
                public object Value => _isSome && _value is not null ? new Some<T>(_value) : s_none;
            }
            public interface IMarker { string Name { get; } }
            public sealed record Cat(string Name) : IMarker;
            public sealed record Dog(string Name) : IMarker;
            public union Pet(Cat, Dog);
            public closed record SingleBase : IMarker { public string Name => "b"; }
            public sealed record OnlyLeaf : SingleBase;

            public static class Cases {
                public static int OptExpr(NonNullOption<int> opt) => opt switch {
                    Some<int> s => s.Value,
                    _ => 0,
                };
                public static int OptStmt(NonNullOption<int> opt) {
                    switch (opt) {
                        case Some<int> s: return s.Value;
                        default: return 0;
                    }
                }
                public static int OrVar(Pet p) => p switch {
                    Cat => 1,
                    (IMarker or null) and var x => x is null ? 0 : 2,
                };
                public static int SingleLeaf(SingleBase b) => b switch {
                    IMarker => 1,
                };
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD7001");
        Assert.HasCount(4, findings, string.Join('\n', findings));

        var optExprMsg = findings[0].GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("write what it stands for: None (", optExprMsg);
        Assert.DoesNotContain("or null", optExprMsg);

        var optStmtMsg = findings[1].GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("write what it stands for: None (", optStmtMsg);
        Assert.DoesNotContain("or null", optStmtMsg);

        var orVarMsg = findings[2].GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("(Dog or null) and (IMarker or null) and var x", orVarMsg);

        var singleLeafMsg = findings[3].GetMessage(CultureInfo.InvariantCulture);
        Assert.Contains("write what it stands for: OnlyLeaf", singleLeafMsg);
    }

    [TestMethod]
    public async Task WD1004_WD1002_WD2002_WD2005_And_SqlHoles_EdgeCases() {
        var multiParamExceptionLib = Compiler.Library("MultiExLib", """
            namespace MultiExLib {
                public class CodedException : System.Exception {
                    public CodedException() { }
                    public CodedException(string tag, int code) : base(tag) { }
                }
            }
            """);

        const string source = """
            using System;
            using System.Data;
            using System.Data.Common;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;

            namespace Microsoft.AspNetCore.Http {
                public static class Results {
                    public static object Problem(string detail) => detail;
                    public static object BadRequest(object value) => value;
                }
            }

            public static class Runner {
                public static void Run(Action<int> a) => a(1);
                public static void Run(Func<string, Task> f) { }
            }

            public sealed class EdgeHost {
                public static object ResponseCondition(bool flag) {
                    try { if (flag) throw new InvalidOperationException("x"); return new object(); }
                    catch (Exception ex) { return Results.Problem(ex.StackTrace is null ? "no trace" : "has trace"); }
                }

                public static object ResponseComparison(bool flag) {
                    try { if (flag) throw new InvalidOperationException("x"); return new object(); }
                    catch (Exception ex) { return Results.BadRequest(ex.Message != ""); }
                }

                public static void ThrowMultiRequiredCtor() => throw new MultiExLib.CodedException();

                public static async Task NamedSleep() {
                    await Task.Yield();
                    Thread.Sleep(millisecondsTimeout: 50);
                }

                public void StartMismatchedOverload() => Runner.Run(OnInt);
                private async void OnInt(int x) => await Task.Yield();

                public static void SqlConditionalAndUnwrap(DbCommand? cmd, string name) {
                    cmd?.CommandText = $"SELECT id FROM users WHERE name = '{name}'";
                    if (cmd is not null) {
                        cmd.CommandText = ($"SELECT id FROM users WHERE name = '{name}'")!;
                        cmd.CommandText = (string)$"SELECT id FROM users WHERE name = '{name}'";
                    }
                }

                public static void SqlInParamNotWrite(DbCommand cmd) {
                    var table = "users";
                    Observe(in table);
                    cmd.CommandText = $"SELECT id FROM {table}";
                }

                private static void Observe(in string value) => _ = value.Length;
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken, multiParamExceptionLib);

        Assert.IsEmpty(findings.Only("WD1004"), string.Join('\n', findings.Only("WD1004")));
        Assert.IsEmpty(findings.Only("WD1002"), string.Join('\n', findings.Only("WD1002")));

        var wd2002 = Assert.ContainsSingle(findings.Only("WD2002"));
        Assert.Contains("Task.Delay(50)", wd2002.GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("millisecondsTimeout:", wd2002.GetMessage(CultureInfo.InvariantCulture));

        Assert.IsEmpty(findings.Only("WD2001"), string.Join('\n', findings.Only("WD2001")));
        Assert.ContainsSingle(findings.Only("WD2005"));

        Assert.HasCount(3, findings.Only("WD5001"), string.Join('\n', findings.Only("WD5001")));
        Assert.IsEmpty(findings.Only("WD5002"), string.Join('\n', findings.Only("WD5002")));
    }

    [TestMethod]
    public void CliCore_WhyIgnoresOldAlIds_SplitsMultiArgLines_AndScaffoldHandlesBandEqualsAndCatalogContent() {
        var alLines = ImmutableArray.Create(
            "/src/A.cs(10,5): warning AL1305: legacy blocking wait [/src/A.csproj]",
            "/src/B.cs(20,5): warning AL1309: legacy catch [/src/B.csproj]");
        Assert.IsEmpty(BuildAnalysis.ExtractProjectPaths(alLines));
        var alReport = BuildAnalysis.RenderWhyReport(alLines, "/src", skipTests: false, rebuilt: false, ImmutableDictionary<string, bool>.Empty);
        Assert.AreEqual(0, alReport.FindingCount);
        Assert.Contains("AL1305", alReport.Output);
        Assert.Contains("AL1309", alReport.Output);

        var split = BuildAnalysis.SplitArgumentLines([
            "/src/A.cs(10,5): warning WD1001: msg a [/src/A.csproj]",
            "/src/B.cs(20,5): warning WD2002: msg b [/src/B.csproj]",
        ]);
        Assert.HasCount(2, split);
        var multiReport = BuildAnalysis.RenderWhyReport(split, "/src", skipTests: false, rebuilt: false, ImmutableDictionary<string, bool>.Empty);
        Assert.AreEqual(2, multiReport.FindingCount);

        switch (ScaffoldCore.ParseArgs(["MyNewRule", "--band=2"])) {
            case Ok<ScaffoldRequest> ok:
                Assert.AreEqual("MyNewRule", ok.Value.Name);
                Assert.AreEqual(2, ok.Value.Band);
                break;
            case Error<string> err:
                Assert.Fail(err.Reason);
                break;
        }

        switch (ScaffoldCore.ParseArgs(["MyNewRule", "--bogus"])) {
            case Ok<ScaffoldRequest>:
                Assert.Fail("Unknown flag must fail.");
                break;
            case Error<string>:
                break;
        }

        var firstResult = ScaffoldCore.Build(ScaffoldCore.Marker, new("FirstRule", 9)) switch {
            Ok<ScaffoldResult> ok => ok.Value,
            Error<string> err => throw new InvalidOperationException(err.Reason),
        };
        Assert.AreEqual("WD9001", firstResult.Id);

        var secondResult = ScaffoldCore.Build(firstResult.UpdatedCatalog, new("SecondRule", 9)) switch {
            Ok<ScaffoldResult> ok => ok.Value,
            Error<string> err => throw new InvalidOperationException(err.Reason),
        };
        Assert.AreEqual("WD9002", secondResult.Id);

        Assert.IsFalse(Catalog.Find("").IsSome);
        Assert.IsFalse(Catalog.Find("   ").IsSome);
        Assert.IsFalse(Catalog.FindDropped("").IsSome);
        var emptyExplain = Text.ExplainAll([""]);
        Assert.AreEqual(2, emptyExplain.ExitCode);
        var colonExplain = Text.ExplainAll([":"]);
        Assert.AreEqual(2, colonExplain.ExitCode);
    }

    [TestMethod]
    public async Task Phase2_QuietBugAuditRegressions() {
        const string source = """
            using System;
            using System.Diagnostics.CodeAnalysis;
            using System.IO;
            using System.Threading;
            using System.Threading.Tasks;

            public sealed class ErrorOr<T> {
                public bool IsError => false;
                public Task<ErrorOr<T>> ThenAsync(Func<T, Task<ErrorOr<T>>> next) => Task.FromResult(this);
            }

            public static class ErrorOrExtensions {
                public static Task<ErrorOr<T>> ElseDoAsync<T>(this Task<ErrorOr<T>> task, Action<string> log) => task;
            }

            public sealed class RunnerHost {
                public static void RunNum(Action<long> a) => a(1);
                public static Task RunNum(Func<int, Task> f) => Task.CompletedTask;

                public static void RunExtra(Action a) => a();
                public static Task RunExtra(Func<Task> f, CancellationToken ct) => Task.CompletedTask;
            }

            public static class RunnerHostExtensions {
                public static void RunExt(this RunnerHost r, Action a) => a();
                public static Task RunExt(this RunnerHost r, Func<Task> f) => Task.CompletedTask;
            }

            public sealed record Cat(string Name);
            public sealed record Dog(string Name);
            public union Pet(Cat, Dog);
            public union IntReading(double, int?);

            public sealed class Phase2Host {
                public void Wire(RunnerHost host) {
                    RunnerHost.RunNum(OnLong);
                    RunnerHost.RunExtra(OnExtra);
                    host.RunExt(OnExt);
                    RunnerHost.RunExtra(OnRethrow);
                    RunnerHost.RunExtra(OnFinallyThrow);
                    RunnerHost.RunExtra(OnCleanCatch);
                }

                private async void OnLong(long x) => await Task.Yield();
                private async void OnExtra() => await Task.Yield();
                private async void OnExt() => await Task.Yield();

                private async void OnRethrow() {
                    try { await Task.Yield(); }
                    catch (IOException) { throw; }
                    catch (Exception) { }
                }

                private async void OnFinallyThrow() {
                    try { await Task.Yield(); }
                    catch (Exception) { }
                    finally { throw new InvalidOperationException("boom"); }
                }

                private async void OnCleanCatch() {
                    try { await Task.Yield(); }
                    catch (IOException) { }
                    catch (Exception) { }
                }

                public async void OnGenericEvent<T>(object sender, T e) where T : EventArgs => await Task.Yield();

                public static IntReading EmptyNullableValueCase() => default;

                public static bool BadOutSwitch(out Pet result) {
                    result = default(Pet) switch {
                        Cat c => c,
                        Dog d => d,
                    };
                    return true;
                }

                public static int PetNullableWithLaterNull(Pet? pet) => pet switch {
                    Cat => 1,
                    Dog => 2,
                    { } => 3,
                    null => 4,
                };

                public static async Task AsyncTapChaining(ErrorOr<int> r) {
                    await r.ThenAsync(x => Task.FromResult(r)).ElseDoAsync(_ => { });
                    await r.ThenAsync(x => Task.FromResult(r));
                }

                [SuppressMessage(category: "Design", checkId: "CA1000:DoNotDeclareStaticMembersOnGenericTypes")]
                public static void NamedSuppressMessage() { }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        var wd2001 = findings.Only("WD2001").Select(static d => d.GetMessage(CultureInfo.InvariantCulture)).ToArray();
        Assert.HasCount(1, wd2001, string.Join('\n', wd2001));
        Assert.Contains("OnExt", wd2001[0]);

        var wd2005 = findings.Only("WD2005").Select(static d => d.GetMessage(CultureInfo.InvariantCulture)).ToArray();
        Assert.HasCount(4, wd2005, string.Join('\n', wd2005));
        Assert.IsTrue(wd2005.Any(static m => m.Contains("OnLong")));
        Assert.IsTrue(wd2005.Any(static m => m.Contains("OnExtra")));
        Assert.IsTrue(wd2005.Any(static m => m.Contains("OnRethrow")));
        Assert.IsTrue(wd2005.Any(static m => m.Contains("OnFinallyThrow")));
        Assert.IsFalse(wd2005.Any(static m => m.Contains("OnCleanCatch") || m.Contains("OnGenericEvent")));

        var wd7003 = Assert.ContainsSingle(findings.Only("WD7003"));
        Assert.Contains("Pet", wd7003.GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("IntReading", wd7003.GetMessage(CultureInfo.InvariantCulture));

        var wd7001 = Assert.ContainsSingle(findings.Only("WD7001"));
        Assert.Contains("delete it", wd7001.GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("stands for: null", wd7001.GetMessage(CultureInfo.InvariantCulture));

        var wd1101 = Assert.ContainsSingle(findings.Only("WD1101"));
        Assert.Contains("ThenAsync", wd1101.GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("ElseDoAsync", wd1101.GetMessage(CultureInfo.InvariantCulture));

        var wd4002 = Assert.ContainsSingle(findings.Only("WD4002"));
        Assert.Contains("CA1000", wd4002.GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public async Task Phase3_LowCoverageFixes_AnalyzerAndCore() {
        const string source = """
            using System.Collections.Immutable;
            using System.Diagnostics.CodeAnalysis;
            using System.Threading.Tasks;
            using static System.Threading.Tasks.Task;
            using Microsoft.AspNetCore.Mvc;

            namespace Microsoft.AspNetCore.Mvc {
                public abstract class ControllerBase { }
            }

            public sealed class StaticRunController : ControllerBase {
                public Task<int> Index() => Run(() => 42);
            }

            public static class Phase3Cases {
                public static bool SetVsNullableArray(ImmutableHashSet<int> set, ImmutableArray<int>? maybe) =>
                    set.Equals(maybe);

                [ExcludeFromCodeCoverage(Justification = "Intentional platform glue")]
                public static int JustifiedBranch(bool flag) => flag ? 1 : 0;

                [ExcludeFromCodeCoverage]
                public static int UnjustifiedBranch(bool flag) => flag ? 1 : 0;
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        var wd2004 = Assert.ContainsSingle(findings.Only("WD2004"));
        Assert.Contains("Index", wd2004.GetMessage(CultureInfo.InvariantCulture));

        var wd6001 = Assert.ContainsSingle(findings.Only("WD6001"));
        Assert.Contains("unwrap the nullable array and compare elements with SetEquals", wd6001.GetMessage(CultureInfo.InvariantCulture));

        var wd4001 = Assert.ContainsSingle(findings.Only("WD4001"));
        Assert.Contains("UnjustifiedBranch", wd4001.GetMessage(CultureInfo.InvariantCulture));
        Assert.DoesNotContain("JustifiedBranch", wd4001.GetMessage(CultureInfo.InvariantCulture));

        Assert.IsTrue(TestProjectRules.IsTestProject(new([], [("isTestProject", "true")], [])));
        Assert.IsTrue(TestProjectRules.IsTestProject(new([], [("istestingplatformapplication", "TRUE")], [])));

        var quoted = "' (ward explain WD5001) x' is written into CommandText (ward explain WD5001)";
        Assert.AreEqual("' (ward explain WD5001) x' is written into CommandText", Text.StripHint(quoted));
        Assert.AreEqual(@"src\App.cs", Text.RelativePath(@"C:\repo\src\App.cs", @"C:\repo"));
        Assert.AreEqual("src/App.cs", Text.RelativePath("/repo/src/App.cs", "/repo/"));

        Assert.Contains("WD1001", Text.RulesList());
        Assert.Contains("WD1001", Text.Brief());
        var explainDropped = Text.ExplainAll(["AL1700", "WD1001"]);
        Assert.AreEqual(0, explainDropped.ExitCode);
        Assert.Contains("AL1700 is not in Ward", explainDropped.Output);
        Assert.Contains("WD1001", explainDropped.Output);
    }

    [TestMethod]
    public async Task Phase3_CliGenRejectsUnknownFlags_AndNewProtectsExistingAnalyzerFile() {
        var timeout = TimeSpan.FromSeconds(30);
        using var scratch = new ScratchDirectory();
        scratch.Write("Ward.slnx", "<Solution />");
        scratch.Write("src/Ward.Cli/Catalog.cs", $"public static class Catalog {{\n{ScaffoldCore.Marker}\n}}\n");
        Directory.CreateDirectory(Path.Combine(scratch.Path, "src", "Ward.Analyzers", "Rules"));

        var genHelp = await WardCli.RunAsync(scratch.Path, ["gen", "--help"], input: "", timeout, testContext.CancellationToken);
        Assert.AreEqual(0, genHelp.ExitCode, genHelp.ToString());
        Assert.Contains("Usage: ward gen", genHelp.Output);
        Assert.IsFalse(File.Exists(Path.Combine(scratch.Path, "docs", "brief.md")));

        var genTypo = await WardCli.RunAsync(scratch.Path, ["gen", "--chcek"], input: "", timeout, testContext.CancellationToken);
        Assert.AreEqual(2, genTypo.ExitCode, genTypo.ToString());
        Assert.Contains("unknown argument '--chcek'", genTypo.Error);
        Assert.IsFalse(File.Exists(Path.Combine(scratch.Path, "docs", "brief.md")));

        var created = await WardCli.RunAsync(scratch.Path, ["new", "SampleRule", "--band=9"], input: "", timeout, testContext.CancellationToken);
        Assert.AreEqual(0, created.ExitCode, created.ToString());
        var analyzerFile = Path.Combine(scratch.Path, "src", "Ward.Analyzers", "Rules", "WD9001SampleRuleAnalyzer.cs");
        Assert.IsTrue(File.Exists(analyzerFile));
        await File.WriteAllTextAsync(analyzerFile, "// custom hand-written code\n", testContext.CancellationToken);

        // Revert Catalog.cs so WD9001 is computed again while the orphan file exists on disk.
        scratch.Write("src/Ward.Cli/Catalog.cs", $"public static class Catalog {{\n{ScaffoldCore.Marker}\n}}\n");
        var overwrite = await WardCli.RunAsync(scratch.Path, ["new", "SampleRule", "--band", "9"], input: "", timeout, testContext.CancellationToken);
        Assert.AreEqual(2, overwrite.ExitCode, overwrite.ToString());
        Assert.Contains("already exists", overwrite.Error);
        Assert.AreEqual("// custom hand-written code\n", await File.ReadAllTextAsync(analyzerFile, testContext.CancellationToken));
    }
}
