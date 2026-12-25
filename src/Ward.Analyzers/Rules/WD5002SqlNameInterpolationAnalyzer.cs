namespace Ward.Rules;

/// <summary>A string hole outside value position of an interpolated CommandText (a name, a SET statement,
/// other SQL text) that code does not fix (<see cref="SqlHoles"/>). New in Ward 0.1.1.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD5002SqlNameInterpolationAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD5002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleAssignmentExpression, SyntaxKind.AddAssignmentExpression);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        foreach (var (hole, expression, position) in SqlHoles.Find((AssignmentExpressionSyntax)context.Node, context.SemanticModel, context.CancellationToken)) {
            if (position == SqlPosition.Other) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD5002, hole.GetLocation(), SyntaxFacts.Quote(expression)));
                return;
            }
        }
    }
}
