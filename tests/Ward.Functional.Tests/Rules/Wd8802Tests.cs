using System.Linq;
using System.Threading.Tasks;
using Ward.Rules;
using Ward.Functional.Tests.Shared;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8802Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8802_AsyncTypeNameAtRightmostTokenInEveryPosition_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using TaskAlias = System.Threading.Tasks.Task<int>;

                           [Ward.FunctionalCore]
                           public sealed class Work
                           {
                               public readonly {|WD8802:TaskAlias|} Pending = System.Threading.Tasks.{|WD8802:Task|}.FromResult(1);
                               public {|WD8802:TaskAlias|}? Saved { get; }
                               public System.Threading.Tasks.{|WD8802:ValueTask|}<int>? Optional => null;
                               public {|WD8802:IAsyncDisposable|} Resource({|WD8802:IAsyncDisposable|} resource) => resource;
                               public {|WD8802:IAsyncEnumerable|}<int> Stream({|WD8802:IAsyncEnumerable|}<int> stream) => stream;
                               public Func<{|WD8802:TaskAlias|}> Method() => Local;
                               private {|WD8802:TaskAlias|} Local() => Pending;
                               public System.Type Type() => typeof(System.Threading.Tasks.{|WD8802:Task|});
                           }
                           """);
    }

    [TestMethod]
    public Task WD8802_ImplicitMemberUseAndAwaitOfAnUnanchoredValue_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8802", """
            using System.Threading.Tasks;
            using static System.Threading.Tasks.Task;

            public static class TrustedTasks
            {
                public static Task<int> Current { get; } = Task.FromResult(1);
            }

            [Ward.FunctionalCore]
            public static class Work
            {
                public static int Blocking() => TrustedTasks.Current.{|WD8802:Result|};
                public static async {|WD8802:Task|}<int> Wait() => await {|WD8802:TrustedTasks.Current|};
                public static int Direct() => {|WD8802:Run|}(() => 1).GetAwaiter().GetResult();
            }
            """, "is_global = true\nward_pure_apis = TrustedTasks", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8802_WrittenDeclarationsAnchorAwaitAndMembersOnce_Reports()
    {
        return VerifyAsync("""
                           using System.Threading.Tasks;
                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               public static int Blocking({|WD8802:Task|}<int> pending) => pending.Result;

                               public static async {|WD8802:Task|}<int> Wait({|WD8802:Task|}<int> input)
                               {
                                   {|WD8802:Task|}<int> pending = input;
                                   return await pending;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8802_AsyncLambdaAndAnonymousMethodKeyword_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using static System.Threading.Tasks.Task;

                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               public static Action Unary() => {|WD8802:async|} () => await {|WD8802:Yield|}();
                               public static Action Anonymous() => {|WD8802:async|} delegate { await {|WD8802:Yield|}(); };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8802_TrustListAndConstrainedParameterFollowTypeClassification_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8802", """
            using System.Threading.Tasks;

            [Ward.FunctionalCore]
            public static class Work
            {
                public static T Pass<T>(T value) where T : {|WD8802:Task|} => value;
            }
            """, "is_global = true\nward_pure_apis = System.Threading.Tasks", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8802_CoreLookalikesShellDerivedTypeAndStaticImport_NoReport()
    {
        return VerifyAsync("""
                           using static System.Threading.Tasks.Task;

                           namespace Code
                           {
                               [Ward.FunctionalCore]
                               public sealed record Task(int Count);

                               public sealed class WorkItem : System.Threading.Tasks.Task
                               {
                                   public WorkItem(System.Action run) : base(run) { }
                               }

                               [Ward.FunctionalCore]
                               public static class Work
                               {
                                   public static Task Ready() => new(1);
                                   public static WorkItem Make() => new(static () => { });
                                   public static string Label => nameof(System.Threading.Tasks.Task);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8802_UnionMemberWithAsyncTypeAnalyzedOnce_Reports()
    {
        return VerifyAsync("""
                           using System.Threading.Tasks;
                           [Ward.FunctionalCore]
                           public union Result(int, string)
                           {
                               public static {|WD8802:Task|}<int> Create() => {|WD8802:Task|}.FromResult(1);
                           }
                           """);
    }

    [TestMethod]
    public async Task WD8802_FilterSpanTouchingTheName_Reports()
    {
        var compilation = TestCompilation.Create("""
            [Ward.FunctionalCore]
            public static class Work
            {
                public static int Result() => System.Threading.Tasks.Task.FromResult(1).Result;
            }
            """);
        var method = compilation.GetMethodDeclaration("Result");
        var name = method.DescendantNodes().OfType<IdentifierNameSyntax>().Single(n => n.Identifier.ValueText == "Task").Span;
        var model = compilation.GetSemanticModel(method.SyntaxTree);
        var analyzer = new WD8802AsyncBoundaryAnalyzer();
        var cancellationToken = testContext.CancellationToken;
        var whole = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, null, cancellationToken);

        // A caret inside the name, a caret at its end, and the dot that follows it.
        foreach (var span in new[] { new TextSpan(name.Start + 1, 0), new TextSpan(name.End, 0), new TextSpan(name.End, 1) })
        {
            var part = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, span, cancellationToken);
            var expected = whole.GetAllDiagnostics(analyzer).Where(d => span.IntersectsWith(d.Location.SourceSpan)).ToArray();

            Assert.HasCount(1, expected);
            Assert.AreSequenceEqual(expected, part.GetAllDiagnostics(analyzer));
        }
    }

    [TestMethod]
    public async Task WD8802_FilterSpanUsesLocalAnchorOutsideTheSpan_Reports()
    {
        var compilation = TestCompilation.Create("""
            [Ward.FunctionalCore]
            public static class Work
            {
                public static int Read()
                {
                    var pending = System.Threading.Tasks.Task.FromResult(1);
                    return pending.Result + System.Threading.Tasks.Task.FromResult(2).Result;
                }
            }
            """);
        var method = compilation.GetMethodDeclaration("Read");
        var span = method.DescendantNodes().OfType<ReturnStatementSyntax>().Single().Span;
        var model = compilation.GetSemanticModel(method.SyntaxTree);
        var analyzer = new WD8802AsyncBoundaryAnalyzer();
        var cancellationToken = testContext.CancellationToken;

        var whole = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, null, cancellationToken);
        var part = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, span, cancellationToken);
        var expected = whole.GetAllDiagnostics(analyzer).Where(d => span.IntersectsWith(d.Location.SourceSpan)).ToArray();

        Assert.HasCount(1, expected);
        Assert.AreEqual("Task", method.SyntaxTree.GetText(cancellationToken).ToString(expected[0].Location.SourceSpan));
        Assert.AreSequenceEqual(expected, part.GetAllDiagnostics(analyzer));
    }

    [TestMethod]
    public Task WD8802_InferredCopyOfWrittenTaskParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               public static async {|WD8802:Task|}<int> Wait({|WD8802:Task|}<int> input)
                               {
                                   var pending = input;
                                   return await pending + await pending;
                               }
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8802", source, testContext.CancellationToken);
    }
}
