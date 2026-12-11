namespace Ward.Rules;

/// <summary>`#pragma warning disable` without a comment, `[SuppressMessage]` without Justification. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD4002SuppressionWithoutReasonAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD4002];

    protected override void Register(AnalysisContext context) {
        context.RegisterSyntaxTreeAction(AnalyzePragmas);
        context.RegisterSyntaxNodeAction(AnalyzeAttribute, SyntaxKind.Attribute);
    }

    private static void AnalyzePragmas(SyntaxTreeAnalysisContext context) {
        var root = context.Tree.GetRoot(context.CancellationToken);
        if (!root.ContainsDirectives) {
            return;
        }

        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false)) {
            if (!trivia.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia) ||
                trivia.GetStructure() is not PragmaWarningDirectiveTriviaSyntax pragma ||
                !pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword) ||
                HasComment(pragma) || OnlyExperimental(pragma)) {
                continue;
            }

            var ids = pragma.ErrorCodes.Count == 0 ? "Every warning" : string.Join(", ", pragma.ErrorCodes.Select(static code => code.ToString()));
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4002, pragma.GetLocation(), ids));
        }
    }

    // An ID such as MSTESTEXP or SKEXP0001 opts in to an experimental API; the opt-in is its own reason
    // (nami's two findings on 2026-12-11).
    private static bool OnlyExperimental(PragmaWarningDirectiveTriviaSyntax pragma) {
        if (pragma.ErrorCodes.Count == 0) {
            return false;
        }

        foreach (var code in pragma.ErrorCodes) {
            if (code.ToString().IndexOf("EXP", StringComparison.Ordinal) < 0) {
                return false;
            }
        }

        return true;
    }

    private static bool HasComment(PragmaWarningDirectiveTriviaSyntax pragma) {
        foreach (var trivia in pragma.DescendantTrivia()) {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)) {
                return true;
            }
        }

        return false;
    }

    private static void AnalyzeAttribute(SyntaxNodeAnalysisContext context) {
        var attribute = (AttributeSyntax)context.Node;
        var name = attribute.Name switch {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
            SimpleNameSyntax simple => simple.Identifier.Text,
            _ => "",
        };
        if (name is not ("SuppressMessage" or "SuppressMessageAttribute" or "UnconditionalSuppressMessage" or "UnconditionalSuppressMessageAttribute") ||
            context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol is not IMethodSymbol {
                ContainingType.ContainingNamespace: { Name: "CodeAnalysis", ContainingNamespace: { Name: "Diagnostics", ContainingNamespace.Name: "System" } },
            }) {
            return;
        }

        var checkId = "A rule";
        if (attribute.ArgumentList is { } arguments) {
            var positional = 0;
            foreach (var argument in arguments.Arguments) {
                if (argument.NameEquals is { Name.Identifier.Text: "Justification" }) {
                    var value = context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken);
                    if (value is { HasValue: true, Value: string text } && !string.IsNullOrWhiteSpace(text) && text != "<Pending>") {
                        return;
                    }
                } else if (argument.NameEquals is null && argument.NameColon is null && positional++ == 1 &&
                           context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken) is { HasValue: true, Value: string id }) {
                    var colon = id.IndexOf(':');
                    checkId = colon > 0 ? id.Substring(0, colon) : id;
                }
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4002, attribute.GetLocation(), checkId));
    }
}
