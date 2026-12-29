using Ward.Functional;

namespace Ward.Rules;

/// <summary>`throw new NotImplementedException()`: a placeholder that compiles. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1003NotImplementedStubAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1003];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (start.Compilation.GetTypeByMetadataName("System.NotImplementedException") is { } notImplemented) {
                start.RegisterOperationAction(ctx => Analyze(ctx, notImplemented), OperationKind.Throw);
            }
        });

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol notImplemented) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        if (ContainsNotImplemented(((IThrowOperation)context.Operation).Exception, notImplemented)) {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD1003,
                context.Operation.Syntax.GetLocation(),
                SyntaxFacts.ContainingMemberName(context.Operation.Syntax)));
        }
    }

    private static bool ContainsNotImplemented(IOperation? thrown, INamedTypeSymbol notImplemented) =>
        SyntaxFacts.UnwrapOperation(thrown) switch {
            IObjectCreationOperation creation => SymbolEqualityComparer.Default.Equals(creation.Type, notImplemented),
            var value => SyntaxFacts.Alternatives(value).Any(alternative => ContainsNotImplemented(alternative, notImplemented)),
        };
}
