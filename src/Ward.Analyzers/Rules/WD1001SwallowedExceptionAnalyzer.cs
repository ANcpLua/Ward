namespace Ward.Rules;

/// <summary>A catch-all whose block drops the exception. Adapted from AL1309, which reported every empty catch.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1001SwallowedExceptionAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var systemException = start.Compilation.GetTypeByMetadataName("System.Exception");
            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, systemException), SyntaxKind.CatchClause);
        });

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol? systemException) {
        var clause = (CatchClauseSyntax)context.Node;
        if (clause.Filter is not null) {
            return;
        }

        if (clause.Declaration is { } declaration &&
            (systemException is null ||
             !SymbolEqualityComparer.Default.Equals(context.SemanticModel.GetTypeInfo(declaration.Type, context.CancellationToken).Type, systemException))) {
            return;
        }

        foreach (var statement in clause.Block.Statements) {
            if (!DropsFailure(statement, context.SemanticModel, context.CancellationToken)) {
                return;
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD1001,
            clause.CatchKeyword.GetLocation(),
            SyntaxFacts.ContainingMemberName(clause)));
    }

    private static bool DropsFailure(StatementSyntax statement, SemanticModel model, CancellationToken cancellationToken) {
        switch (statement) {
            case EmptyStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax:
            case YieldStatementSyntax { RawKind: (int)SyntaxKind.YieldBreakStatement }:
            case ReturnStatementSyntax { Expression: null }:
                return true;
            case ReturnStatementSyntax { Expression: { } value }:
                return IsConstantLike(value, model, cancellationToken);
            case BlockSyntax block:
                foreach (var inner in block.Statements) {
                    if (!DropsFailure(inner, model, cancellationToken)) {
                        return false;
                    }
                }

                return true;
            default:
                return false;
        }
    }

    private static bool IsConstantLike(ExpressionSyntax value, SemanticModel model, CancellationToken cancellationToken) {
        if (model.GetConstantValue(value, cancellationToken).HasValue) {
            return true;
        }

        return value switch {
            LiteralExpressionSyntax or DefaultExpressionSyntax => true,
            CollectionExpressionSyntax { Elements.Count: 0 } => true,
            ParenthesizedExpressionSyntax inner => IsConstantLike(inner.Expression, model, cancellationToken),
            PrefixUnaryExpressionSyntax unary => IsConstantLike(unary.Operand, model, cancellationToken),
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed => IsConstantLike(suppressed.Operand, model, cancellationToken),
            CastExpressionSyntax cast => IsConstantLike(cast.Expression, model, cancellationToken),
            _ => false,
        };
    }
}
