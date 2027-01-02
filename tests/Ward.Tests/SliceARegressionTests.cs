using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>Regression tests for Slice A analyzer bug fixes and optimizations (WD1001–WD4002, SyntaxFacts, AsyncVoid).</summary>
[TestClass]
public sealed class SliceARegressionTests(TestContext testContext) {
    private static readonly MetadataReference s_aspNetStub = Compiler.Library("SliceAAspNetStub", """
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
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class NonActionAttribute : System.Attribute { }
        }
        namespace Microsoft.AspNetCore.Mvc.RazorPages {
            public abstract class PageModel { }
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class NonHandlerAttribute : System.Attribute { }
        }
        """);

    private static readonly MetadataReference s_experimentalPatternLib = Compiler.Library("SliceAExpPatternLib", """
        using System.Diagnostics.CodeAnalysis;
        using System.Runtime.CompilerServices;

        namespace ExpPatterns {
            public sealed class ExpSequence {
                [Experimental("PAT0001")]
                public Enumerator GetEnumerator() => new();
                public struct Enumerator {
                    public int Current => 0;
                    public bool MoveNext() => false;
                }
            }

            public sealed class ExpAwaitable {
                [Experimental("PAT0002")]
                public Awaiter GetAwaiter() => new();
                public struct Awaiter : INotifyCompletion {
                    public bool IsCompleted => true;
                    public int GetResult() => 1;
                    public void OnCompleted(System.Action continuation) => continuation();
                }
            }

            public sealed class ExpSource { }
            public sealed class ExpTarget {
                [Experimental("PAT0003")]
                public static implicit operator ExpTarget(ExpSource source) => new();
            }
        }
        namespace Microsoft.AspNetCore.Mvc {
            public abstract class ControllerBase { }
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class NonActionAttribute : System.Attribute { }
        }
        namespace Microsoft.AspNetCore.Mvc.RazorPages {
            public abstract class PageModel { }
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class NonHandlerAttribute : System.Attribute { }
        }
        """);

