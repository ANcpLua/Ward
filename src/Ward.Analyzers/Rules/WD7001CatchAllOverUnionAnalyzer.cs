namespace Ward.Rules;

/// <summary>An arm or label of a switch over a union or closed class that would also take a case added later.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7001CatchAllOverUnionAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            // A test expects one case; a new one is nothing it has to deal with.
            if (!SyntaxFacts.IsTestAssembly(start.Compilation)) {
                start.RegisterOperationAction(AnalyzeExpression, OperationKind.SwitchExpression);
                start.RegisterOperationAction(AnalyzeStatement, OperationKind.Switch);
            }
        });

    private static void AnalyzeExpression(OperationAnalysisContext context) {
        var expression = (ISwitchExpressionOperation)context.Operation;
        if (UnionCases.Of(expression.Value, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

        var arms = expression.Arms;
        // A guarded arm leaves the compiler asking for one that takes the rest.
        for (var i = 0; i < arms.Length; i++) {
            var arm = arms[i];
            if (arm.Guard is not null || union.TakesNewCase(arm.Pattern) is not Takes.Always) {
                continue;
            }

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
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, arm.Pattern.Syntax.GetLocation(),
                union.Name, Advice(union, expression.Value, arm.Pattern, before, nullCounts)));
            return; // A new case never gets past this arm.
        }
    }

    private static void AnalyzeStatement(OperationAnalysisContext context) {
        var statement = (ISwitchOperation)context.Operation;
        if (UnionCases.Of(statement.Value, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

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

        if (catchAlls is null) {
            return;
        }

        // Reference types and unions that can be empty need `null` in statements so the compiler sees no path past the switch;
        // non-nullable custom [Union] structs (like Fprog.Option<T>) cannot be null.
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
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001,
                pattern?.Syntax.GetLocation() ?? ((DefaultSwitchLabelSyntax)clause.Syntax).Keyword.GetLocation(),
                union.Name, Advice(union, statement.Value, pattern, others, nullCounts)));
        }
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

    private static bool MayBeNull(IOperation value) =>
        value.Type is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } ||
        value.SemanticModel!.GetTypeInfo(value.Syntax).Nullability.FlowState is NullableFlowState.MaybeNull;
}
