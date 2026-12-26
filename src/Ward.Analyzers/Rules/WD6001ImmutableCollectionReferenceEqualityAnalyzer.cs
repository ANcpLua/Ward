namespace Ward.Rules;

/// <summary>Direct equality comparison on a System.Collections.Immutable collection compares references, not elements.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD6001ImmutableCollectionReferenceEqualityAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD6001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static compilationContext => {
            if (ImmutableCollections.TryCreate(compilationContext.Compilation) is not { } symbols) {
                return;
            }

            compilationContext.RegisterOperationAction(
                operationContext => AnalyzeBinary(operationContext, symbols),
                OperationKind.BinaryOperator);
            compilationContext.RegisterOperationAction(
                operationContext => AnalyzeInvocation(operationContext, symbols),
                OperationKind.Invocation);
        });

    private static void AnalyzeBinary(OperationAnalysisContext context, ImmutableCollections symbols) {
        var binary = (IBinaryOperation)context.Operation;
        if (binary.IsImplicit || binary.OperatorKind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals)) {
            return;
        }

        // Only built-in reference equality (OperatorMethod is null) and ImmutableArray<T>'s own operators compare
        // references; a user-defined operator == on a wrapper type such as EquatableArray<T> defines value equality.
        if (binary.OperatorMethod is { } opMethod && !symbols.IsImmutableArray(opMethod.ContainingType)) {
            return;
        }

        var op = binary.OperatorKind == BinaryOperatorKind.Equals ? "==" : "!=";
        AnalyzePair(context, symbols, binary.Syntax.GetLocation(), op, binary.LeftOperand, binary.RightOperand);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, ImmutableCollections symbols) {
        var invocation = (IInvocationOperation)context.Operation;
        if (invocation.IsImplicit) {
            return;
        }

        var method = invocation.TargetMethod;
        if (method.ReturnType.SpecialType != SpecialType.System_Boolean ||
            !string.Equals(method.Name, WellKnownMemberNames.ObjectEquals, StringComparison.Ordinal)) {
            return;
        }

        if (!method.IsStatic && invocation.Arguments.Length == 1 && invocation.Instance is not null) {
            if (symbols.IsReferenceEqualityMethod(method) &&
                (!symbols.IsEquatableOfImmutableArray(method.ContainingType) ||
                 (TryUnwrapValue(context.Compilation, symbols, invocation.Instance, out var unwrappedInstance) &&
                  symbols.IsImmutableArray(unwrappedInstance.Type)))) {
                AnalyzePair(context, symbols, invocation.Syntax.GetLocation(), "Equals", invocation.Instance, invocation.Arguments[0].Value);
            }

            return;
        }

        if (invocation.Arguments.Length != 2) {
            return;
        }

        if (method.IsStatic && method.ContainingType.SpecialType == SpecialType.System_Object) {
            AnalyzePair(context, symbols, invocation.Syntax.GetLocation(), "object.Equals", invocation.Arguments[0].Value, invocation.Arguments[1].Value);
        } else if (!method.IsStatic && symbols.IsDefaultEqualityComparer(invocation.Instance)) {
            AnalyzePair(context, symbols, invocation.Syntax.GetLocation(), "EqualityComparer<T>.Default.Equals", invocation.Arguments[0].Value, invocation.Arguments[1].Value);
        }
    }

    private static void AnalyzePair(
        OperationAnalysisContext context,
        ImmutableCollections symbols,
        Location location,
        string operationName,
        IOperation leftOperand,
        IOperation rightOperand) {
        if (!TryUnwrapValue(context.Compilation, symbols, leftOperand, out var left) ||
            !TryUnwrapValue(context.Compilation, symbols, rightOperand, out var right) ||
            MatchComparison(context.Compilation, symbols, left.Type, right.Type) is not var (kind, displayType)) {
            return;
        }

        var nullableArray =
            (ImmutableCollections.IsNullableValueType(left.Type) && symbols.IsImmutableArray(left.Type)) ||
            (ImmutableCollections.IsNullableValueType(right.Type) && symbols.IsImmutableArray(right.Type));
        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD6001,
            location,
            operationName,
            displayType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            ImmutableCollections.ComparisonFix(kind, nullableArray)));
    }

    private static (ImmutableCollectionKind Kind, INamedTypeSymbol DisplayType)? MatchComparison(
        Compilation compilation,
        ImmutableCollections symbols,
        ITypeSymbol? leftType,
        ITypeSymbol? rightType) {
        var leftMatched = symbols.TryClassify(leftType, out var leftKind, out var leftNamed);
        var rightMatched = symbols.TryClassify(rightType, out var rightKind, out var rightNamed);

        if (!leftMatched && !rightMatched) {
            return null;
        }

        // Never suggest order-dependent SequenceEqual when either side is an unordered Dictionary or Set.
        if (leftMatched && rightMatched) {
            if (leftKind == ImmutableCollectionKind.Dictionary || rightKind == ImmutableCollectionKind.Dictionary) {
                return leftKind == ImmutableCollectionKind.Dictionary &&
                       rightKind == ImmutableCollectionKind.Dictionary &&
                       symbols.IsCompatibleOther(compilation, ImmutableCollectionKind.Dictionary, leftNamed, rightType)
                    ? (ImmutableCollectionKind.Dictionary, leftNamed)
                    : null;
            }

            if (leftKind == ImmutableCollectionKind.Set || rightKind == ImmutableCollectionKind.Set) {
                if (leftKind == ImmutableCollectionKind.Set && symbols.IsCompatibleOther(compilation, ImmutableCollectionKind.Set, leftNamed, rightType)) {
                    return (ImmutableCollectionKind.Set, leftNamed);
                }

                if (rightKind == ImmutableCollectionKind.Set && symbols.IsCompatibleOther(compilation, ImmutableCollectionKind.Set, rightNamed, leftType)) {
                    return (ImmutableCollectionKind.Set, rightNamed);
                }

                return null;
            }

            if (symbols.IsCompatibleOther(compilation, leftKind, leftNamed, rightType)) {
                var effectiveKind = leftKind == ImmutableCollectionKind.ImmutableArray &&
                                    rightKind == ImmutableCollectionKind.ImmutableArray &&
                                    SymbolEqualityComparer.Default.Equals(leftNamed.TypeArguments[0], rightNamed.TypeArguments[0])
                    ? ImmutableCollectionKind.ImmutableArray
                    : ImmutableCollectionKind.Sequence;
                return (effectiveKind, leftNamed);
            }

            return symbols.IsCompatibleOther(compilation, rightKind, rightNamed, leftType)
                ? (ImmutableCollectionKind.Sequence, rightNamed)
                : null;
        }

        var (primaryKind, primaryType, otherType) = leftMatched
            ? (leftKind, leftNamed, rightType)
            : (rightKind, rightNamed, leftType);

        if (!symbols.IsCompatibleOther(compilation, primaryKind, primaryType, otherType)) {
            return null;
        }

        return (primaryKind == ImmutableCollectionKind.ImmutableArray ? ImmutableCollectionKind.Sequence : primaryKind, primaryType);
    }

    private static bool TryUnwrapValue(Compilation compilation, ImmutableCollections symbols, IOperation operation, out IOperation unwrapped) {
        if (IsNullOrDefaultValue(symbols, operation)) {
            unwrapped = operation;
            return false;
        }

        // Unwrap built-in upcasts and boxing (both implicit and explicit, e.g. `(object)list`, `(ValueType)arr`,
        // `(IEquatable<ImmutableArray<T>>)arr`), while keeping user-defined conversions (EquatableArray<T>) and
        // narrowing downcasts/as-casts (`(ImmutableList<int>)obj`, `obj as ImmutableList<int>`) intact.
        unwrapped = operation;
        while (unwrapped is IConversionOperation { Conversion.IsUserDefined: false, IsTryCast: false } conversion &&
               (conversion.IsImplicit ||
                (conversion.Operand.Type is { } source &&
                 conversion.Type is { } target &&
                 compilation.ClassifyCommonConversion(source, target).IsImplicit))) {
            unwrapped = conversion.Operand;
        }

        return true;
    }

    private static bool IsNullOrDefaultValue(ImmutableCollections symbols, IOperation operation) {
        var current = operation;
        while (true) {
            if (current.ConstantValue is { HasValue: true, Value: null } || current is IDefaultValueOperation) {
                return true;
            }

            // `new ImmutableArray<T>()` and `new ImmutableArray<T>() { }` produce default(ImmutableArray<T>), checking IsDefault.
            if (current is IObjectCreationOperation { Arguments.IsEmpty: true, Initializer: null or { Initializers.IsEmpty: true } } created &&
                symbols.IsImmutableArray(created.Type)) {
                return true;
            }

            if (current is IConversionOperation { Conversion.IsUserDefined: false } conversion) {
                current = conversion.Operand;
            } else {
                return false;
            }
        }
    }
}
