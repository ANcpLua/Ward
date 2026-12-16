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

        // a.Equals(b)
        if (!method.IsStatic && invocation.Arguments.Length == 1 && invocation.Instance is not null) {
            if (!symbols.IsReferenceEqualityMethod(method)) {
                return;
            }

            AnalyzePair(context, symbols, invocation.Syntax.GetLocation(), "Equals", invocation.Instance, invocation.Arguments[0].Value);
            return;
        }

        if (invocation.Arguments.Length != 2) {
            return;
        }

        // object.Equals(a, b)
        if (method.IsStatic && method.ContainingType.SpecialType == SpecialType.System_Object) {
            AnalyzePair(context, symbols, invocation.Syntax.GetLocation(), "object.Equals", invocation.Arguments[0].Value, invocation.Arguments[1].Value);
            return;
        }

        // EqualityComparer<T>.Default.Equals(a, b)
        if (!method.IsStatic && symbols.IsDefaultEqualityComparer(invocation.Instance)) {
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
        if (!TryUnwrapNonNullOrDefault(symbols, leftOperand, out var left) ||
            !TryUnwrapNonNullOrDefault(symbols, rightOperand, out var right)) {
            return;
        }

        if (!TryMatchComparison(context.Compilation, symbols, left.Type, right.Type, out var kind, out var displayType)) {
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

    private static bool TryMatchComparison(
        Compilation compilation,
        ImmutableCollections symbols,
        ITypeSymbol? leftType,
        ITypeSymbol? rightType,
        out ImmutableCollectionKind kind,
        out INamedTypeSymbol displayType) {
        var leftMatched = symbols.TryClassify(leftType, out var leftKind, out var leftNamed);
        var rightMatched = symbols.TryClassify(rightType, out var rightKind, out var rightNamed);

        if (!leftMatched && !rightMatched) {
            kind = default;
            displayType = null!;
            return false;
        }

        // Never suggest order-dependent SequenceEqual when either side is an unordered Dictionary or Set.
        if (leftMatched && rightMatched) {
            if (leftKind == ImmutableCollectionKind.Dictionary || rightKind == ImmutableCollectionKind.Dictionary) {
                if (leftKind != ImmutableCollectionKind.Dictionary || rightKind != ImmutableCollectionKind.Dictionary ||
                    !symbols.IsCompatibleOther(compilation, ImmutableCollectionKind.Dictionary, leftNamed, rightType)) {
                    kind = default;
                    displayType = null!;
                    return false;
                }

                kind = ImmutableCollectionKind.Dictionary;
                displayType = leftNamed;
                return true;
            }

            if (leftKind == ImmutableCollectionKind.Set && symbols.IsCompatibleOther(compilation, ImmutableCollectionKind.Set, leftNamed, rightType)) {
                kind = ImmutableCollectionKind.Set;
                displayType = leftNamed;
                return true;
            }

            if (rightKind == ImmutableCollectionKind.Set && symbols.IsCompatibleOther(compilation, ImmutableCollectionKind.Set, rightNamed, leftType)) {
                kind = ImmutableCollectionKind.Set;
                displayType = rightNamed;
                return true;
            }

            if (leftKind == ImmutableCollectionKind.Set || rightKind == ImmutableCollectionKind.Set) {
                kind = default;
                displayType = null!;
                return false;
            }

            if (symbols.IsCompatibleOther(compilation, leftKind, leftNamed, rightType)) {
                kind = leftKind == ImmutableCollectionKind.ImmutableArray &&
                       rightKind == ImmutableCollectionKind.ImmutableArray &&
                       SymbolEqualityComparer.Default.Equals(leftNamed.TypeArguments[0], rightNamed.TypeArguments[0])
                    ? ImmutableCollectionKind.ImmutableArray
                    : ImmutableCollectionKind.Sequence;
                displayType = leftNamed;
                return true;
            }

            if (symbols.IsCompatibleOther(compilation, rightKind, rightNamed, leftType)) {
                kind = ImmutableCollectionKind.Sequence;
                displayType = rightNamed;
                return true;
            }

            kind = default;
            displayType = null!;
            return false;
        }

        var primaryKind = leftMatched ? leftKind : rightKind;
        var primaryType = leftMatched ? leftNamed : rightNamed;
        var otherType = leftMatched ? rightType : leftType;

        if (!symbols.IsCompatibleOther(compilation, primaryKind, primaryType, otherType)) {
            kind = default;
            displayType = null!;
            return false;
        }

        kind = primaryKind == ImmutableCollectionKind.ImmutableArray
            ? ImmutableCollectionKind.Sequence
            : primaryKind;
        displayType = primaryType;
        return true;
    }

    private static bool TryUnwrapNonNullOrDefault(ImmutableCollections symbols, IOperation operation, out IOperation unwrapped) {
        if (IsNullOrDefaultValue(symbols, operation)) {
            unwrapped = operation;
            return false;
        }

        unwrapped = operation;
        while (true) {
            if (unwrapped is IConversionOperation { IsImplicit: true, Conversion.IsUserDefined: false } conversion) {
                unwrapped = conversion.Operand;
            } else if (unwrapped is IConversionOperation { Conversion.IsUserDefined: false } interfaceCast &&
                       symbols.IsEquatableOfImmutableArray(interfaceCast.Type)) {
                unwrapped = interfaceCast.Operand;
            } else if (unwrapped is IParenthesizedOperation parenthesized) {
                unwrapped = parenthesized.Operand;
            } else {
                return true;
            }
        }
    }

    private static bool IsNullOrDefaultValue(ImmutableCollections symbols, IOperation operation) {
        var current = operation;
        while (true) {
            if (current.ConstantValue is { HasValue: true, Value: null } || current is IDefaultValueOperation) {
                return true;
            }

            // `new ImmutableArray<T>()` produces default(ImmutableArray<T>), checking IsDefault.
            if (current is IObjectCreationOperation { Arguments.IsEmpty: true, Initializer: null } created &&
                symbols.IsImmutableArray(created.Type)) {
                return true;
            }

            if (current is IParenthesizedOperation parenthesized) {
                current = parenthesized.Operand;
            } else if (current is IConversionOperation { Conversion.IsUserDefined: false } conversion) {
                current = conversion.Operand;
            } else {
                return false;
            }
        }
    }
}
