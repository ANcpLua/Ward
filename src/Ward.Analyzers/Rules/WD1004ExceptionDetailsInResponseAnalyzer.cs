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
        var previous = node;
        for (var current = node.Parent; current is not null; previous = current, current = current.Parent) {
            switch (current) {
                case StatementSyntax or MemberDeclarationSyntax or IsPatternExpressionSyntax:
                    return false;
                case ConditionalExpressionSyntax conditional when conditional.Condition == previous:
                    return false;
                case BinaryExpressionSyntax binary:
                    if (!binary.IsKind(SyntaxKind.AddExpression) ||
                        model.GetTypeInfo(binary, cancellationToken).Type?.SpecialType != SpecialType.System_String) {
                        return false;
                    }

                    break;
                case MemberAccessExpressionSyntax member when member.Expression == previous && member.Parent is not InvocationExpressionSyntax:
                    if (model.GetTypeInfo(member, cancellationToken).Type?.SpecialType != SpecialType.System_String) {
                        return false;
                    }

                    break;
                case ConditionalAccessExpressionSyntax conditional when conditional.Expression == previous:
                    if (model.GetTypeInfo(conditional, cancellationToken).Type?.SpecialType != SpecialType.System_String) {
                        return false;
                    }

                    break;
                case InvocationExpressionSyntax invocation when invocation.Expression == previous:
                    if (previous != node &&
                        (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol receiverMethod ||
                         !ForwardsText(receiverMethod))) {
                        return false;
                    }

                    break;
                case ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } }:
                    if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method) {
                        return false;
                    }

                    if (IsResponseFactory(method)) {
                        return true;
                    }

                    if (!ForwardsText(method)) {
                        return false;
                    }

                    break;
            }
        }

        return false;
    }

    private static bool IsResponseFactory(IMethodSymbol method) =>
        method is {
            Name: "BadRequest" or "Problem" or "StatusCode" or "Json",
            ContainingType: {
                Name: "Results" or "TypedResults",
                ContainingNamespace: {
                    Name: "Http",
                    ContainingNamespace: {
                        Name: "AspNetCore",
                        ContainingNamespace: { Name: "Microsoft", ContainingNamespace.IsGlobalNamespace: true },
                    },
                },
            },
        };

    // Only walk through calls that forward string text (string.Concat/Format/Join and string-returning
    // methods on System.String). Custom helpers (e.g. hashing) or non-string projections stay quiet.
    private static bool ForwardsText(IMethodSymbol method) =>
        method.ContainingType.SpecialType == SpecialType.System_String &&
        method.ReturnType.SpecialType == SpecialType.System_String;
}
