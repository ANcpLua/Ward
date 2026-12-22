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
        if (UnionCases.Of(expression.Value.Type, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

        var before = new List<IPatternOperation>();
        // A guarded arm leaves the compiler asking for one that takes the rest.
        foreach (var arm in expression.Arms.Where(static arm => arm.Guard is null)) {
            if (union.TakesNewCase(arm.Pattern) is Takes.Always && !Throws(arm.Value)) {
                Report(context, union, expression.Value, arm.Pattern, before, arm.Pattern.Syntax.GetLocation());
            }

            before.Add(arm.Pattern);
        }
    }

    private static void AnalyzeStatement(OperationAnalysisContext context) {
        var statement = (ISwitchOperation)context.Operation;
        if (UnionCases.Of(statement.Value.Type, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

        foreach (var section in statement.Cases.Where(static section => !section.Body.Any(Throws))) {
            foreach (var clause in section.Clauses.Where(union.IsCatchAll)) {
                List<IPatternOperation> others = [
                    .. statement.Cases.SelectMany(static other => other.Clauses).OfType<IPatternCaseClauseOperation>()
                        .Where(other => other.Guard is null && other != clause).Select(static other => other.Pattern),
                ];
                var pattern = (clause as IPatternCaseClauseOperation)?.Pattern;
                var location = pattern?.Syntax.GetLocation() ?? ((DefaultSwitchLabelSyntax)clause.Syntax).Keyword.GetLocation();
                Report(context, union, statement.Value, pattern, others, location);
            }
        }
    }

    /// <summary>The message holds the pattern to write, so the fix needs no second look at the union.</summary>
    private static void Report(OperationAnalysisContext context, UnionCases union, IOperation value,
        IPatternOperation? catchAll, List<IPatternOperation> others, Location location) {
        var rest = union.Leaves
            .Where(@case => (catchAll is null || union.TakesCase(catchAll, @case) is not Takes.Never) &&
                            others.TrueForAll(other => union.TakesCase(other, @case) is not Takes.Always))
            .Select(@case => UnionCases.Spell(@case, value)).ToList();
        if (MayBeNull(value) && (catchAll is null || union.TakesNull(catchAll) is not Takes.Never) &&
            others.TrueForAll(other => union.TakesNull(other) is not Takes.Always)) {
            rest.Add("null");
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7001, location, union.Name, rest.Count > 0
            ? $"write what it stands for: {string.Join(" or ", rest)}"
            : "each case is named already, so delete it"));
    }

    private static bool MayBeNull(IOperation value) =>
        value.Type is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } ||
        value.SemanticModel!.GetTypeInfo(value.Syntax).Nullability.FlowState is NullableFlowState.MaybeNull;

    // An arm that throws lets no new case pass unnoticed.
    private static bool Throws(IOperation body) => body switch {
        IThrowOperation => true,
        IConversionOperation conversion => Throws(conversion.Operand),
        IBlockOperation block => block.Operations.Any(Throws),
        _ => false,
    };
}
