namespace Ward.Rules;

/// <summary>A result value used as a statement, so its failure is dropped. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1101DiscardedResultAnalyzer : WardAnalyzer {
    private static readonly ImmutableHashSet<string> s_resultNames = ImmutableHashSet.Create(
        StringComparer.Ordinal, "ErrorOr", "Result", "Either", "Option", "Maybe", "OneOf", "Fin", "Validation", "Outcome");

    // A name alone would match unrelated types (System.CommandLine has Option<T>); a result type
    // also has a member that reads its outcome.
    private static readonly ImmutableHashSet<string> s_outcomeMembers = ImmutableHashSet.Create(
        StringComparer.Ordinal, "IsError", "IsFailure", "IsFailed", "IsSuccess", "IsSuccessful", "IsOk", "IsSome", "IsNone",
        "IsLeft", "IsRight", "IsValid", "IsT0", "Match", "Switch", "Errors", "Error");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1101];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var taskOfT = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
            var valueTaskOfT = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
            start.RegisterOperationAction(ctx => Analyze(ctx, taskOfT, valueTaskOfT), OperationKind.ExpressionStatement);
        });

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol? taskOfT, INamedTypeSymbol? valueTaskOfT) {
        // A lambda's expression body is an implicit statement: `() => r.Then(null!)` in a throw
        // assertion drops the value on purpose (ErrorOrX tests, 12 findings on 2026-12-11).
        // An expression-bodied void method (`void Run() => orders.Cancel(id);`) is also implicit, and must still report.
        if (context.Operation.IsImplicit && IsInsideLambdaBody(context.Operation)) {
            return;
        }

        var value = SyntaxFacts.UnwrapOperation(((IExpressionStatementOperation)context.Operation).Operation);
        ITypeSymbol? type;
        if (value is IAwaitOperation awaited) {
            type = awaited.Type;
            value = SyntaxFacts.UnwrapOperation(awaited.Operation);
            if (value is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } taskExpr } &&
                IsGenericTask(taskExpr.Type, taskOfT, valueTaskOfT)) {
                value = SyntaxFacts.UnwrapOperation(taskExpr);
            }
        } else {
            type = value?.Type;
        }

        if (value is IConditionalAccessOperation conditional) {
            value = SyntaxFacts.UnwrapOperation(conditional.WhenNotNull);
        }

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } nullable) {
            type = nullable.TypeArguments[0];
        }

        if (value is not IInvocationOperation invocation || type is not INamedTypeSymbol named || !IsResult(named) || IsTap(invocation, named, taskOfT, valueTaskOfT)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD1101,
            context.Operation.Syntax.GetLocation(),
            named.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            invocation.TargetMethod.Name));
    }

    // `result.ThenDo(...)`, `result.Tap(...)`: the call runs an effect and hands back the value it was
    // called on, which the caller still holds, so nothing is lost.
    private static bool IsTap(IInvocationOperation invocation, INamedTypeSymbol type, INamedTypeSymbol? taskOfT, INamedTypeSymbol? valueTaskOfT) {
        var name = invocation.TargetMethod.Name;
        if (!(name.EndsWith("Do", StringComparison.Ordinal) || name.EndsWith("DoAsync", StringComparison.Ordinal) ||
              name.StartsWith("Tap", StringComparison.Ordinal) || name.StartsWith("Inspect", StringComparison.Ordinal))) {
            return false;
        }

        var receiver = SyntaxFacts.UnwrapOperation(
            invocation.Instance ?? (invocation.TargetMethod.IsExtensionMethod && invocation.Arguments.Length > 0 ? invocation.Arguments[0].Value : null));
        if (receiver?.Type is not INamedTypeSymbol receiverType) {
            return false;
        }

        if (receiverType is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } &&
            receiverType.TypeArguments[0] is INamedTypeSymbol unwrapped) {
            receiverType = unwrapped;
        }

        if (SymbolEqualityComparer.Default.Equals(receiverType, type)) {
            return true;
        }

        return IsGenericTask(receiverType, taskOfT, valueTaskOfT) &&
               SymbolEqualityComparer.Default.Equals(receiverType.TypeArguments[0], type);
    }

    private static bool IsInsideLambdaBody(IOperation operation) {
        for (var current = operation.Parent; current is not null; current = current.Parent) {
            if (current is IAnonymousFunctionOperation) {
                return true;
            }

            if (current is IMethodBodyBaseOperation or ILocalFunctionOperation) {
                return false;
            }
        }

        return false;
    }

    private static bool IsGenericTask(ITypeSymbol? type, INamedTypeSymbol? taskOfT, INamedTypeSymbol? valueTaskOfT) =>
        type is INamedTypeSymbol { TypeArguments.Length: 1 } named &&
        ((taskOfT is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, taskOfT)) ||
         (valueTaskOfT is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, valueTaskOfT)));

    private static bool IsResult(INamedTypeSymbol type) {
        if (type.IsUnion) {
            return true;
        }

        if (!s_resultNames.Contains(type.Name)) {
            return false;
        }

        for (var current = type.OriginalDefinition; current is not null; current = current.BaseType) {
            foreach (var member in current.GetMembers()) {
                if (s_outcomeMembers.Contains(member.Name)) {
                    return true;
                }
            }
        }

        return false;
    }
}
