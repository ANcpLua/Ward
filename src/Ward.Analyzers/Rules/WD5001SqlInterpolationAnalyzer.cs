namespace Ward.Rules;

/// <summary>A string hole in value position of an interpolated CommandText, where a parameter goes. Migrated
/// from AL1306. Holes outside value position are WD5002's (<see cref="SqlHoles"/>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD5001SqlInterpolationAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD5001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleAssignmentExpression);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        foreach (var (hole, position) in SqlHoles.Find((AssignmentExpressionSyntax)context.Node, context.SemanticModel, context.CancellationToken)) {
            if (position == SqlPosition.Value) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD5001, hole.GetLocation(), hole.Expression.ToString()));
                return;
            }
        }
    }
}
