namespace Ward.Rules;

/// <summary>`async void` outside an event handler. Migrated from AL1300.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2001AsyncVoidAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var method = (MethodDeclarationSyntax)context.Node;
        if (!method.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
            method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } ||
            context.SemanticModel.GetDeclaredSymbol(method, context.CancellationToken) is not { } symbol ||
            IsEventHandler(symbol, context.SemanticModel.Compilation)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, method.Identifier.GetLocation(), symbol.Name));
    }

    private static bool IsEventHandler(IMethodSymbol method, Compilation compilation) =>
        method.Parameters.Length == 2 &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        compilation.GetTypeByMetadataName("System.EventArgs") is { } eventArgs &&
        SyntaxFacts.InheritsFrom(method.Parameters[1].Type, eventArgs);
}
