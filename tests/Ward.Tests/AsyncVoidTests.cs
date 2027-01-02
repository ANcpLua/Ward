using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>
/// WD2001 and WD2005: every async void is reported, by WD2001 where `Task` compiles and by WD2005 where
/// something requires the `void`; each rule's fix compiles where it reports.
/// </summary>
[TestClass]
public sealed class AsyncVoidTests(TestContext testContext) {
    private static readonly Dictionary<string, string> s_cases = new(StringComparer.Ordinal) {
        // The 2026-12-11 debunk: ICommand fixes Execute's return type, so `Task` gave CS0738.
        ["ImplicitInterface"] = """
            using System;
            using System.Threading.Tasks;
            using System.Windows.Input;

            public sealed class SaveCommand : ICommand {
                public event EventHandler? CanExecuteChanged { add { } remove { } }
                public bool CanExecute(object? parameter) => true;
                public async void Execute(object? parameter) => await Task.Delay(1);
            }
            """,
        ["ExplicitInterface"] = """
            using System;
            using System.Threading.Tasks;
            using System.Windows.Input;

            public sealed class SaveCommand : ICommand {
                event EventHandler? ICommand.CanExecuteChanged { add { } remove { } }
                bool ICommand.CanExecute(object? parameter) => true;
                async void ICommand.Execute(object? parameter) => await Task.Delay(1);
            }
            """,
        ["Override"] = """
            using System.Threading.Tasks;

            public abstract class Page { public abstract void OnAppearing(); }

            public sealed class HomePage : Page {
                public override async void OnAppearing() => await Task.Delay(1);
            }
            """,
        ["TimerCallback"] = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            public sealed class Poller : IDisposable {
                private readonly Timer _timer;
                public Poller() => _timer = new Timer(OnTick, null, 0, 1000);
                private async void OnTick(object? state) => await Task.Delay(1);
                public void Dispose() => _timer.Dispose();
            }
            """,
        ["ActionEvent"] = """
            using System;
            using System.Threading.Tasks;

            public sealed class Button { public event Action? Clicked; public void Click() => Clicked?.Invoke(); }

            public sealed class Form {
                public Form(Button button) => button.Clicked += this.OnClicked;
                private async void OnClicked() => await Task.Delay(1);
            }
            """,
        // `Dispose` must be reported; its fix keeps Dispose synchronous.
        ["Dispose"] = """
            using System;
            using System.IO;
            using System.Threading.Tasks;

            public sealed class Session : IDisposable {
                private readonly Stream _stream = new MemoryStream();
                public async void Dispose() => await _stream.DisposeAsync();
            }
            """,
        ["PlainMethod"] = """
            using System.Threading.Tasks;

            public sealed class Store {
                public async void Save() => await Task.Delay(1);
                public void Run() => Save();
            }
            """,
        // CommunityToolkit.Mvvm generates the declaration; the implementation's return type is the declaration's.
        ["PartialMethod"] = """
            using System.Threading.Tasks;

            public partial class ViewModel {
                partial void OnNameChanged(string value);
                async partial void OnNameChanged(string value) => await Task.Delay(1);
                public void SetName(string value) => OnNameChanged(value);
            }
            """,
        // Task.Run has a Func<Task> overload, which the method group takes after the fix.
        ["TaskRun"] = """
            using System.Threading.Tasks;

            public sealed class Worker {
                public Task Start() => Task.Run(Process);
                private async void Process() => await Task.Delay(1);
            }
            """,
        ["NaturalTypeToObject"] = """
            using System.Threading.Tasks;

            public sealed class Registry {
                public object Handler() => Handle;
                private async void Handle() => await Task.Delay(1);
            }
            """,
        // A method group passed as Delegate takes the natural type of the method, Func<Task> after the fix.
        ["DelegateParameter"] = """
            using System;
            using System.Threading.Tasks;

            public static class Routes {
                public static void Map(Delegate handler) { }
                public static void Configure() => Map(Handle);
                private static async void Handle() => await Task.Delay(1);
            }
            """,
        // Issue 1 (review of c35dd77): the fix's `<Name>Async` was taken (CS0111), hid a base member
        // (CS0114), or was an instance method beside a static member (CS0708, CS0120).
        ["DisposeBesideDisposeAsync"] = """
            using System;
            using System.IO;
            using System.Threading.Tasks;

            public sealed class Session : IDisposable, IAsyncDisposable {
                private readonly Stream _stream = new MemoryStream();
                public async void Dispose() => await _stream.FlushAsync();
                public ValueTask DisposeAsync() => _stream.DisposeAsync();
            }
            """,
        ["BaseHasTheAsyncName"] = """
            using System.Threading.Tasks;

            public abstract class ComponentBase {
                protected virtual void OnAfterRender(bool firstRender) { }
                protected virtual Task OnAfterRenderAsync(bool firstRender) => Task.CompletedTask;
            }

            public sealed class Chart : ComponentBase {
                protected override async void OnAfterRender(bool firstRender) => await Task.Delay(1);
            }
            """,
        ["StaticCallback"] = """
            using System.Threading;
            using System.Threading.Tasks;

            public static class Heartbeat {
                private static readonly Timer s_timer = new(OnTick, null, 0, 1000);
                public static void Stop() => s_timer.Dispose();
                private static async void OnTick(object? state) => await Task.Delay(1);
            }
            """,
    };

    [TestMethod]
    [DataRow("ImplicitInterface")]
    [DataRow("ExplicitInterface")]
    [DataRow("Override")]
    [DataRow("TimerCallback")]
    [DataRow("ActionEvent")]
    [DataRow("PartialMethod")]
    [DataRow("Dispose")]
    [DataRow("PlainMethod")]
    [DataRow("TaskRun")]
    [DataRow("NaturalTypeToObject")]
    [DataRow("DelegateParameter")]
    [DataRow("DisposeBesideDisposeAsync")]
    [DataRow("BaseHasTheAsyncName")]
    [DataRow("StaticCallback")]
    public async Task TheFixOfEveryFindingCompiles(string name) {
        var source = s_cases[name];
        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2001");
        var changes = findings.Select(finding => Compiler.MethodAt(source, finding))
            .OfType<MethodDeclarationSyntax>()
            .Select(static method => new TextChange(method.ReturnType.Span, "Task"));
        var fixedSource = Compiler.Edit(source, changes);

        var errors = Compiler.Errors(Compiler.Compile(fixedSource));
        Assert.IsEmpty(errors, $"WD2001 reported {findings.Count} place(s) whose fix does not compile:\n{string.Join('\n', errors)}\n{fixedSource}");
    }

    [TestMethod]
    [DataRow("PlainMethod")]
    [DataRow("TaskRun")]
    [DataRow("NaturalTypeToObject")]
    [DataRow("DelegateParameter")]
    public async Task ReportsAsyncVoidWhereTaskCompiles(string name) {
        var findings = (await Compiler.FindingsAsync(s_cases[name], testContext.CancellationToken)).Only("WD2001");

        Assert.HasCount(1, findings);
    }

    // The review of 2026-12-11: skipping these hid the bug; they are reported with a fix that compiles.
    [TestMethod]
    [DataRow("ImplicitInterface", "ICommand.Execute")]
    [DataRow("ExplicitInterface", "ICommand.Execute")]
    [DataRow("Override", "the overridden Page.OnAppearing")]
    [DataRow("TimerCallback", "the TimerCallback it is passed as")]
    [DataRow("ActionEvent", "the Action it is passed as")]
    [DataRow("PartialMethod", "its partial declaration")]
    [DataRow("Dispose", "IDisposable.Dispose")]
    [DataRow("DisposeBesideDisposeAsync", "IDisposable.Dispose")]
    [DataRow("BaseHasTheAsyncName", "the overridden ComponentBase.OnAfterRender")]
    [DataRow("StaticCallback", "the TimerCallback it is passed as")]
    public async Task ReportsAsyncVoidThatAContractRequires(string name, string requiredBy) {
        var findings = await Compiler.FindingsAsync(s_cases[name], testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD2001"));
        var finding = Assert.ContainsSingle(findings.Only("WD2005"));
        Assert.Contains($"because {requiredBy} requires void", finding.GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    [DataRow("ImplicitInterface")]
    [DataRow("ExplicitInterface")]
    [DataRow("Override")]
    [DataRow("TimerCallback")]
    [DataRow("ActionEvent")]
    [DataRow("PartialMethod")]
    [DataRow("Dispose")]
    [DataRow("DisposeBesideDisposeAsync")]
    [DataRow("BaseHasTheAsyncName")]
    [DataRow("StaticCallback")]
    public async Task TheRequiredVoidFixCompilesAndClearsTheFinding(string name) {
        var source = s_cases[name];
        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2005");
        var fixedSource = Compiler.Edit(source, findings.Select(finding => KeepVoidAndMoveTheBody(source, finding)));

        // A hidden inherited member (CS0108, CS0114) is a warning, and an error in a Release build of an
        // ANcpLua repository, where warnings are errors.
        var errors = Compiler.Compile(fixedSource).GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error || diagnostic.Id is "CS0108" or "CS0114")
            .ToList();
        Assert.IsEmpty(errors, $"WD2005's fix does not compile:\n{string.Join('\n', errors)}\n{fixedSource}");
        var left = await Compiler.FindingsAsync(fixedSource, testContext.CancellationToken);
        Assert.IsEmpty(left.Where(static finding => finding.Id is "WD2001" or "WD2005"), fixedSource);
    }

    /// <summary>WD2005's fix steps 1 to 3: the member keeps `void` without `async` and starts an async Task method that
    /// catches, `static` beside a static member, and `NameCoreAsync` where the type or a base type has `NameAsync`.</summary>
    private static TextChange KeepVoidAndMoveTheBody(string source, Diagnostic finding) {
        var method = Compiler.MethodAt(source, finding)!;
        var modifiers = string.Join(' ', method.Modifiers.Where(static token => !token.IsKind(SyntaxKind.AsyncKeyword)).Select(static token => token.Text));
        var worker = HasMember(source, method, $"{method.Identifier.Text}Async") ? $"{method.Identifier.Text}CoreAsync" : $"{method.Identifier.Text}Async";
        var arguments = string.Join(", ", method.ParameterList.Parameters.Select(static parameter => parameter.Identifier.Text));
        var body = method.ExpressionBody is { } arrow ? $"{arrow.Expression};" : string.Join('\n', method.Body!.Statements);
        var isStatic = method.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static " : "";
        return new TextChange(method.Span, $$"""
            {{modifiers}} void {{method.ExplicitInterfaceSpecifier}}{{method.Identifier.Text}}{{method.ParameterList}} => _ = {{worker}}({{arguments}});

            private {{isStatic}}async System.Threading.Tasks.Task {{worker}}{{method.ParameterList}} {
                try { {{body}} }
                catch (System.Exception ex) { System.Console.Error.WriteLine(ex); }
            }
            """);
    }

    private static bool HasMember(string source, MethodDeclarationSyntax method, string name) {
        var compilation = Compiler.Compile(source);
        var tree = compilation.SyntaxTrees[0];
        var declared = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(candidate => candidate.Span == method.Span);
        for (var type = compilation.GetSemanticModel(tree).GetDeclaredSymbol(declared)!.ContainingType; type is not null; type = type.BaseType) {
            if (!type.GetMembers(name).IsEmpty) {
                return true;
            }
        }

        return false;
    }

    private static readonly Dictionary<string, string> s_catching = new(StringComparer.Ordinal) {
        ["CatchesException"] = "try { await Task.Delay(1); } catch (Exception ex) { Console.Error.WriteLine(ex); }",
        ["CatchesAll"] = "try { await Task.Delay(1); } catch { Console.Error.WriteLine(\"failed\"); }",
        ["CatchesWithFinally"] = "try { await Task.Delay(1); } catch (Exception ex) { Console.Error.WriteLine(ex); } finally { Console.Error.WriteLine(\"done\"); }",
        ["CatchesNarrowly"] = "try { await Task.Delay(1); } catch (InvalidOperationException ex) { Console.Error.WriteLine(ex); }",
        ["CatchesWithFilter"] = "try { await Task.Delay(1); } catch (Exception ex) when (ex is not OperationCanceledException) { Console.Error.WriteLine(ex); }",
        ["Rethrows"] = "try { await Task.Delay(1); } catch (Exception ex) { Console.Error.WriteLine(ex); throw; }",
        ["AwaitsOutsideTheTry"] = "await Task.Delay(1); try { await Task.Delay(1); } catch (Exception ex) { Console.Error.WriteLine(ex); }",
    };

    private static string Command(string body) => $$"""
        using System;
        using System.Threading.Tasks;
        using System.Windows.Input;

        public sealed class SaveCommand : ICommand {
            public event EventHandler? CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object? parameter) => true;
            public async void Execute(object? parameter) { {{body}} }
        }
        """;

    // Issue 1: a member whose whole body is a try that catches every exception is already what WD2005's fix
    // builds; nothing it throws reaches the process.
    [TestMethod]
    [DataRow("CatchesException")]
    [DataRow("CatchesAll")]
    [DataRow("CatchesWithFinally")]
    public async Task AMemberThatCatchesEverythingIsNotReported(string name) {
        var findings = await Compiler.FindingsAsync(Command(s_catching[name]), testContext.CancellationToken);

        Assert.IsEmpty(findings.Where(static finding => finding.Id is "WD2001" or "WD2005"), string.Join('\n', findings));
    }

    [TestMethod]
    [DataRow("CatchesNarrowly")]
    [DataRow("CatchesWithFilter")]
    [DataRow("Rethrows")]
    [DataRow("AwaitsOutsideTheTry")]
    public async Task AMemberThatLetsAnExceptionOutIsReported(string name) {
        var findings = await Compiler.FindingsAsync(Command(s_catching[name]), testContext.CancellationToken);

        Assert.ContainsSingle(findings.Only("WD2005"));
    }

    [TestMethod]
    public async Task ReportsAnAsyncLambdaPassedAsAnAction() {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;

            public static class Saver {
                public static void SaveAll(List<int> items) => items.ForEach(async item => await Task.Delay(item));
            }
            """;

        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2001");

