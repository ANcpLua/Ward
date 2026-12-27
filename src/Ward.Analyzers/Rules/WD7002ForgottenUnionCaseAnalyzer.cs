using Ward.Functional;

namespace Ward.Rules;

/// <summary>A switch statement over a union or closed class with a case that no unguarded label handles.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7002ForgottenUnionCaseAnalyzer : WardAnalyzer {
    private const string BehindCast =
        "; switch on the union value itself, because behind the cast the labels test the union and not the case it holds";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (!SyntaxFacts.IsTestAssembly(start.Compilation)) {
                var unions = new UnionModel(start.Compilation);
                start.RegisterOperationAction(ctx => Analyze(ctx, unions), OperationKind.Switch);
            }
        });

    private static void Analyze(OperationAnalysisContext context, UnionModel unions) {
        var statement = (ISwitchOperation)context.Operation;
        var cancellationToken = context.CancellationToken;
        if (statement.Syntax is not SwitchStatementSyntax syntax) {
            return;
        }

        // Handle `pet.Value` (object-typed read of a union's Value property) as well as direct union switches,
        // closed classes, upcast unions, and constrained generic type parameters.
        if (statement.Value is IPropertyReferenceOperation { Property: { Name: "Value", ContainingType.IsUnion: true } } read &&
            UnionCases.Of(read, context.Compilation, cancellationToken) is { } valueUnion) {
            AnalyzeValueRead(context, syntax, statement, valueUnion);
            return;
        }

        var switched = unions.GetUnionType(statement.Value.Type, cancellationToken);
        if ((switched ?? unions.GetUnionOfExpression(statement.Value, cancellationToken)) is not { } union) {
            return;
        }

        var behindCast = switched is null && !union.BySubtypes
                                          && unions.GetUnionOfUpcast(statement.Value, cancellationToken) is not null;
        var patterns = ImmutableArray.CreateBuilder<IPatternOperation>();
        foreach (var section in statement.Cases) {
            foreach (var clause in section.Clauses) {
                if (clause is IDefaultCaseClauseOperation) {
                    return;
                }

                if (clause is not IPatternCaseClauseOperation label || label.Guard is not null) {
                    continue;
                }

                if (unions.CatchesSwitchedValue(statement.Value, label.Pattern, cancellationToken)) {
                    return;
                }

                patterns.Add(label.Pattern);
            }
        }

        var patternList = patterns.ToImmutable();
        List<string>? missing = null;
        foreach (var @case in unions.GetCases(union, cancellationToken).Leaves) {
            if (behindCast || !AnyCovers(unions, patternList, @case)) {
                (missing ??= []).Add(UnionCases.Spell(@case, statement));
            }
        }

        if (missing is not null) {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD7002,
                syntax.SwitchKeyword.GetLocation(),
                union.Type.Name,
                string.Join(", ", missing),
                behindCast ? BehindCast : ""));
        }
    }

    private static void AnalyzeValueRead(
        OperationAnalysisContext context, SwitchStatementSyntax syntax, ISwitchOperation statement, UnionCases union) {
        foreach (var section in statement.Cases) {
            foreach (var clause in section.Clauses) {
                if (union.IsCatchAll(clause)) {
                    return;
                }
            }
        }

        List<string>? missing = null;
        foreach (var @case in union.Leaves) {
            if (!AnyUnguardedCovers(statement, union, @case)) {
                (missing ??= []).Add(UnionCases.Spell(@case, statement));
            }
        }

        if (missing is not null) {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD7002,
                syntax.SwitchKeyword.GetLocation(),
                union.Name,
                string.Join(", ", missing),
                ""));
        }
    }

    private static bool AnyCovers(UnionModel unions, ImmutableArray<IPatternOperation> patterns, ITypeSymbol @case) {
        foreach (var pattern in patterns) {
            if (unions.CoversCase(pattern, @case)) {
                return true;
            }
        }

        return false;
    }

    private static bool AnyUnguardedCovers(ISwitchOperation statement, UnionCases union, ITypeSymbol @case) {
        foreach (var section in statement.Cases) {
            foreach (var clause in section.Clauses) {
                if (clause is IPatternCaseClauseOperation { Guard: null } label &&
                    union.TakesCase(label.Pattern, @case) is Takes.Always) {
                    return true;
                }
            }
        }

        return false;
    }
}
