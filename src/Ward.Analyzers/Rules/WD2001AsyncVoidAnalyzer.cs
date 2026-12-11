namespace Ward.Rules;

/// <summary>`async void` outside an event handler: methods (AL1300) and, new in Ward, async lambdas that
/// become a void-returning delegate, such as `list.ForEach(async x => await SaveAsync(x))`.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2001AsyncVoidAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2001];

    protected override void Register(AnalysisContext context) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);
        context.RegisterOperationAction(AnalyzeLambda, OperationKind.AnonymousFunction);
    }

    private static void AnalyzeLambda(OperationAnalysisContext context) {
        var lambda = (IAnonymousFunctionOperation)context.Operation;
        if (!lambda.Symbol.IsAsync || !lambda.Symbol.ReturnsVoid || IsEventHandler(lambda.Symbol, context.Compilation) ||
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
        if (!method.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
            method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } ||
            context.SemanticModel.GetDeclaredSymbol(method, context.CancellationToken) is not { } symbol ||
            IsEventHandler(symbol, context.SemanticModel.Compilation)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, method.Identifier.GetLocation(), $"'{symbol.Name}'"));
    }

    private static bool IsEventHandler(IMethodSymbol method, Compilation compilation) =>
        method.Parameters.Length == 2 &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        compilation.GetTypeByMetadataName("System.EventArgs") is { } eventArgs &&
        SyntaxFacts.InheritsFrom(method.Parameters[1].Type, eventArgs);
}
