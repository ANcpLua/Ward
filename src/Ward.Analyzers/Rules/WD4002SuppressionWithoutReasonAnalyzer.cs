namespace Ward.Rules;

/// <summary>`#pragma warning disable` without a comment, `[SuppressMessage]` without Justification. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD4002SuppressionWithoutReasonAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD4002];

    protected override void Register(AnalysisContext context) {
        context.RegisterSemanticModelAction(AnalyzePragmas);
        context.RegisterSyntaxNodeAction(AnalyzeAttribute, SyntaxKind.Attribute);
    }

    private static void AnalyzePragmas(SemanticModelAnalysisContext context) {
        var root = context.SemanticModel.SyntaxTree.GetRoot(context.CancellationToken);
        if (!root.ContainsDirectives) {
            return;
        }

        HashSet<string>? experimental = null;
        foreach (var trivia in root.DescendantTrivia(descendIntoTrivia: false)) {
            if (!trivia.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia) ||
                trivia.GetStructure() is not PragmaWarningDirectiveTriviaSyntax pragma ||
                !pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword) ||
                HasComment(pragma)) {
                continue;
            }

            if (pragma.ErrorCodes.Count > 0) {
                var used = experimental ??= ExperimentalIdsUsed(root, context.SemanticModel, context.CancellationToken);
                if (pragma.ErrorCodes.All(code => IsExperimentalOptIn(code.ToString(), used))) {
                    continue;
                }
            }

            var ids = pragma.ErrorCodes.Count == 0 ? "Every warning" : string.Join(", ", pragma.ErrorCodes.Select(static code => code.ToString()));
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4002, pragma.GetLocation(), ids));
        }
    }

    // A disable of an experimental API's ID opts in to that API; the opt-in is its own reason. The ID is
    // one the file's code uses through `[Experimental("ID")]` (SYSLIB5001, OPENAI001: the 2026-12-11
    // debunk), or by convention one with EXP in it (MSTESTEXP, SKEXP0001: nami's two findings that day).
    private static bool IsExperimentalOptIn(string id, HashSet<string> used) =>
        id.IndexOf("EXP", StringComparison.Ordinal) >= 0 || used.Contains(id);

    /// <summary>The diagnostic IDs of the `[Experimental]` APIs that the syntax in this file refers to.</summary>
    private static HashSet<string> ExperimentalIdsUsed(SyntaxNode root, SemanticModel model, CancellationToken cancellationToken) {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var node in root.DescendantNodes()) {
            if (node is not (SimpleNameSyntax
                or BaseObjectCreationExpressionSyntax
                or ElementAccessExpressionSyntax
                or BinaryExpressionSyntax
                or PrefixUnaryExpressionSyntax
                or PostfixUnaryExpressionSyntax)) {
                continue;
            }

            var info = model.GetSymbolInfo(node, cancellationToken);
            if (info.Symbol is { } symbol) {
                AddExperimentalIds(symbol, ids, seen);
            }

            foreach (var candidate in info.CandidateSymbols) {
                AddExperimentalIds(candidate, ids, seen);
            }
        }

        return ids;
    }

    // [Experimental] sits on the member, a containing type, the module or the assembly, all of which
    // are on the ContainingSymbol chain. A symbol seen before had its chain read then.
    private static void AddExperimentalIds(ISymbol symbol, HashSet<string> ids, HashSet<ISymbol> seen) {
        var current = symbol is IMethodSymbol { ReducedFrom: { } extension } ? extension : symbol.OriginalDefinition;
        for (; current is not null && seen.Add(current); current = current.ContainingSymbol) {
            foreach (var attribute in current.GetAttributes()) {
                if (attribute.AttributeClass is {
                        Name: "ExperimentalAttribute",
                        ContainingNamespace: { Name: "CodeAnalysis", ContainingNamespace: { Name: "Diagnostics", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
                    } &&
                    attribute.ConstructorArguments.Length > 0 &&
                    attribute.ConstructorArguments[0].Value is string id) {
                    ids.Add(id);
                }
            }
        }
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
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
            SimpleNameSyntax simple => simple.Identifier.Text,
            _ => "",
        };
        if (name is not ("SuppressMessage" or "SuppressMessageAttribute" or "UnconditionalSuppressMessage" or "UnconditionalSuppressMessageAttribute") ||
            context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol is not IMethodSymbol {
                ContainingType.ContainingNamespace: { Name: "CodeAnalysis", ContainingNamespace: { Name: "Diagnostics", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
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
                } else if (((argument.NameEquals is null && argument.NameColon is null && positional++ == 1) ||
                            argument.NameColon is { Name.Identifier.Text: "checkId" }) &&
                           context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken) is { HasValue: true, Value: string id }) {
                    var colon = id.IndexOf(':');
                    checkId = colon > 0 ? id.Substring(0, colon) : id;
                }
            }
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4002, attribute.GetLocation(), checkId));
    }
}
