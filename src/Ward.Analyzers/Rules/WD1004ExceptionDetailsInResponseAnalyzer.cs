namespace Ward.Rules;

/// <summary>Exception text passed to an ASP.NET Core response factory. Migrated from AL1310.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1004ExceptionDetailsInResponseAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1004];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var results = start.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.Results");
            var typedResults = start.Compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Http.TypedResults");
            if (results is null && typedResults is null) {
                return;
            }

            start.RegisterSyntaxNodeAction(
                ctx => Analyze(ctx, results, typedResults),
                SyntaxKind.SimpleMemberAccessExpression,
                SyntaxKind.MemberBindingExpression);
        });

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol? results, INamedTypeSymbol? typedResults) {
        var (target, startNode, location, shown) = context.Node switch {
            MemberAccessExpressionSyntax { Name.Identifier.Text: var n and ("Message" or "StackTrace" or "ToString") } access
                when n != "ToString" || access.Parent is InvocationExpressionSyntax => (
                access.Expression,
                (SyntaxNode)access,
                access.GetLocation(),
                n == "ToString" ? $"{SyntaxFacts.Quote(access.Expression)}.ToString()" : SyntaxFacts.Quote(access)),
            MemberBindingExpressionSyntax { Name.Identifier.Text: var n and ("Message" or "StackTrace" or "ToString") } binding
                when (n != "ToString" || binding.Parent is InvocationExpressionSyntax) &&
                     SyntaxFacts.EnclosingConditionalAccess(binding) is { } cond => (
                cond.Expression,
                (SyntaxNode)(n == "ToString" ? binding.Parent! : binding),
                binding.GetLocation(),
                n == "ToString" ? $"{SyntaxFacts.Quote(cond.Expression)}?.ToString()" : $"{SyntaxFacts.Quote(cond.Expression)}?.{n}"),
            _ => default,
        };

        if (target is null ||
            !IsCatchVariable(target, context.SemanticModel, context.CancellationToken) ||
            !IsArgumentOfResponseFactory(startNode, results, typedResults, context.SemanticModel, context.CancellationToken)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD1004, location, shown));
    }

    private static bool IsCatchVariable(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) {
        var target = SyntaxFacts.UnwrapExpression(expression);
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

    private static bool IsArgumentOfResponseFactory(
        SyntaxNode node,
        INamedTypeSymbol? results,
        INamedTypeSymbol? typedResults,
        SemanticModel model,
        CancellationToken cancellationToken) {
        var previous = node;
        for (var current = node.Parent; current is not null; previous = current, current = current.Parent) {
            switch (current) {
                case StatementSyntax or MemberDeclarationSyntax or IsPatternExpressionSyntax:
                    return false;
                case ConditionalExpressionSyntax conditional when conditional.Condition == previous:
                    return false;
                case SwitchExpressionSyntax sw when sw.GoverningExpression == previous:
                    return false;
                case BinaryExpressionSyntax binary:
                    if (!binary.IsKind(SyntaxKind.AddExpression) && !binary.IsKind(SyntaxKind.CoalesceExpression)) {
                        return false;
                    }

                    if (model.GetTypeInfo(binary, cancellationToken).Type?.SpecialType != SpecialType.System_String) {
                        return false;
                    }

                    break;
                case MemberAccessExpressionSyntax member when member.Expression == previous && member.Parent is not InvocationExpressionSyntax:
                    if (model.GetTypeInfo(member.Expression, cancellationToken).Type?.SpecialType != SpecialType.System_String ||
                        model.GetTypeInfo(member, cancellationToken).Type?.SpecialType != SpecialType.System_String) {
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

                    if (IsResponseFactory(method, results, typedResults)) {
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

    private static bool IsResponseFactory(IMethodSymbol method, INamedTypeSymbol? results, INamedTypeSymbol? typedResults) =>
        method.Name is "BadRequest" or "Problem" or "StatusCode" or "Json" &&
        ((results is not null && SymbolEqualityComparer.Default.Equals(method.ContainingType, results)) ||
         (typedResults is not null && SymbolEqualityComparer.Default.Equals(method.ContainingType, typedResults)));

    // Only walk through calls that forward string text (string.Concat/Format/Join and string-returning
    // methods on System.String). Custom helpers (e.g. hashing) or non-string projections stay quiet.
    private static bool ForwardsText(IMethodSymbol method) =>
        method.ContainingType.SpecialType == SpecialType.System_String &&
        method.ReturnType.SpecialType == SpecialType.System_String;
}
