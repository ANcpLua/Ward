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

        var op = binary.OperatorKind == BinaryOperatorKind.Equals ? "==" : "!=";
        AnalyzePair(context, symbols, binary.Syntax.GetLocation(), op, binary.LeftOperand, binary.RightOperand);
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, ImmutableCollections symbols) {
        var invocation = (IInvocationOperation)context.Operation;
        if (invocation.IsImplicit) {
            return;
        }

        var method = invocation.TargetMethod;
        if (!string.Equals(method.Name, WellKnownMemberNames.ObjectEquals, StringComparison.Ordinal)) {
            return;
        }

        // a.Equals(b)
        if (!method.IsStatic && invocation.Arguments.Length == 1 && invocation.Instance is not null) {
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
        if (!TryUnwrapNonNullOrDefault(leftOperand, out var left) || !TryUnwrapNonNullOrDefault(rightOperand, out var right)) {
            return;
        }

        if (!TryMatchComparison(symbols, left.Type, right.Type, out var kind, out var displayType)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD6001,
            location,
            operationName,
            displayType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            ImmutableCollections.ComparisonFix(kind)));
    }

    private static bool TryMatchComparison(
        ImmutableCollections symbols,
        ITypeSymbol? leftType,
        ITypeSymbol? rightType,
        out ImmutableCollectionKind kind,
        out INamedTypeSymbol displayType) {
        var leftMatched = symbols.TryClassify(leftType, out var leftKind, out var leftNamed);
        var rightMatched = symbols.TryClassify(rightType, out var rightKind, out var rightNamed);

        if (leftMatched && TryMatchSide(symbols, leftKind, leftNamed, rightMatched, rightKind, rightType, out kind, out displayType)) {
            return true;
        }

        if (rightMatched && TryMatchSide(symbols, rightKind, rightNamed, leftMatched, leftKind, leftType, out kind, out displayType)) {
            return true;
        }

        kind = default;
        displayType = null!;
        return false;
    }

    private static bool TryMatchSide(
        ImmutableCollections symbols,
        ImmutableCollectionKind primaryKind,
        INamedTypeSymbol primaryType,
        bool otherIsImmutable,
        ImmutableCollectionKind otherKind,
        ITypeSymbol? otherType,
        out ImmutableCollectionKind kind,
        out INamedTypeSymbol displayType) {
        if (!symbols.IsCompatibleOther(primaryKind, primaryType, otherType)) {
            kind = default;
            displayType = null!;
            return false;
        }

        kind = primaryKind == ImmutableCollectionKind.ImmutableArray && (!otherIsImmutable || otherKind != ImmutableCollectionKind.ImmutableArray)
            ? ImmutableCollectionKind.Sequence
            : primaryKind;
        displayType = primaryType;
        return true;
    }

    private static bool TryUnwrapNonNullOrDefault(IOperation operation, out IOperation unwrapped) {
        unwrapped = operation;
        while (true) {
            if (unwrapped is IConversionOperation { IsImplicit: true } conversion) {
                unwrapped = conversion.Operand;
            } else if (unwrapped is IParenthesizedOperation parenthesized) {
                unwrapped = parenthesized.Operand;
            } else {
                break;
            }
        }

        if (unwrapped is IDefaultValueOperation || unwrapped.ConstantValue is { HasValue: true, Value: null }) {
            return false;
        }

        // `new ImmutableArray<T>()` produces default(ImmutableArray<T>), checking IsDefault.
        return unwrapped is not IObjectCreationOperation { Arguments.IsEmpty: true, Initializer: null, Type.IsValueType: true };
    }
}
