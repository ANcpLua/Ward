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

        if (IsNullOrDefault(binary.LeftOperand) || IsNullOrDefault(binary.RightOperand)) {
            return;
        }

        var left = Unwrap(binary.LeftOperand);
        var right = Unwrap(binary.RightOperand);
        if (!TryMatchComparison(symbols, left.Type, right.Type, out var kind, out var displayType)) {
            return;
        }

        var op = binary.OperatorKind == BinaryOperatorKind.Equals ? "==" : "!=";
        Report(context, binary.Syntax.GetLocation(), op, displayType, kind);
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
            if (IsNullOrDefault(invocation.Instance) || IsNullOrDefault(invocation.Arguments[0].Value)) {
                return;
            }

            var left = Unwrap(invocation.Instance);
            var right = Unwrap(invocation.Arguments[0].Value);
            if (!TryMatchComparison(symbols, left.Type, right.Type, out var kind, out var displayType)) {
                return;
            }

            Report(context, invocation.Syntax.GetLocation(), "Equals", displayType, kind);
            return;
        }

        if (invocation.Arguments.Length != 2) {
            return;
        }

        // object.Equals(a, b)
        if (method.IsStatic && method.ContainingType.SpecialType == SpecialType.System_Object) {
            if (IsNullOrDefault(invocation.Arguments[0].Value) || IsNullOrDefault(invocation.Arguments[1].Value)) {
                return;
            }

            var left = Unwrap(invocation.Arguments[0].Value);
            var right = Unwrap(invocation.Arguments[1].Value);
            if (!TryMatchComparison(symbols, left.Type, right.Type, out var kind, out var displayType)) {
                return;
            }

            Report(context, invocation.Syntax.GetLocation(), "object.Equals", displayType, kind);
            return;
        }

        // EqualityComparer<T>.Default.Equals(a, b)
        if (!method.IsStatic &&
            symbols.EqualityComparerOfT is not null &&
            invocation.Instance is IPropertyReferenceOperation { Property.Name: "Default", Member.ContainingType: INamedTypeSymbol comparerType } &&
            SymbolEqualityComparer.Default.Equals(comparerType.OriginalDefinition, symbols.EqualityComparerOfT)) {
            if (IsNullOrDefault(invocation.Arguments[0].Value) || IsNullOrDefault(invocation.Arguments[1].Value)) {
                return;
            }

            var left = Unwrap(invocation.Arguments[0].Value);
            var right = Unwrap(invocation.Arguments[1].Value);
            if (!TryMatchComparison(symbols, left.Type, right.Type, out var kind, out var displayType)) {
                return;
            }

            Report(context, invocation.Syntax.GetLocation(), "EqualityComparer.Default.Equals", displayType, kind);
        }
    }

    private static bool TryMatchComparison(
        ImmutableCollections symbols,
        ITypeSymbol? leftType,
        ITypeSymbol? rightType,
        out ImmutableCollectionKind kind,
        out ITypeSymbol displayType) {
        var leftKind = symbols.Classify(leftType);
        var rightKind = symbols.Classify(rightType);

        if (leftKind != ImmutableCollectionKind.None &&
            ImmutableCollections.UnwrapNullable(leftType) is INamedTypeSymbol leftNamed &&
            symbols.IsCompatibleOther(leftKind, leftNamed, rightType)) {
            kind = leftKind == ImmutableCollectionKind.ImmutableArray && rightKind != ImmutableCollectionKind.ImmutableArray
                ? ImmutableCollectionKind.Sequence
                : leftKind;
            displayType = leftNamed;
            return true;
        }

        if (rightKind != ImmutableCollectionKind.None &&
            ImmutableCollections.UnwrapNullable(rightType) is INamedTypeSymbol rightNamed &&
            symbols.IsCompatibleOther(rightKind, rightNamed, leftType)) {
            kind = rightKind == ImmutableCollectionKind.ImmutableArray && leftKind != ImmutableCollectionKind.ImmutableArray
                ? ImmutableCollectionKind.Sequence
                : rightKind;
            displayType = rightNamed;
            return true;
        }

        kind = ImmutableCollectionKind.None;
        displayType = null!;
        return false;
    }

    private static void Report(OperationAnalysisContext context, Location location, string operationName, ITypeSymbol displayType, ImmutableCollectionKind kind) =>
        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD6001,
            location,
            operationName,
            displayType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            ImmutableCollections.ComparisonFix(kind)));

    private static IOperation Unwrap(IOperation operation) {
        while (true) {
            if (operation is IConversionOperation { IsImplicit: true } conversion) {
                operation = conversion.Operand;
            } else if (operation is IParenthesizedOperation parenthesized) {
                operation = parenthesized.Operand;
            } else {
                return operation;
            }
        }
    }

    private static bool IsNullOrDefault(IOperation operation) {
        if (operation.ConstantValue is { HasValue: true, Value: null }) {
            return true;
        }

        var unwrapped = Unwrap(operation);
        if (unwrapped is IDefaultValueOperation) {
            return true;
        }

        if (unwrapped.ConstantValue is { HasValue: true, Value: null }) {
            return true;
        }

        // `new ImmutableArray<T>()` produces default(ImmutableArray<T>), checking IsDefault.
        return unwrapped is IObjectCreationOperation { Arguments.IsEmpty: true, Initializer: null, Type.IsValueType: true };
    }
}
