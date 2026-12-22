namespace Ward.Rules;

/// <summary>A switch statement over a union or closed class with a case that no label ever takes.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7002ForgottenUnionCaseAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (!SyntaxFacts.IsTestAssembly(start.Compilation)) {
                start.RegisterOperationAction(Analyze, OperationKind.Switch);
            }
        });

    private static void Analyze(OperationAnalysisContext context) {
        var statement = (ISwitchOperation)context.Operation;
        if (statement.Syntax is not SwitchStatementSyntax syntax ||
            UnionCases.Of(statement.Value, context.Compilation, context.CancellationToken) is not { } union) {
            return;
        }

        var clauses = statement.Cases.SelectMany(static section => section.Clauses).ToList();
        if (clauses.Exists(union.IsCatchAll)) {
            return;
        }

        // A label that takes only some values of a case, or asks a guard first, shows that the case was thought of.
        var forgotten = union.Leaves
            .Where(@case => clauses.OfType<IPatternCaseClauseOperation>().All(label => !union.Names(label, @case)))
            .Select(@case => UnionCases.Spell(@case, statement)).ToList();
        if (forgotten.Count > 0) {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD7002, syntax.SwitchKeyword.GetLocation(), union.Name, string.Join(", ", forgotten)));
        }
    }
}
