namespace Ward.Rules;

/// <summary>`async void` whose `void` an override, interface member, partial declaration or void delegate
/// requires (<see cref="AsyncVoid"/>): `Task` does not compile there, so the fix keeps the member
/// synchronous and moves the work into an async Task method that catches its failure. New in Ward 0.1.1.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2005AsyncVoidRequiredByContractAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2005];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var method = (MethodDeclarationSyntax)context.Node;
        if (AsyncVoid.Classify(method, context.SemanticModel, context.CancellationToken) is { RequiredBy: { } requiredBy }) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2005, method.Identifier.GetLocation(), method.Identifier.Text, requiredBy));
        }
    }
}
