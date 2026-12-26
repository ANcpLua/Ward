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

        var unguarded = expression.Arms.Where(static arm => arm.Guard is null).ToList();
        var before = new List<IPatternOperation>();
        // A guarded arm leaves the compiler asking for one that takes the rest.
        for (var i = 0; i < unguarded.Count; i++) {
            var arm = unguarded[i];
            if (union.TakesNewCase(arm.Pattern) is Takes.Always) {
                var laterTakesNull = unguarded.Skip(i + 1).Any(later => union.TakesNull(later.Pattern) is Takes.Always);
                var nullCounts = (union.CanBeEmpty || MayBeNull(expression.Value)) && !laterTakesNull;
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, arm.Pattern.Syntax.GetLocation(),
                    union.Name, Advice(union, expression.Value, arm.Pattern, before, nullCounts)));
                return; // A new case never gets past this arm.
            }

            before.Add(arm.Pattern);
        }
    }

    private static void AnalyzeStatement(OperationAnalysisContext context) {
        var statement = (ISwitchOperation)context.Operation;
        if (UnionCases.Of(statement.Value, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

        foreach (var clause in statement.Cases.SelectMany(static section => section.Clauses).Where(union.IsCatchAll)) {
            List<IPatternOperation> others = [
                .. statement.Cases.SelectMany(static other => other.Clauses).OfType<IPatternCaseClauseOperation>()
                    .Where(other => other.Guard is null && other != clause).Select(static other => other.Pattern),
            ];
            var pattern = (clause as IPatternCaseClauseOperation)?.Pattern;
            // Reference types and unions that can be empty need `null` in statements so the compiler sees no path past the switch;
            // non-nullable custom [Union] structs (like Fprog.Option<T>) cannot be null.
            var nullCounts = union.CanBeEmpty || !union.IsValueType || MayBeNull(statement.Value);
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
            var taken = others.Select(other => union.TakesCase(other, @case)).ToList();
            if (takes is Takes.Never || taken.Contains(Takes.Always)) {
                continue;
            }

            (takes is Takes.Always && !taken.Contains(Takes.Sometimes) ? whole : partly).Add(UnionCases.Spell(@case, value));
        }

        if (nullCounts && (catchAll is null || union.TakesNull(catchAll) is Takes.Always) &&
            others.TrueForAll(other => union.TakesNull(other) is not Takes.Always)) {
            whole.Add("null");
        }

        var cases = string.Join(" or ", whole);
        if (cases.Length > 0 && catchAll?.Syntax.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any() is true) {
            var rhs = SyntaxFacts.OneLine(catchAll.Syntax);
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

    private static bool MayBeNull(IOperation value) =>
        value.Type is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } ||
        value.SemanticModel!.GetTypeInfo(value.Syntax).Nullability.FlowState is NullableFlowState.MaybeNull;
}
