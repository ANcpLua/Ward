using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>WD2001: its fix, `void` to `Task`, compiles wherever the rule reports.</summary>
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
    };

    [TestMethod]
    [DataRow("ImplicitInterface")]
    [DataRow("ExplicitInterface")]
    [DataRow("Override")]
    [DataRow("TimerCallback")]
    [DataRow("ActionEvent")]
    [DataRow("PartialMethod")]
    [DataRow("PlainMethod")]
    [DataRow("TaskRun")]
    [DataRow("NaturalTypeToObject")]
    [DataRow("DelegateParameter")]
    public async Task TheFixOfEveryFindingCompiles(string name) {
        var source = s_cases[name];
        var findings = (await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2001");
        var changes = findings.Select(finding => Compiler.MethodAt(source, finding))
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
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
}
