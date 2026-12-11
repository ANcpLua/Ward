namespace Ward.Rules;

/// <summary>`.Result`, `.Wait()`, `.GetAwaiter().GetResult()` and `Thread.Sleep` in async code. Migrated from AL1305; Thread.Sleep is new.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2002BlockingWaitInAsyncAnalyzer : WardAnalyzer {
    private const int MaxShownLength = 60;

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var compilation = start.Compilation;
            var taskTypes = ImmutableArray.CreateBuilder<INamedTypeSymbol>();
            foreach (var name in new[] { "System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1", "System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1" }) {
                if (compilation.GetTypeByMetadataName(name) is { } type) {
                    taskTypes.Add(type);
                }
            }

            var tasks = taskTypes.ToImmutable();
            var thread = compilation.GetTypeByMetadataName("System.Threading.Thread");
            start.RegisterSyntaxNodeAction(ctx => AnalyzeResult(ctx, tasks), SyntaxKind.SimpleMemberAccessExpression);
            start.RegisterSyntaxNodeAction(ctx => AnalyzeInvocation(ctx, tasks, thread), SyntaxKind.InvocationExpression);
        });

    private static void AnalyzeResult(SyntaxNodeAnalysisContext context, ImmutableArray<INamedTypeSymbol> tasks) {
        var access = (MemberAccessExpressionSyntax)context.Node;
        if (access.Name.Identifier.Text != "Result" ||
            !SyntaxFacts.IsInAsyncCode(access) ||
            !IsTask(context.SemanticModel.GetTypeInfo(access.Expression, context.CancellationToken).Type, tasks)) {
            return;
        }

        Report(context, access.Name.GetLocation(), ".Result", Await(access.Expression));
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, ImmutableArray<INamedTypeSymbol> tasks, INamedTypeSymbol? thread) {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is not MemberAccessExpressionSyntax access || !SyntaxFacts.IsInAsyncCode(invocation)) {
            return;
        }

        var model = context.SemanticModel;
        switch (access.Name.Identifier.Text) {
            case "Wait" when IsTask(model.GetTypeInfo(access.Expression, context.CancellationToken).Type, tasks):
                Report(context, access.Name.GetLocation(), ".Wait()", Await(access.Expression));
                break;
            case "GetResult" when access.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } awaiter } &&
                                  IsTask(model.GetTypeInfo(awaiter.Expression, context.CancellationToken).Type, tasks):
                Report(context, access.Name.GetLocation(), ".GetAwaiter().GetResult()", Await(awaiter.Expression));
                break;
            case "Sleep" when thread is not null &&
                              model.GetSymbolInfo(invocation, context.CancellationToken).Symbol is IMethodSymbol sleep &&
                              SymbolEqualityComparer.Default.Equals(sleep.ContainingType, thread):
                var delay = invocation.ArgumentList.Arguments.Count == 1 ? invocation.ArgumentList.Arguments[0].ToString() : "duration";
                Report(context, invocation.GetLocation(), "Thread.Sleep", $"await Task.Delay({delay}, cancellationToken)");
                break;
        }
    }

    private static void Report(SyntaxNodeAnalysisContext context, Location location, string call, string replacement) =>
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2002, location, call, $"'{replacement}'"));

    private static string Await(ExpressionSyntax task) {
        var text = task.ToString();
        return text.Length <= MaxShownLength && text.IndexOf('\n') < 0 ? $"await {text}" : "await <the task>";
    }

    private static bool IsTask(ITypeSymbol? type, ImmutableArray<INamedTypeSymbol> tasks) {
        if (type is not INamedTypeSymbol named) {
            return false;
        }

        foreach (var task in tasks) {
            if (SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, task)) {
                return true;
            }
        }

        return false;
    }
}