    [TestMethod]
    public async Task WD1001_NestedBlocksAndCompileTimeConstants_AreReported() {
        const string source = """
            using System;
            public enum Status { None, Ok }
            public static class Swallowed {
                private const int FailCode = -1;
                public static void NestedEmpty() { try { Console.Write(""); } catch (Exception) { { } } }
                public static string? NestedReturn() { try { return "x"; } catch (Exception) { { return null; } } }
                public static int NamedConst() { try { return 1; } catch (Exception) { return FailCode; } }
                public static int ConstantSum() { try { return 1; } catch (Exception) { return 1 + 2; } }
                public static Status EnumConst() { try { return Status.Ok; } catch (Exception) { return Status.None; } }
                public static string EmptyInterpolated() { try { return "a"; } catch (Exception) { return $""; } }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD1001");
        Assert.HasCount(6, findings, string.Join('\n', findings));
    }

    [TestMethod]
    public async Task WD1002_And_WD1003_Initializers_Conditionals_Coalesce_AndMemberNames() {
        const string source = """
            using System;
            public sealed class StubHost {
                public static void EmptyInit() => throw new InvalidOperationException() { };
                public static void NonMessageInit() => throw new InvalidOperationException { Source = "x" };
                public static void CondThrow(bool flag, Exception ex) { throw flag ? new InvalidOperationException() : ex; }
                public static void CoalesceThrow(Exception? ex) { throw ex ?? new InvalidOperationException(); }
                public static void CondNotImpl(bool flag, Exception ex) { throw flag ? new NotImplementedException() : ex; }
                public static void CoalesceNotImpl(Exception? ex) { throw ex ?? new NotImplementedException(); }

                public int this[int i] => throw new NotImplementedException();
                public static StubHost operator +(StubHost a, StubHost b) => throw new NotImplementedException();
                ~StubHost() { throw new NotImplementedException(); }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        var wd1002 = findings.Only("WD1002");
        var wd1003 = findings.Only("WD1003");

        Assert.HasCount(4, wd1002, string.Join('\n', wd1002));
        Assert.HasCount(5, wd1003, string.Join('\n', wd1003));
        var messages = wd1003.Select(static d => d.GetMessage(CultureInfo.InvariantCulture)).ToArray();
        Assert.IsTrue(messages.Any(static m => m.Contains("'this[]'")), string.Join('\n', messages));
        Assert.IsTrue(messages.Any(static m => m.Contains("'operator +'")), string.Join('\n', messages));
        Assert.IsTrue(messages.Any(static m => m.Contains("'~StubHost'")), string.Join('\n', messages));
        Assert.IsFalse(messages.Any(static m => m.Contains("'?'")), string.Join('\n', messages));
    }

    [TestMethod]
    public async Task WD1002_And_WD1003_ReadTheArmsOfAThrownSwitchExpression() {
        const string source = """
            using System;
            public static class Orders {
                public static void Reject(int code, Exception cause) { throw code switch { 1 => new InvalidOperationException(), 2 => new InvalidOperationException("no lines"), _ => cause }; }
                public static void Nested(int code, Exception? cause) { throw code switch { 1 => cause ?? new FormatException(), _ => new FormatException("x") }; }
                public static void Later(int code, Exception cause) { throw code switch { 1 => cause, _ => new NotImplementedException() }; }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        Assert.AreSequenceEqual(["new InvalidOperationException()", "new FormatException()"], findings.Only("WD1002").Select(Code));
        Assert.Contains("'Later'", Assert.ContainsSingle(findings.Only("WD1003")).GetMessage(CultureInfo.InvariantCulture));

        static string Code(Diagnostic finding) => finding.Location.SourceTree!.GetText().ToString(finding.Location.SourceSpan);
    }

    [TestMethod]
    public async Task WD1004_SwitchAndTupleSafe_CoalesceNullForgivingConditionalCaught() {
        const string source = """
            using System;
            using Microsoft.AspNetCore.Http;

            public static class Endpoints {
                // Safe (must stay silent):
                public static IResult SwitchGoverning() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) {
                        return Results.Problem(ex.Message switch {
                            "timeout" => "Request timed out.",
                            _ => "Unexpected error.",
                        });
                    }
                }

                public static IResult TupleSafeField() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) {
                        return Results.Problem((msg: ex.Message, safe: "ok").safe);
                    }
                }

                // Unsafe (must all report WD1004):
                public static IResult CoalesceStackTrace() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) { return Results.Problem(ex.StackTrace ?? "no trace"); }
                }

                public static IResult NullForgivingMessage() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) { return Results.Problem(ex!.Message); }
                }

                public static IResult ConditionalMessage() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) { return Results.Problem(ex?.Message); }
                }

                public static IResult ConditionalToString() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) { return Results.Problem(ex?.ToString()); }
                }

                public static IResult ChainedConditionalTrim() {
                    try { throw new InvalidOperationException("secret"); }
                    catch (Exception ex) { return Results.Problem(ex?.Message.Trim()); }
                }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_aspNetStub)).Only("WD1004");
        Assert.HasCount(5, findings, string.Join('\n', findings));
    }

    [TestMethod]
    public async Task WD1101_Parenthesized_NullableStruct_AndDerivedResults() {
        const string source = """
            using System;
            using System.Threading.Tasks;

            public readonly struct Outcome<T> {
                public bool IsError => false;
                public Task<Outcome<T>> ThenDoAsync(Action action) => Task.FromResult(this);
                public Outcome<string> TapMap() => default;
            }

            public class BaseResult { public bool IsFailure => false; }
            public sealed class Result : BaseResult { }

            public sealed class Service {
                public Outcome<int> Cancel() => default;
            }

            public static class Callers {
                private static Outcome<int> Save() => default;
                private static Outcome<int>? MaybeSave() => default;
                private static Task<Outcome<int>> SaveAsync() => Task.FromResult(default(Outcome<int>));
                private static Result RunDerived() => new();

                public static void ExprBody() => Save();

                public static async Task Run(Outcome<int> r, Service? service) {
                    MaybeSave();
                    service?.Cancel();
                    await (SaveAsync());
                    await (SaveAsync()).ConfigureAwait(false);
                    RunDerived();
                    r.TapMap();

                    // Tap with parenthesized receiver remains silent:
                    await (r).ThenDoAsync(() => { }).ConfigureAwait(false);
                }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD1101");
        Assert.HasCount(7, findings, string.Join('\n', findings));
    }

    [TestMethod]
    public async Task WD2001_WD2005_ExplicitDelegateCast_InaccessibleAndMismatchedOverloads_ReportWD2005() {
        const string source = """
            using System;
            using System.Threading.Tasks;

            public static class Runner {
                public static void Inaccessible(Action a) => a();
                private static Task Inaccessible(Func<Task> f) => f();

                public static void WrongSibling(Action a, int count) => a();
                public static Task WrongSibling(Func<Task> f, string label) => f();

                public static void NamedParam(Action action) => action();
                public static Task NamedParam(Func<Task> func) => func();

                public static void ExtraGeneric(Action a) => a();
                public static Task ExtraGeneric<T>(Func<Task> f) => f();

                public static void Both(Action a) => a();
                public static Task Both(Func<Task> f) => f();

                public static int DifferentReturn(Action a) { a(); return 1; }
                public static string DifferentReturn(Func<Task> f) => "x";
            }

            public sealed class SiblingCaller {
                public static Action Bind(Holder h) => h.PublicTarget;
            }

            public sealed class Holder {
                public object CastToObject() => (Action)OnCast;
                public Delegate CtorToDelegate() => new Action(OnCtor);
                public int ReturnUsed() => Runner.DifferentReturn(OnDifferentReturn);
                public void Start() {
                    Runner.Inaccessible(OnInaccessible);
                    Runner.WrongSibling(OnWrongSibling, 42);
                    Runner.NamedParam(action: OnNamed);
                    Runner.ExtraGeneric(OnExtraGeneric);
                    Runner.Both(new Action(OnExplicitAction));
                }

                public async void PublicTarget() => await Task.Delay(1);
                public async void TransitiveEvent<T, U>(object sender, T e) where T : U where U : EventArgs => await Task.Delay(1);
                private async void OnCast() => await Task.Delay(1);
                private async void OnCtor() => await Task.Delay(1);
                private async void OnDifferentReturn() => await Task.Delay(1);
                private async void OnInaccessible() => await Task.Delay(1);
                private async void OnWrongSibling() => await Task.Delay(1);
                private async void OnNamed() => await Task.Delay(1);
                private async void OnExtraGeneric() => await Task.Delay(1);
                private async void OnExplicitAction() => await Task.Delay(1);
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        Assert.IsEmpty(findings.Only("WD2001"), string.Join('\n', findings.Only("WD2001")));
        Assert.HasCount(9, findings.Only("WD2005"), string.Join('\n', findings.Only("WD2005")));

        // Sanity check: changing any of those 9 to Task would fail compilation, proving WD2005 is required.
        foreach (var finding in findings.Only("WD2005")) {
            var method = Compiler.MethodAt(source, finding)!;
            var broken = Compiler.Edit(source, [new TextChange(method.ReturnType.Span, "Task")]);
            Assert.IsNotEmpty(Compiler.Errors(Compiler.Compile(broken)), $"Expected CS error if {method.Identifier.Text} changed to Task.");
        }
    }

    [TestMethod]
    public async Task WD2002_UsingStatic_ConditionalAccess_ParenTaskRun_ChainedParens_AndTokenSafety() {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using static System.Threading.Tasks.Task;
            using static System.Threading.Thread;

            public sealed class WaitCases(CancellationToken ctorToken) {
                private static Task<int> LoadAsync() => FromResult(1);

                public async Task UsingStaticAndConditional(Task a, Task b, Task<int>? maybe, Task? maybeVoid) {
                    await Task.Yield();
                    WaitAll(a, b);
                    WaitAny(a, b);
                    Sleep(50);
                    _ = maybe?.Result;
                    maybe?.Wait();
                    _ = maybe?.GetAwaiter().GetResult();
                    maybeVoid?.GetAwaiter().GetResult();
                    _ = LoadAsync().Result.ToString();
                }

                public static Task StaticRunAndParen() {
                    _ = Run(() => FromResult(1).Result);
                    return Task.Run((() => FromResult(1).Result));
                }

                public static Task InTokenNotCaptured(in CancellationToken stop) =>
                    Task.Run(() => Thread.Sleep(5));

                public static async Task KeywordToken(CancellationToken @event) {
                    await Task.Yield();
                    Thread.Sleep(5);
                }

                public static async Task StaticMethodNoPrimaryCtorToken() {
                    await Task.Yield();
                    Thread.Sleep(5);
                }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2002");
        Assert.HasCount(13, findings, string.Join('\n', findings));
        var messages = findings.Select(static d => d.GetMessage(CultureInfo.InvariantCulture)).ToArray();

        Assert.Contains("await Task.WhenAll(a, b)", messages[0]);
        Assert.Contains("await Task.WhenAny(a, b)", messages[1]);
        Assert.Contains("await Task.Delay(50, ctorToken)", messages[2]);
        Assert.Contains("maybe is { } t ? (int?)await t : null", messages[3]);
        Assert.Contains("if (maybe is { } t) await t", messages[4]);
        Assert.Contains("maybe is { } t ? (int?)await t : null", messages[5]);
        Assert.Contains("if (maybeVoid is { } t) await t", messages[6]);
        Assert.Contains("'(await LoadAsync())'", messages[7]);
        Assert.Contains("make the lambda async", messages[8]);
        Assert.Contains("make the lambda async", messages[9]);
        // `in CancellationToken stop` cannot be captured in lambda (CS1628).
        Assert.Contains("await Task.Delay(5)", messages[10]);
        Assert.DoesNotContain("stop", messages[10]);
        // `@event` must be @-escaped so the advice compiles (CS1525).
        Assert.Contains("await Task.Delay(5, @event)", messages[11]);
        // Static method cannot read instance primary ctor parameter `ctorToken`.
        Assert.Contains("await Task.Delay(5)", messages[12]);
        Assert.DoesNotContain("ctorToken", messages[12]);
    }

    [TestMethod]
    public async Task WD2003_GenericSyncConstraint_StaticFakeDisposeAsync_NullForgivingOpenRead_AndRefStruct() {
        const string source = """
            using System;
            using System.IO;
            using System.Threading.Tasks;
            using static System.IO.File;
            using Microsoft.AspNetCore.Mvc;
            using Microsoft.AspNetCore.Mvc.RazorPages;

            public sealed class FakeDisposeStream : MemoryStream {
                public static void DisposeAsync() { }
            }

            public ref struct RefAsyncResource : IAsyncDisposable {
                public ValueTask DisposeAsync() => ValueTask.CompletedTask;
                public void Dispose() { }
            }

            public sealed class ExemptController : ControllerBase {
                [NonAction]
                public Task<int> Helper() => Task.Run(() => 1);
            }

            public sealed class ExemptPage : PageModel {
                [NonHandler]
                public Task<int> OnGetHelper() => Task.Run(() => 1);
            }

            public static class UsingAudit {
                public static async Task GenericMemoryStream<T>(T stream) where T : MemoryStream {
                    using var s = stream;
                    await s.FlushAsync();
                }

                public static async Task StaticDisposeAsyncShadow() {
                    using var s = new FakeDisposeStream();
                    await s.FlushAsync();
                }

                public static async Task NullForgivingAndStaticOpenRead(string path) {
                    using var s1 = File.OpenRead(path)!;
                    using var s2 = OpenRead(path);
                    await Task.Yield();
                    _ = s1.Length + s2.Length;
                }

                public static async Task RefStructUsing() {
                    await Task.Yield();
                    using var r = new RefAsyncResource();
                }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken, s_aspNetStub);
        Assert.IsEmpty(findings.Only("WD2003"), string.Join('\n', findings.Only("WD2003")));
        Assert.IsEmpty(findings.Only("WD2004"), string.Join('\n', findings.Only("WD2004")));
    }

    [TestMethod]
    public async Task WD3002_RefLocalAlias_And_WD4001_CoalesceAssignment() {
        const string source = """
            using System.Diagnostics.CodeAnalysis;

            public struct MutablePoint { public int X; }

            public readonly struct ReadOnlyBuffer(int[] data) {
                public int First { get => data[0]; set => data[0] = value; }
            }

            public sealed class PrimaryHolder(int start, MutablePoint point, ReadOnlyBuffer readOnly) {
                public int AliasMutate() {
                    ref int alias = ref start;
                    return ++alias;
                }

                public void RefReassign() {
                    var other = 0;
                    ref int alias = ref other;
                    alias = ref start;
                    alias++;
                }

                public void ConditionalRefWrite(bool flag) {
                    var other = 0;
                    (flag ? ref other : ref start) = 1;
                }

                public void StructFieldWrite() => point.X = 2;

                public void ReadOnlyStructWrite() => readOnly.First = 3;

                public int ReadOnlyRef() {
                    ref readonly int alias = ref start;
                    return alias;
                }

                [ExcludeFromCodeCoverage]
                public static string CoalesceAssign(string? text) => text ??= "default";

                [ExcludeFromCodeCoverage(Justification = "<Pending>")]
                public static int PendingBranch(bool flag) => flag ? 1 : 0;
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);
        Assert.HasCount(4, findings.Only("WD3002"), string.Join('\n', findings.Only("WD3002")));
        Assert.HasCount(2, findings.Only("WD4001"), string.Join('\n', findings.Only("WD4001")));
    }

    [TestMethod]
    public async Task WD3002_RefArgumentThatIsOnlyRead_IsNotReported() {
        const string source = """
            using System;

            public sealed class Reader(int start) {
                public int Length() => new ReadOnlySpan<int>(ref start).Length;
                public int Next() => Peek(ref start) + Look(ref start);
                public void Write() => Bump(ref start);

                private static int Peek(ref readonly int value) => value;
                private static int Look(in int value) => value;
                private static void Bump(ref int value) => value++;
            }
            """;

        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD3002"));
        Assert.AreEqual(5, finding.Location.GetLineSpan().StartLinePosition.Line);
    }

    [TestMethod]
    public async Task WD4002_EmptyComments_PatternExperimentals_AndCheckIdEdgeCases() {
        const string source = """
            using System.Diagnostics.CodeAnalysis;
            using System.Threading.Tasks;
            using ExpPatterns;
            using SM = System.Diagnostics.CodeAnalysis.SuppressMessageAttribute;

            public static class SuppressionAudit {
            #pragma warning disable CA2000 //
                public static void BlankSlash() { }
            #pragma warning restore CA2000

            #pragma warning disable CA2000 /*   */
                public static void BlankBlock() { }
            #pragma warning restore CA2000

            #pragma warning disable PAT0001
                public static int ForeachExp(ExpSequence seq) {
                    var sum = 0;
                    foreach (var item in seq) { sum += item; }
                    return sum;
                }
            #pragma warning restore PAT0001

            #pragma warning disable PAT0002
                public static async Task<int> AwaitExp(ExpAwaitable a) => await a;
            #pragma warning restore PAT0002

            #pragma warning disable PAT0003
                public static ExpTarget ConvertExp(ExpSource s) => s;
            #pragma warning restore PAT0003

                [SuppressMessage("Design", "")]
                public static void EmptyCheckId() { }

                [SuppressMessage(category: "Design", "CA1000:Title")]
                public static void MixedNamedAndPositional() { }

                [SuppressMessage("Design", "CA1000\nLine2:Title")]
                public static void MultilineCheckId() { }

                [SM("Design", @checkId: "CA2007:Title")]
                public static void AliasAttribute() { }

                [SuppressMessage("Design", "CA2008", @Justification = "valid reason")]
                public static void VerbatimJustification() { }
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken, s_experimentalPatternLib)).Only("WD4002");
        Assert.HasCount(6, findings, string.Join('\n', findings));
        var messages = findings.Select(static d => d.GetMessage(CultureInfo.InvariantCulture)).ToArray();

        Assert.Contains("CA2000 is suppressed", messages[0]);
        Assert.Contains("CA2000 is suppressed", messages[1]);
        Assert.Contains("A rule is suppressed", messages[2]);
        Assert.Contains("CA1000 is suppressed", messages[3]);
        Assert.DoesNotContain("\n", messages[4]);
        Assert.Contains("CA1000 Line2 is suppressed", messages[4]);
        Assert.Contains("CA2007 is suppressed", messages[5]);
    }

    [TestMethod]
    public async Task OneLine_StripsLineCommentsInsideMultilinePatterns() {
        const string source = """
            public closed record A(int N);
            public sealed record B(int N) : A(N);
            public sealed record D(int N) : A(N);
            public static class C {
                public static int M(A a) => a switch {
                    B => 1,
                    { // catch rest
                        N: _
                    } x => x.N,
                };
            }
            """;

        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD7001"));
        var msg = finding.GetMessage(CultureInfo.InvariantCulture);
        Assert.DoesNotContain("//", msg);
        Assert.Contains("{ N: _ } x", msg);
    }

    [TestMethod]
    public async Task CyclicGenericConstraints_DoNotStackOverflow() {
        // Broken C# (CS0454) that Roslyn still parses and analyzes in an IDE or fuzzer.
        const string source = """
            using System;
            using System.Threading.Tasks;

            public static class Cyclic {
                public static async void Handler<T, U>(object s, T e) where T : U where U : T => await Task.Yield();
                public static async Task Dispose<T, U>(T x) where T : U, IAsyncDisposable, IDisposable where U : T {
                    using var d = x;
                    await Task.Yield();
                }
            }
            """;

        var compilation = Compiler.Compile(source);
        var diagnostics = await compilation.WithAnalyzers(Compiler.Analyzers).GetAnalyzerDiagnosticsAsync(testContext.CancellationToken);
        Assert.IsEmpty(diagnostics.Where(static d => d.Id == "AD0001"));
    }
}
