namespace Ward.Rules;

/// <summary>Exception text passed to an ASP.NET Core response factory. Migrated from AL1310.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1004ExceptionDetailsInResponseAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1004];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleMemberAccessExpression);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var access = (MemberAccessExpressionSyntax)context.Node;
        var name = access.Name.Identifier.Text;
        var isToString = name == "ToString";
        if (name is not ("Message" or "StackTrace" or "ToString") ||
            (isToString && access.Parent is not InvocationExpressionSyntax) ||
            !IsCatchVariable(access.Expression, context.SemanticModel, context.CancellationToken) ||
            !IsArgumentOfResponseFactory(access, context.SemanticModel, context.CancellationToken)) {
            return;
        }

        var shown = isToString ? $"{SyntaxFacts.Quote(access.Expression)}.ToString()" : SyntaxFacts.Quote(access);
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD1004, access.GetLocation(), shown));
    }

    private static bool IsCatchVariable(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) {
        var target = SyntaxFacts.WithoutParentheses(expression);
        if (target is not IdentifierNameSyntax || model.GetSymbolInfo(target, cancellationToken).Symbol is not ILocalSymbol local) {
            return false;
        }

        foreach (var reference in local.DeclaringSyntaxReferences) {
            if (reference.GetSyntax(cancellationToken) is CatchDeclarationSyntax) {
                return true;
            }
        }

        return false;
    }

    private static bool IsArgumentOfResponseFactory(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            switch (current) {
                case StatementSyntax or MemberDeclarationSyntax:
                    return false;
                case ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } }:
                    if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol {
                            Name: "BadRequest" or "Problem" or "StatusCode" or "Json",
                            ContainingType: {
                                Name: "Results" or "TypedResults",
                                ContainingNamespace: { Name: "Http", ContainingNamespace: { Name: "AspNetCore", ContainingNamespace: { Name: "Microsoft", ContainingNamespace.IsGlobalNamespace: true } } },
                            },
                        }) {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }
}
