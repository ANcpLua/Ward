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

        foreach (var section in statement.Cases) {
            foreach (var clause in section.Clauses) {
                if (union.IsCatchAll(clause)) {
                    return;
                }
            }
        }

        // A label that takes only some values of a case, or asks a guard first, shows that the case was thought of.
        List<string>? forgotten = null;
        foreach (var @case in union.Leaves) {
            if (!IsNamedByAnyLabel(statement, union, @case)) {
                (forgotten ??= []).Add(UnionCases.Spell(@case, statement));
            }
        }

        if (forgotten is not null) {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD7002, syntax.SwitchKeyword.GetLocation(), union.Name, string.Join(", ", forgotten)));
        }
    }

    private static bool IsNamedByAnyLabel(ISwitchOperation statement, UnionCases union, ITypeSymbol @case) {
        foreach (var section in statement.Cases) {
            foreach (var clause in section.Clauses) {
                if (clause is IPatternCaseClauseOperation label && union.Names(label, @case)) {
                    return true;
                }
            }
        }

        return false;
    }
}
