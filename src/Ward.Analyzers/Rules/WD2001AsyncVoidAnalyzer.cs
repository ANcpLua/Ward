namespace Ward.Rules;

/// <summary>`async void` outside an event handler where `Task` compiles: methods (AL1300) and, new in Ward,
/// async lambdas that become a void-returning delegate, such as `list.ForEach(async x => await SaveAsync(x))`.
/// A method whose `void` something else requires is WD2005's (<see cref="AsyncVoid"/>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2001AsyncVoidAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2001];

    protected override void Register(AnalysisContext context) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);
        context.RegisterOperationAction(AnalyzeLambda, OperationKind.AnonymousFunction);
    }

    private static void AnalyzeLambda(OperationAnalysisContext context) {
        var lambda = (IAnonymousFunctionOperation)context.Operation;
        if (!lambda.Symbol.IsAsync || !lambda.Symbol.ReturnsVoid || AsyncVoid.IsEventHandler(lambda.Symbol, context.Compilation) ||
            lambda.Syntax is not AnonymousFunctionExpressionSyntax syntax) {
            return;
        }

        var target = lambda.Parent is IDelegateCreationOperation { Parent: IArgumentOperation { Parent: IInvocationOperation call } }
            ? $"The async lambda passed to {call.TargetMethod.Name}"
            : "The async lambda";
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, syntax.AsyncKeyword.GetLocation(), target));
    }

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var method = (MethodDeclarationSyntax)context.Node;
        // A method without a name yet is one being typed.
        if (!method.Identifier.IsMissing && AsyncVoid.Classify(method, context.SemanticModel, context.CancellationToken) is { RequiredBy: null } found) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, method.Identifier.GetLocation(), $"'{found.Symbol.Name}'"));
        }
    }
}
