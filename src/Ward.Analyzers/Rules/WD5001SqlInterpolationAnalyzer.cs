namespace Ward.Rules;

/// <summary>An interpolated string with a variable hole assigned to CommandText. Migrated from AL1306.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD5001SqlInterpolationAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD5001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleAssignmentExpression);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var assignment = (AssignmentExpressionSyntax)context.Node;
        if (assignment.Right is not InterpolatedStringExpressionSyntax interpolated ||
            assignment.Left is not MemberAccessExpressionSyntax { Name.Identifier.Text: "CommandText" } target ||
            context.SemanticModel.GetSymbolInfo(target, context.CancellationToken).Symbol is not IPropertySymbol property ||
            !IsDbCommand(property.ContainingType)) {
            return;
        }

        foreach (var content in interpolated.Contents) {
            if (content is InterpolationSyntax hole &&
                !context.SemanticModel.GetConstantValue(hole.Expression, context.CancellationToken).HasValue &&
                !IsStructural(hole.Expression, context.SemanticModel, context.CancellationToken)) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD5001, interpolated.GetLocation()));
                return;
            }
        }
    }

    // A static member holds SQL shape decided in code (nami's generated column lists), and a call to a
    // Quote/Escape method is the sanitizer itself; neither is a value from input. nami's six findings on
    // 2026-12-11 were these, and its CA2100 review had traced each to generated or quoted text.
    private static bool IsStructural(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) {
        var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
        if (symbol is IFieldSymbol { IsStatic: true } or IPropertySymbol { IsStatic: true }) {
            return true;
        }

        return symbol is IMethodSymbol method &&
               (method.Name.IndexOf("Quote", StringComparison.Ordinal) >= 0 || method.Name.IndexOf("Escape", StringComparison.Ordinal) >= 0);
    }

    private static bool IsDbCommand(ITypeSymbol type) {
        for (var current = type; current is not null; current = current.BaseType) {
            if (current is { Name: "DbCommand", ContainingNamespace: { Name: "Common", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } } }) {
                return true;
            }

            foreach (var candidate in current.AllInterfaces) {
                if (candidate is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } }) {
                    return true;
                }
            }
        }

        if (type.TypeKind == TypeKind.Interface && type is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } }) {
            return true;
        }

        return false;
    }
}
