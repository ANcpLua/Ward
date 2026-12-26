namespace Ward.Rules;

/// <summary>`[ExcludeFromCodeCoverage]` without Justification on code with branches. Migrated from AL1506.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD4001CoverageExclusionWithoutJustificationAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD4001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (start.Compilation.GetTypeByMetadataName("System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute") is not { } attribute) {
                return;
            }

            start.RegisterSymbolAction(ctx => Analyze(ctx, attribute), SymbolKind.NamedType, SymbolKind.Method, SymbolKind.Property);
        });

    private static void Analyze(SymbolAnalysisContext context, INamedTypeSymbol attributeType) {
        var symbol = context.Symbol;
        if (symbol.IsImplicitlyDeclared) {
            return;
        }

        foreach (var attribute in symbol.GetAttributes()) {
            if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType) ||
                attribute.ApplicationSyntaxReference is not { } application ||
                HasJustification(attribute) ||
                !HasBranch(symbol, context.CancellationToken)) {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD4001,
                application.GetSyntax(context.CancellationToken).GetLocation(),
                symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }

    private static bool HasJustification(AttributeData attribute) {
        foreach (var argument in attribute.NamedArguments) {
            if (argument.Key == "Justification" && argument.Value.Value is string text && !string.IsNullOrWhiteSpace(text) && text != "<Pending>") {
                return true;
            }
        }

        return false;
    }

    private static bool HasBranch(ISymbol symbol, CancellationToken cancellationToken) {
        foreach (var reference in symbol.DeclaringSyntaxReferences) {
            foreach (var node in reference.GetSyntax(cancellationToken).DescendantNodes()) {
                if (node.Kind() is SyntaxKind.IfStatement or SyntaxKind.SwitchStatement or SyntaxKind.SwitchExpression or SyntaxKind.ForStatement or
                    SyntaxKind.ForEachStatement or SyntaxKind.ForEachVariableStatement or SyntaxKind.WhileStatement or SyntaxKind.DoStatement or
                    SyntaxKind.CatchClause or SyntaxKind.ConditionalExpression or SyntaxKind.CoalesceExpression or SyntaxKind.CoalesceAssignmentExpression) {
                    return true;
                }
            }
        }

        return false;
    }
}
