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
            TargetUnion(value) is not { } union ||
            !UnionCases.IsDeclaredAsUnion(union, context.CancellationToken) ||
            HasNullCase(union) ||
            IsUnusedOutput(value)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7003, value.Syntax.GetLocation(), UnionCases.Spell(union, value)));
    }

    private static INamedTypeSymbol? TargetUnion(IOperation value) {
        if (value.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsUnion: true } direct) {
            return direct;
        }

        // `b ? new Cat() : default` targeting `Pet` binds `default` as `(Cat)null` and converts the conditional
        // to `Pet`, still producing an empty union (`Value == null`). Value-type branches (e.g. `int`) hold a real case.
        if (value is not IDefaultValueOperation || value.Type?.IsReferenceType != true) {
            return null;
        }

        INamedTypeSymbol? union = null;
        var current = value;
        while (current.Parent is { } parent) {
            if (parent is IParenthesizedOperation or ISwitchExpressionArmOperation) {
                current = parent;
            } else if (parent is IConditionalOperation conditional && (conditional.WhenTrue == current || conditional.WhenFalse == current)) {
                current = parent;
            } else if (parent is ISwitchExpressionOperation switchExpr && switchExpr.Value != current) {
                current = parent;
            } else if (parent is ICoalesceOperation coalesce && coalesce.WhenNull == current) {
                current = parent;
            } else if (parent is IConversionOperation conversion) {
                if (conversion.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }) {
                    return null;
                }

                if (conversion.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsUnion: true } converted) {
                    union = converted;
                } else if (union is not null || conversion.Type?.IsReferenceType != true) {
                    break;
                }

                current = parent;
            } else {
                break;
            }
        }

        return union;
    }

    // `union Reading(double, string?)` or `union Reading(double, int?)`: null is one of its cases, and the compiler asks each switch for it.
    // Note: Roslyn's `UnionCaseTypes` drops `NullableAnnotation` on reference cases like `string?`, whereas the compiler-generated
    // 1-parameter case constructors preserve it; filtering out user-written constructors prevents extra ctors from masking empty unions.
    private static bool HasNullCase(INamedTypeSymbol union) {
        foreach (var constructor in union.InstanceConstructors) {
            if (constructor.Parameters.Length == 1 &&
                (constructor.IsImplicitlyDeclared || UnionCases.HasCompilerGeneratedAttribute(constructor)) &&
                (constructor.Parameters[0].NullableAnnotation is NullableAnnotation.Annotated ||
                 constructor.Parameters[0].Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)) {
                return true;
            }
        }

        return false;
    }

    // `value = default; return false;` in a Try method: the caller is told not to read it.
    private static bool IsUnusedOutput(IOperation value) {
        var current = value;
        List<int>? tuplePath = null;
        while (current.Parent is { } parent) {
            if (parent is IConversionOperation or ISwitchExpressionArmOperation) {
                current = parent;
            } else if (parent is IConditionalOperation conditional && (conditional.WhenTrue == current || conditional.WhenFalse == current)) {
                current = parent;
            } else if (parent is ISwitchExpressionOperation switchExpr && switchExpr.Value != current) {
                current = parent;
            } else if (parent is ITupleOperation tuple) {
                var index = -1;
                for (var i = 0; i < tuple.Elements.Length; i++) {
                    if (tuple.Elements[i] == current) {
                        index = i;
                        break;
                    }
                }

                if (index < 0) {
                    return false;
                }

                (tuplePath ??= []).Add(index);
                current = tuple;
            } else {
                break;
            }
        }

        if (tuplePath is null) {
            return current.Parent is ISimpleAssignmentOperation assignment &&
                   assignment.Value == current &&
                   assignment.Target is IParameterReferenceOperation { Parameter.RefKind: RefKind.Out };
        }

        if (current.Parent is not IDeconstructionAssignmentOperation deconstruct || deconstruct.Value != current) {
            return false;
        }

        var target = deconstruct.Target;
        for (var i = tuplePath.Count - 1; i >= 0; i--) {
            var index = tuplePath[i];
            if (target is not ITupleOperation targetTuple || index >= targetTuple.Elements.Length) {
                return false;
            }

            target = targetTuple.Elements[index];
        }

        return target is IParameterReferenceOperation { Parameter.RefKind: RefKind.Out };
    }
}
