namespace Ward.Rules;

/// <summary>A catch-all whose block drops the exception. Adapted from AL1309, which reported every empty catch.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1001SwallowedExceptionAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.CatchClause);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var clause = (CatchClauseSyntax)context.Node;
        if (clause.Filter is not null) {
            return;
        }

        if (clause.Declaration is { } declaration &&
            context.SemanticModel.GetTypeInfo(declaration.Type, context.CancellationToken).Type is not
                INamedTypeSymbol { Name: "Exception", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } }) {
            return;
        }

        foreach (var statement in clause.Block.Statements) {
            if (!DropsFailure(statement)) {
                return;
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD1001,
            clause.CatchKeyword.GetLocation(),
            SyntaxFacts.ContainingMemberName(clause)));
    }

    private static bool DropsFailure(StatementSyntax statement) => statement switch {
        EmptyStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax => true,
        YieldStatementSyntax { RawKind: (int)SyntaxKind.YieldBreakStatement } => true,
        ReturnStatementSyntax { Expression: null } => true,
        ReturnStatementSyntax { Expression: { } value } => IsConstantLike(value),
        _ => false,
    };

    private static bool IsConstantLike(ExpressionSyntax value) => value switch {
        LiteralExpressionSyntax or DefaultExpressionSyntax => true,
        CollectionExpressionSyntax { Elements.Count: 0 } => true,
        ParenthesizedExpressionSyntax inner => IsConstantLike(inner.Expression),
        PrefixUnaryExpressionSyntax unary => IsConstantLike(unary.Operand),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed => IsConstantLike(suppressed.Operand),
        CastExpressionSyntax cast => IsConstantLike(cast.Expression),
        _ => false,
    };
}
