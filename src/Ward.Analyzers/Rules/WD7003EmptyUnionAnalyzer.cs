namespace Ward.Rules;

/// <summary>A union made without a case, which a switch that names every case throws on.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7003EmptyUnionAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7003];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            // A test makes the empty union to pin what it does: all 16 findings in nami, ErrorOrX and RefTrace on
            // 2026-12-22 were of that kind.
            if (!SyntaxFacts.IsTestAssembly(start.Compilation)) {
                start.RegisterOperationAction(Analyze, OperationKind.DefaultValue, OperationKind.ObjectCreation);
            }
        });

    private static void Analyze(OperationAnalysisContext context) {
        var value = context.Operation;
        if (value.IsImplicit ||
            value is IObjectCreationOperation and not
                { Constructor: { IsImplicitlyDeclared: true, Parameters.Length: 0 }, Initializer: null or { Initializers.IsEmpty: true } } ||
            value.Type is not INamedTypeSymbol { TypeKind: TypeKind.Struct, IsUnion: true } union ||
            !UnionCases.IsDeclaredAsUnion(union, context.CancellationToken) ||
            HasNullCase(union) ||
            IsUnusedOutput(value)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7003, value.Syntax.GetLocation(), UnionCases.Spell(union, value)));
    }

    // `union Reading(double, string?)` or `union Reading(double, int?)`: null is one of its cases, and the compiler asks each switch for it.
    private static bool HasNullCase(INamedTypeSymbol union) => union.InstanceConstructors.Any(static constructor =>
        constructor.Parameters.Length == 1 &&
        (constructor.Parameters[0].NullableAnnotation is NullableAnnotation.Annotated ||
         constructor.Parameters[0].Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T));

    // `value = default; return false;` in a Try method: the caller is told not to read it.
    private static bool IsUnusedOutput(IOperation value) {
        var current = value;
        while (current.Parent is { } parent) {
            if (parent is IConversionOperation or ISwitchExpressionArmOperation) {
                current = parent;
            } else if (parent is IConditionalOperation conditional && (conditional.WhenTrue == current || conditional.WhenFalse == current)) {
                current = parent;
            } else if (parent is ISwitchExpressionOperation switchExpr && switchExpr.Value != current) {
                current = parent;
            } else {
                break;
            }
        }

        return current.Parent is ISimpleAssignmentOperation assignment &&
               assignment.Value == current &&
               assignment.Target is IParameterReferenceOperation { Parameter.RefKind: RefKind.Out };
    }
}
