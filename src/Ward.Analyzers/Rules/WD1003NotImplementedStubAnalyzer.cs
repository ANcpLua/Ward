namespace Ward.Rules;

/// <summary>`throw new NotImplementedException()`: a placeholder that compiles. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1003NotImplementedStubAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1003];

    protected override void Register(AnalysisContext context) =>
        context.RegisterOperationAction(Analyze, OperationKind.Throw);

    private static void Analyze(OperationAnalysisContext context) {
        var thrown = ((IThrowOperation)context.Operation).Exception;
        while (thrown is IConversionOperation conversion) {
            thrown = conversion.Operand;
        }

        if (thrown is IObjectCreationOperation {
                Type: INamedTypeSymbol { Name: "NotImplementedException", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } },
            }) {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD1003,
                context.Operation.Syntax.GetLocation(),
                SyntaxFacts.ContainingMemberName(context.Operation.Syntax)));
        }
    }
}
