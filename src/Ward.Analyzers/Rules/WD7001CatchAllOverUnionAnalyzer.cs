namespace Ward.Rules;

/// <summary>An arm or label of a switch over a union or closed class that would also take a case added later.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7001CatchAllOverUnionAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7001];

    protected override void Register(AnalysisContext context) {
        context.RegisterOperationAction(AnalyzeExpression, OperationKind.SwitchExpression);
        context.RegisterOperationAction(AnalyzeStatement, OperationKind.Switch);
    }

    private static void AnalyzeExpression(OperationAnalysisContext context) {
        var expression = (ISwitchExpressionOperation)context.Operation;
        if (UnionCases.Of(expression.Value, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

        var before = new List<IPatternOperation>();
        // A guarded arm leaves the compiler asking for one that takes the rest.
        foreach (var arm in expression.Arms.Where(static arm => arm.Guard is null)) {
            if (union.TakesNewCase(arm.Pattern) is Takes.Always) {
                if (!Throws(arm.Value)) {
                    var nullCounts = union.CanBeEmpty || MayBeNull(expression.Value);
                    context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, arm.Pattern.Syntax.GetLocation(),
                        union.Name, Advice(union, expression.Value, arm.Pattern, before, nullCounts)));
                }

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

        foreach (var section in statement.Cases) {
            if (section.Clauses.FirstOrDefault(union.IsCatchAll) is not { } clause || AlwaysThrows(section)) {
                continue;
            }

            List<IPatternOperation> others = [
                .. statement.Cases.SelectMany(static other => other.Clauses).OfType<IPatternCaseClauseOperation>()
                    .Where(other => other.Guard is null && other != clause).Select(static other => other.Pattern),
            ];
            var pattern = (clause as IPatternCaseClauseOperation)?.Pattern;
            // Null counts in every statement: without a label for it, the compiler sees a way past the switch.
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001,
                pattern?.Syntax.GetLocation() ?? ((DefaultSwitchLabelSyntax)clause.Syntax).Keyword.GetLocation(),
                union.Name, Advice(union, statement.Value, pattern, others, nullCounts: true)));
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
            cases = $"{(whole.Count > 1 ? $"({cases})" : cases)} and {catchAll.Syntax}"; // The arm uses the variable.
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

    // Where everything ends in an exception, no new case passes unnoticed.
    private static bool Throws(IOperation body) => body switch {
        IThrowOperation => true,
        IInvocationOperation call => NeverReturns(call.TargetMethod),
        IConversionOperation conversion => Throws(conversion.Operand),
        _ => false,
    };

    private static bool AlwaysThrows(ISwitchCaseOperation section) {
        var statements = ((SwitchSectionSyntax)section.Syntax).Statements;
        while (statements.Count == 1 && statements[0] is BlockSyntax block) {
            statements = block.Statements;
        }

        if (statements.Count == 0) {
            return false;
        }

        var model = section.SemanticModel;
        var end = statements.IndexOf(statement => statement is ThrowStatementSyntax ||
            statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } &&
            model.GetSymbolInfo(call).Symbol is IMethodSymbol method && NeverReturns(method));
        if (end == 0) {
            return true;
        }

        var flow = model.AnalyzeControlFlow(statements[0], end > 0 ? statements[end - 1] : statements.Last());
        return flow is { Succeeded: true, ExitPoints.IsEmpty: true } && (end > 0 || !flow.EndPointIsReachable);
    }

    private static bool NeverReturns(IMethodSymbol method) =>
        method.GetAttributes().Any(static attribute => attribute.AttributeClass?.Name == "DoesNotReturnAttribute");
}
