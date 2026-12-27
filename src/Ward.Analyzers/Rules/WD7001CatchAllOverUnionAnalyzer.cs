using Ward.Functional;

namespace Ward.Rules;

/// <summary>An arm or label of a switch over a union or closed class that would also take a case added later.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7001CatchAllOverUnionAnalyzer : WardAnalyzer {
    private const string NestedAdvice =
        "replace this catch-all with one arm or label per case of the union";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            // A test expects one case; a new one is nothing it has to deal with.
            if (!SyntaxFacts.IsTestAssembly(start.Compilation)) {
                var unions = new UnionModel(start.Compilation);
                start.RegisterOperationAction(ctx => AnalyzeExpression(ctx, unions), OperationKind.SwitchExpression);
                start.RegisterOperationAction(ctx => AnalyzeStatement(ctx, unions), OperationKind.Switch);
            }
        });

    private static void AnalyzeExpression(OperationAnalysisContext context, UnionModel unions) {
        var expression = (ISwitchExpressionOperation)context.Operation;
        var cancellationToken = context.CancellationToken;
        if (UnionCases.Of(expression.Value, context.Compilation, cancellationToken) is { } union) {
            var arms = expression.Arms;
            SyntaxNode? reportedTop = null;
            // A guarded arm leaves the compiler asking for one that takes the rest.
            for (var i = 0; i < arms.Length; i++) {
                var arm = arms[i];
                if (arm.Guard is null && union.TakesNewCase(arm.Pattern) is Takes.Always) {
                    var before = new List<IPatternOperation>(i);
                    for (var j = 0; j < i; j++) {
                        if (arms[j].Guard is null) {
                            before.Add(arms[j].Pattern);
                        }
                    }

                    var laterTakesNull = false;
                    for (var j = i + 1; j < arms.Length; j++) {
                        if (arms[j].Guard is null && union.TakesNull(arms[j].Pattern) is Takes.Always) {
                            laterTakesNull = true;
                            break;
                        }
                    }

                    var nullCounts = (union.CanBeEmpty || MayBeNull(expression.Value)) && !laterTakesNull;
                    reportedTop = PatternSyntax(arm.Pattern);
                    context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, reportedTop.GetLocation(),
                        union.Name, Advice(union, expression.Value, arm.Pattern, before, nullCounts)));
                    break; // A new case never gets past this arm.
                }
            }

            // Also inspect nested subpatterns over union properties/elements (e.g. `Order { Pet: _ }`).
            foreach (var arm in arms) {
                if (arm.Guard is not null || ReferenceEquals(PatternSyntax(arm.Pattern), reportedTop)) {
                    continue;
                }

                ReportNestedSubpatterns(context, unions, arm.Pattern, cancellationToken);
            }

            return;
        }

        // Tuples with union elements, upcast unions (`(object)pet`), and constrained generic union type parameters.
        string? fallbackName = null;
        foreach (var arm in expression.Arms) {
            if (arm.Guard is not null) {
                continue;
            }

            foreach (var catchAll in unions.GetCatchAlls(expression.Value, arm.Pattern, cancellationToken)) {
                fallbackName ??= FallbackUnionName(expression.Value, unions, cancellationToken);
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, catchAll.GetLocation(),
                    fallbackName, NestedAdvice));
            }
        }
    }

    private static void AnalyzeStatement(OperationAnalysisContext context, UnionModel unions) {
        var statement = (ISwitchOperation)context.Operation;
        var cancellationToken = context.CancellationToken;
        if (UnionCases.Of(statement.Value, context.Compilation, cancellationToken) is { } union) {
            List<ICaseClauseOperation>? catchAlls = null;
            List<IPatternCaseClauseOperation>? unguardedPatterns = null;
            foreach (var section in statement.Cases) {
                foreach (var clause in section.Clauses) {
                    if (union.IsCatchAll(clause)) {
                        (catchAlls ??= []).Add(clause);
                    }

                    if (clause is IPatternCaseClauseOperation { Guard: null } label) {
                        (unguardedPatterns ??= []).Add(label);
                    }
                }
            }

            HashSet<SyntaxNode>? reportedNodes = null;
            if (catchAlls is not null) {
                reportedNodes = [];
                var nullCounts = union.CanBeEmpty || !union.IsValueType || MayBeNull(statement.Value);
                var others = new List<IPatternOperation>(unguardedPatterns?.Count ?? 0);
                foreach (var clause in catchAlls) {
                    others.Clear();
                    if (unguardedPatterns is not null) {
                        foreach (var label in unguardedPatterns) {
                            if (label != clause) {
                                others.Add(label.Pattern);
                            }
                        }
                    }

                    var pattern = (clause as IPatternCaseClauseOperation)?.Pattern;
                    var syntax = pattern is not null ? PatternSyntax(pattern) : null;
                    if (syntax is not null) {
                        reportedNodes.Add(syntax);
                    }

                    context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001,
                        syntax?.GetLocation() ?? ((DefaultSwitchLabelSyntax)clause.Syntax).Keyword.GetLocation(),
                        union.Name, Advice(union, statement.Value, pattern, others, nullCounts)));
                }
            }

            // Nested subpatterns over union properties/elements inside statement labels.
            foreach (var section in statement.Cases) {
                foreach (var clause in section.Clauses) {
                    if (clause is not IPatternCaseClauseOperation { Guard: null } label) {
                        continue;
                    }

                    if (reportedNodes?.Contains(PatternSyntax(label.Pattern)) ?? false) {
                        continue;
                    }

                    ReportNestedSubpatterns(context, unions, label.Pattern, cancellationToken);
                }
            }

            return;
        }

        // Tuples with union elements, upcast unions, and constrained generic type parameters in switch statements.
        string? fallbackName = null;
        foreach (var section in statement.Cases) {
            foreach (var clause in section.Clauses) {
                switch (clause) {
                    case IDefaultCaseClauseOperation { Syntax: DefaultSwitchLabelSyntax label }
                        when unions.GetUnionOfExpression(statement.Value, cancellationToken) is not null
                             || unions.GetTupleWithUnionElement(statement.Value, cancellationToken) is not null:
                        fallbackName ??= FallbackUnionName(statement.Value, unions, cancellationToken);
                        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, label.Keyword.GetLocation(),
                            fallbackName, NestedAdvice));
                        break;
                    case IPatternCaseClauseOperation { Guard: null } pattern:
                        foreach (var catchAll in unions.GetCatchAlls(statement.Value, pattern.Pattern, cancellationToken)) {
                            fallbackName ??= FallbackUnionName(statement.Value, unions, cancellationToken);
                            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, catchAll.GetLocation(),
                                fallbackName, NestedAdvice));
                        }

                        break;
                }
            }
        }
    }

    private static void ReportNestedSubpatterns(
        OperationAnalysisContext context, UnionModel unions, IPatternOperation pattern, CancellationToken cancellationToken) {
        switch (pattern) {
            case IBinaryPatternOperation binary:
                ReportNestedSubpatterns(context, unions, binary.LeftPattern, cancellationToken);
                ReportNestedSubpatterns(context, unions, binary.RightPattern, cancellationToken);
                break;
            case INegatedPatternOperation negated:
                ReportNestedSubpatterns(context, unions, negated.Pattern, cancellationToken);
                break;
            case IRecursivePatternOperation recursive:
                foreach (var sub in recursive.DeconstructionSubpatterns) {
                    ReportSubpatternCatchAlls(context, unions, sub, cancellationToken);
                }

                foreach (var prop in recursive.PropertySubpatterns) {
                    // Skip the union's own `.Value` property, which is already judged at the top level by UnionCases.
                    if (prop.Member is IPropertyReferenceOperation { Property: { Name: "Value", ContainingType.IsUnion: true }, Instance: IInstanceReferenceOperation }) {
                        continue;
                    }

                    ReportSubpatternCatchAlls(context, unions, prop.Pattern, cancellationToken);
                }

                break;
            case IListPatternOperation list:
                foreach (var element in list.Patterns) {
                    ReportSubpatternCatchAlls(context, unions, element, cancellationToken);
                }

                break;
        }
    }

    private static void ReportSubpatternCatchAlls(
        OperationAnalysisContext context, UnionModel unions, IPatternOperation subpattern, CancellationToken cancellationToken) {
        if (unions.GetUnionType(subpattern.InputType, cancellationToken) is { } nestedUnion) {
            foreach (var catchAll in unions.GetSubpatternCatchAlls(subpattern, cancellationToken)) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, catchAll.GetLocation(),
                    nestedUnion.Type.Name, NestedAdvice));
            }
        } else {
            ReportNestedSubpatterns(context, unions, subpattern, cancellationToken);
        }
    }

    private static SyntaxNode PatternSyntax(IPatternOperation pattern) =>
        pattern.Syntax.Parent is VarPatternSyntax varPattern ? varPattern : pattern.Syntax;

    private static string FallbackUnionName(IOperation value, UnionModel unions, CancellationToken cancellationToken) {
        if (unions.GetUnionOfExpression(value, cancellationToken) is { } direct) {
            return direct.Type.Name;
        }

        if (unions.GetTupleWithUnionElement(value, cancellationToken) is { } tuple) {
            foreach (var field in tuple.TupleElements) {
                if (unions.GetUnionType(field.Type, cancellationToken) is { } elementUnion) {
                    return elementUnion.Type.Name;
                }
            }
        }

        return "the union";
    }

    /// <summary>The pattern to write in place of the catch-all, so the fix needs no second look at the union.</summary>
    private static string Advice(UnionCases union, IOperation value, IPatternOperation? catchAll,
        List<IPatternOperation> others, bool nullCounts) {
        var whole = new List<string>();
        var partly = new List<string>();
        foreach (var @case in union.Leaves) {
            var takes = catchAll is null ? Takes.Always : union.TakesCase(catchAll, @case);
            if (takes is Takes.Never) {
                continue;
            }

            var fullyTaken = false;
            var partlyTaken = false;
            foreach (var other in others) {
                var otherTakes = union.TakesCase(other, @case);
                if (otherTakes is Takes.Always) {
                    fullyTaken = true;
                    break;
                }

                if (otherTakes is Takes.Sometimes) {
                    partlyTaken = true;
                }
            }

            if (fullyTaken) {
                continue;
            }

            (takes is Takes.Always && !partlyTaken ? whole : partly).Add(UnionCases.Spell(@case, value));
        }

        if (nullCounts && (catchAll is null || union.TakesNull(catchAll) is Takes.Always) && !AnyTakesNull(union, others)) {
            whole.Add("null");
        }

        var cases = string.Join(" or ", whole);
        if (cases.Length > 0 && catchAll is not null && HasVariableDesignation(catchAll.Syntax)) {
            var rhs = FormatPattern(catchAll.Syntax);
            if (catchAll is IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or }) {
                rhs = $"({rhs})";
            }

            cases = $"{(whole.Count > 1 ? $"({cases})" : cases)} and {rhs}"; // The arm uses the variable.
        }

        var rest = partly.Count > 0 ? $"what the other arms leave of {string.Join(" and ", partly)}" : "";
        var advice = (cases.Length > 0, rest.Length > 0) switch {
            (true, true) => $"write what it stands for: {cases}, and {rest}",
            (true, false) => $"write what it stands for: {cases}",
            (false, true) => $"write {rest}, if anything",
            (false, false) => "each case is named already, so delete it",
        };
        return union.IsReadFromValue ? $"switch on the union itself and not on its Value, and {advice}" : advice;
    }

    private static bool AnyTakesNull(UnionCases union, List<IPatternOperation> others) {
        foreach (var other in others) {
            if (union.TakesNull(other) is Takes.Always) {
                return true;
            }
        }

        return false;
    }

    private static bool MayBeNull(IOperation value) =>
        value.Type is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } ||
        value.SemanticModel!.GetTypeInfo(value.Syntax).Nullability.FlowState is NullableFlowState.MaybeNull;

    private static bool HasVariableDesignation(SyntaxNode syntax) {
        foreach (var node in syntax.DescendantNodesAndSelf()) {
            if (node is SingleVariableDesignationSyntax) {
                return true;
            }
        }

        return false;
    }

    // Strip single-line and block comments before collapsing newlines so a `// ...` inside the pattern cannot comment out its tail.
    private static string FormatPattern(SyntaxNode syntax) {
        var stripped = syntax.ReplaceTrivia(
            syntax.DescendantTrivia().Where(static trivia =>
                trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)),
            static (_, _) => SyntaxFactory.Space);
        return SyntaxFacts.OneLine(stripped);
    }
}