        Assert.HasCount(1, findings);
        Assert.Contains("ForEach", findings[0].GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public async Task ReportsWD2005WhenDelegateUseIsInAnotherPartialFile() {
        const string callbackFile = """
            using System.Threading.Tasks;

            public sealed partial class Poller {
                private async void OnTick(object? state) => await Task.Delay(1);
            }
            """;

        const string timerFile = """
            using System;
            using System.Threading;

            public sealed partial class Poller : IDisposable {
                private readonly Timer _timer;
                public Poller() => _timer = new Timer(OnTick, null, 0, 1000);
                public void Dispose() => _timer.Dispose();
            }
            """;

        var findings = await Compiler.FindingsAsync(InTwoFiles(callbackFile, timerFile), testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD2001"), string.Join('\n', findings.Only("WD2001")));
        var finding = Assert.ContainsSingle(findings.Only("WD2005"));
        Assert.Contains("because the TimerCallback it is passed as requires void", finding.GetMessage(CultureInfo.InvariantCulture));
    }

    // Blazor's code-behind: Razor writes the other part of the class, where `@onclick="Save"` is
    // `EventCallback.Factory.Create<MouseEventArgs>(this, Save)`. That also takes a Func<Task> and a Func<T, Task>.
    [TestMethod]
    public async Task ReportsWD2001WhereAGenericOverloadInAnotherFileTakesATask() {
        const string codeBehind = """
            using System.Threading.Tasks;

            public sealed partial class Counter {
                private async void Save() => await Task.Delay(1);
                private async void Pick(int count) => await Task.Delay(count);
                private async void Show(int count) => await Task.Delay(count);
                private async void Load(int count) => await Task.Delay(count);
            }
            """;

        const string markup = """
            using System;
            using System.Threading.Tasks;

            public sealed record Callback<T>(object Receiver, Delegate Handler);

            public static class Callbacks {
                public static Callback<T> Create<T>(object receiver, Action handler) => new(receiver, handler);
                public static Callback<T> Create<T>(object receiver, Action<T> handler) => new(receiver, handler);
                public static Callback<T> Create<T>(object receiver, Func<Task> handler) => new(receiver, handler);
                public static Callback<T> Create<T>(object receiver, Func<T, Task> handler) => new(receiver, handler);
                public static Callback<T> Validate<T>(object receiver, Action<T> handler) => new(receiver, handler);
                public static Callback<T> Validate<T>(object receiver, Func<T, bool> handler) => new(receiver, handler);
                public static Callback<T> Cache<T>(object receiver, Action<T> handler) => new(receiver, handler);
                public static Callback<T> Cache<T>(object receiver, Func<T, Task> handler) where T : class => new(receiver, handler);
            }

            public sealed partial class Counter {
                public object[] Render() => [
                    Callbacks.Create<int>(this, Save), Callbacks.Create<int>(this, Pick),
                    Callbacks.Validate<int>(this, Show), Callbacks.Cache<int>(this, Load)];
            }
            """;

        var findings = await Compiler.FindingsAsync(InTwoFiles(codeBehind, markup), testContext.CancellationToken);

        Assert.AreSequenceEqual(["WD2001 Save", "WD2001 Pick", "WD2005 Show", "WD2005 Load"],
            findings.Select(static finding => $"{finding.Id} {finding.Location.SourceTree!.GetText().ToString(finding.Location.SourceSpan)}"));
        var repaired = codeBehind.Replace("void Save", "Task Save").Replace("void Pick", "Task Pick");
        Assert.IsEmpty(Compiler.Errors(InTwoFiles(repaired, markup)));
        Assert.IsNotEmpty(Compiler.Errors(InTwoFiles(codeBehind.Replace("void Show", "Task Show"), markup)));
        Assert.IsNotEmpty(Compiler.Errors(InTwoFiles(codeBehind.Replace("void Load", "Task Load"), markup)));
    }

    private static CSharpCompilation InTwoFiles(string source, string otherPart) =>
        Compiler.Compile(source).AddSyntaxTrees(CSharpSyntaxTree.ParseText(otherPart, new CSharpParseOptions(LanguageVersion.Default), path: "OtherPart.cs"));
}
