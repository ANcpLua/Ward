using Ward.Functional;

namespace Ward.Rules;

/// <summary>`#pragma warning disable` without a comment, `[SuppressMessage]` without Justification. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD4002SuppressionWithoutReasonAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD4002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var hasCore = CoreScope.HasAnyCoreInCompilation(start.Compilation);
            var experimental = start.Compilation.GetTypeByMetadataName("System.Diagnostics.CodeAnalysis.ExperimentalAttribute");
            var suppress = start.Compilation.GetTypeByMetadataName("System.Diagnostics.CodeAnalysis.SuppressMessageAttribute");
            var unconditional = start.Compilation.GetTypeByMetadataName("System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute");
            start.RegisterSemanticModelAction(ctx => AnalyzePragmas(ctx, experimental, hasCore));
            if (suppress is not null || unconditional is not null) {
                start.RegisterSyntaxNodeAction(ctx => AnalyzeAttribute(ctx, suppress, unconditional, hasCore), SyntaxKind.Attribute);
            }
        });

    private static void AnalyzePragmas(SemanticModelAnalysisContext context, INamedTypeSymbol? experimentalAttribute, bool hasCore) {
        var root = context.SemanticModel.SyntaxTree.GetRoot(context.CancellationToken);
        if (!root.ContainsDirectives) {
            return;
        }

        HashSet<string>? experimental = null;
        for (var directive = root.GetFirstDirective(static d => d.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia));
             directive is not null;
             directive = directive.GetNextDirective(static d => d.IsKind(SyntaxKind.PragmaWarningDirectiveTrivia))) {
            if (directive is not PragmaWarningDirectiveTriviaSyntax { IsActive: true } pragma ||
                !pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword) ||
                HasComment(pragma)) {
                continue;
            }

            if (pragma.ErrorCodes.Count == 0) {
                if (hasCore && IsInCoreScope(context.SemanticModel, pragma, context.CancellationToken)) {
                    continue;
                }
            } else {
                var allHandledByCore = hasCore && IsInCoreScope(context.SemanticModel, pragma, context.CancellationToken);
                var allExperimental = true;
                foreach (var code in pragma.ErrorCodes) {
                    var id = code.ToString();
                    if (allHandledByCore && !WD8901SourceSuppressionAnalyzer.IsRuleId(id)) {
                        allHandledByCore = false;
                    }

                    if (allExperimental && id.IndexOf("EXP", StringComparison.Ordinal) < 0) {
                        var used = experimental ??= experimentalAttribute is null
                            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                            : ExperimentalIdsUsed(root, context.SemanticModel, experimentalAttribute, context.CancellationToken);
                        if (!used.Contains(id)) {
                            allExperimental = false;
                        }
                    }

                    if (!allExperimental && !allHandledByCore) {
                        break;
                    }
                }

                if (allExperimental || allHandledByCore) {
                    continue;
                }
            }

            var ids = pragma.ErrorCodes.Count == 0 ? "Every warning" : string.Join(", ", pragma.ErrorCodes.Select(static code => code.ToString()));
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4002, pragma.GetLocation(), ids));
        }
    }

    /// <summary>The diagnostic IDs of the `[Experimental]` APIs that the syntax in this file refers to.</summary>
    private static HashSet<string> ExperimentalIdsUsed(
        SyntaxNode root,
        SemanticModel model,
        INamedTypeSymbol experimentalAttribute,
        CancellationToken cancellationToken) {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var node in root.DescendantNodes()) {
            if (node is CommonForEachStatementSyntax foreachStmt) {
                var info = model.GetForEachStatementInfo(foreachStmt);
                AddExperimentalIds(info.GetEnumeratorMethod, experimentalAttribute, ids, seen);
                AddExperimentalIds(info.MoveNextMethod, experimentalAttribute, ids, seen);
                AddExperimentalIds(info.CurrentProperty, experimentalAttribute, ids, seen);
                AddExperimentalIds(info.DisposeMethod, experimentalAttribute, ids, seen);
            } else if (node is AwaitExpressionSyntax awaitExpr) {
                var info = model.GetAwaitExpressionInfo(awaitExpr);
                AddExperimentalIds(info.GetAwaiterMethod, experimentalAttribute, ids, seen);
                AddExperimentalIds(info.IsCompletedProperty, experimentalAttribute, ids, seen);
                AddExperimentalIds(info.GetResultMethod, experimentalAttribute, ids, seen);
            }

            if (node is ExpressionSyntax expr) {
                AddExperimentalIds(model.GetConversion(expr, cancellationToken).MethodSymbol, experimentalAttribute, ids, seen);
            }

            if (node is not (SimpleNameSyntax
                or BaseObjectCreationExpressionSyntax
                or ElementAccessExpressionSyntax
                or BinaryExpressionSyntax
                or AssignmentExpressionSyntax
                or ConstructorInitializerSyntax
                or PrefixUnaryExpressionSyntax
                or PostfixUnaryExpressionSyntax)) {
                continue;
            }

            var symbolInfo = model.GetSymbolInfo(node, cancellationToken);
            AddExperimentalIds(symbolInfo.Symbol, experimentalAttribute, ids, seen);
            foreach (var candidate in symbolInfo.CandidateSymbols) {
                AddExperimentalIds(candidate, experimentalAttribute, ids, seen);
            }
        }

        return ids;
    }

    // [Experimental] sits on the member, a containing type, the module or the assembly, all of which
    // are on the ContainingSymbol chain. A symbol seen before had its chain read then.
    private static void AddExperimentalIds(ISymbol? symbol, INamedTypeSymbol experimentalAttribute, HashSet<string> ids, HashSet<ISymbol> seen) {
        if (symbol is null) {
            return;
        }

        var current = symbol is IMethodSymbol { ReducedFrom: { } extension } ? extension.OriginalDefinition : symbol.OriginalDefinition;
        for (; current is not null && seen.Add(current); current = current.ContainingSymbol) {
            foreach (var attribute in current.GetAttributes()) {
                if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, experimentalAttribute) &&
                    attribute.ConstructorArguments.Length > 0 &&
                    attribute.ConstructorArguments[0].Value is string id) {
                    ids.Add(id);
                }
            }
        }
    }

    private static bool HasComment(PragmaWarningDirectiveTriviaSyntax pragma) {
        foreach (var trivia in pragma.DescendantTrivia()) {
            var text = trivia.Kind() switch {
                SyntaxKind.SingleLineCommentTrivia => trivia.ToString().Substring(2),
                SyntaxKind.MultiLineCommentTrivia => trivia.ToString() is { Length: >= 4 } s ? s.Substring(2, s.Length - 4) : "",
                _ => null,
            };
            if (text is not null && !string.IsNullOrWhiteSpace(text)) {
                return true;
            }
        }

        return false;
    }

    private static void AnalyzeAttribute(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol? suppress,
        INamedTypeSymbol? unconditional,
        bool hasCore) {
        var attribute = (AttributeSyntax)context.Node;
        if (context.SemanticModel.GetSymbolInfo(attribute, context.CancellationToken).Symbol is not IMethodSymbol ctor ||
            !((suppress is not null && SymbolEqualityComparer.Default.Equals(ctor.ContainingType, suppress)) ||
              (unconditional is not null && SymbolEqualityComparer.Default.Equals(ctor.ContainingType, unconditional)))) {
            return;
        }

        var checkId = "A rule";
        if (attribute.ArgumentList is { } arguments) {
            var positional = 0;
            foreach (var argument in arguments.Arguments) {
                if (argument.NameEquals is { Name.Identifier.ValueText: "Justification" }) {
                    var value = context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken);
                    if (value is { HasValue: true, Value: string text } && !string.IsNullOrWhiteSpace(text) && text != "<Pending>") {
                        return;
                    }
                } else if (argument.NameEquals is null) {
                    var index = positional++;
                    if ((argument.NameColon is { Name.Identifier.ValueText: "checkId" } ||
                         (argument.NameColon is null && index == 1)) &&
                        context.SemanticModel.GetConstantValue(argument.Expression, context.CancellationToken) is { HasValue: true, Value: string id }) {
                        var colon = id.IndexOf(':');
                        var parsed = (colon >= 0 ? id.Substring(0, colon) : id).Replace('\r', ' ').Replace('\n', ' ').Trim();
                        if (parsed.Length > 0) {
                            checkId = parsed;
                        }
                    }
                }
            }
        }

        if (hasCore && WD8901SourceSuppressionAnalyzer.IsRuleId(checkId) &&
            (CoreScope.IsInCore(context.ContainingSymbol) || IsAssemblyOrModuleTarget(attribute))) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4002, attribute.GetLocation(), checkId));
    }

    private static bool IsAssemblyOrModuleTarget(AttributeSyntax attribute) =>
        attribute.Parent is AttributeListSyntax { Target.Identifier: var target } &&
        (target.IsKind(SyntaxKind.AssemblyKeyword) || target.IsKind(SyntaxKind.ModuleKeyword));

    private static bool IsInCoreScope(SemanticModel model, PragmaWarningDirectiveTriviaSyntax pragma, CancellationToken cancellationToken) {
        if (CoreScope.IsInCore(model.GetEnclosingSymbol(pragma.SpanStart, cancellationToken))) {
            return true;
        }

        var nextToken = pragma.ParentTrivia.Token;
        return !nextToken.IsKind(SyntaxKind.EndOfFileToken) &&
               CoreScope.IsInCore(model.GetEnclosingSymbol(nextToken.SpanStart, cancellationToken));
    }
}
