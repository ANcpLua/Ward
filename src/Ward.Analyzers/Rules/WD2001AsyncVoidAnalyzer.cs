using Ward.Functional;

namespace Ward.Rules;

/// <summary>`async void` outside an event handler where `Task` compiles: methods (AL1300) and, new in Ward,
/// async lambdas that become a void-returning delegate, such as `list.ForEach(async x => await SaveAsync(x))`.
/// A method whose `void` something else requires is WD2005's (<see cref="AsyncVoid"/>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2001AsyncVoidAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var eventArgs = start.Compilation.GetTypeByMetadataName("System.EventArgs");
            var taskType = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, eventArgs, taskType), SyntaxKind.MethodDeclaration);
            start.RegisterOperationAction(ctx => AnalyzeLambda(ctx, eventArgs), OperationKind.AnonymousFunction);
        });

    private static void AnalyzeLambda(OperationAnalysisContext context, INamedTypeSymbol? eventArgs) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var lambda = (IAnonymousFunctionOperation)context.Operation;
        if (!lambda.Symbol.IsAsync || !lambda.Symbol.ReturnsVoid || AsyncVoid.IsEventHandler(lambda.Symbol, eventArgs) ||
            lambda.Syntax is not AnonymousFunctionExpressionSyntax syntax) {
            return;
        }

        var target = lambda.Parent is IDelegateCreationOperation { Parent: IArgumentOperation { Parent: IInvocationOperation call } }
            ? $"The async lambda passed to {call.TargetMethod.Name}"
            : "The async lambda";
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, syntax.AsyncKeyword.GetLocation(), target));
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol? eventArgs, INamedTypeSymbol? taskType) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var method = (MethodDeclarationSyntax)context.Node;
        // A method without a name yet is one being typed.
        if (!method.Identifier.IsMissing && AsyncVoid.Classify(method, context.SemanticModel, eventArgs, taskType, context.CancellationToken) is { RequiredBy: null } found) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, method.Identifier.GetLocation(), $"'{found.Symbol.Name}'"));
        }
    }
}
