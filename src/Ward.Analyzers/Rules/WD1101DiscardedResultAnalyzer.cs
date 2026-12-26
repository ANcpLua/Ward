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
        context.RegisterOperationAction(Analyze, OperationKind.ExpressionStatement);

    private static void Analyze(OperationAnalysisContext context) {
        // A lambda's expression body is an implicit statement: `() => r.Then(null!)` in a throw
        // assertion drops the value on purpose (ErrorOrX tests, 12 findings on 2026-12-11).
        if (context.Operation.IsImplicit) {
            return;
        }

        var value = ((IExpressionStatementOperation)context.Operation).Operation;
        ITypeSymbol? type;
        if (value is IAwaitOperation awaited) {
            type = awaited.Type;
            value = awaited.Operation;
            if (value is IInvocationOperation { TargetMethod.Name: "ConfigureAwait", Instance: { } taskExpr } &&
                taskExpr.Type is INamedTypeSymbol { Name: "Task" or "ValueTask", ContainingNamespace: { Name: "Tasks", ContainingNamespace: { Name: "Threading", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } } }) {
                value = taskExpr;
            }
        } else {
            type = value.Type;
        }

        if (value is not IInvocationOperation invocation || type is not INamedTypeSymbol named || !IsResult(named) || IsTap(invocation, named)) {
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
    private static bool IsTap(IInvocationOperation invocation, INamedTypeSymbol type) {
        var name = invocation.TargetMethod.Name;
        if (!(name.EndsWith("Do", StringComparison.Ordinal) || name.EndsWith("DoAsync", StringComparison.Ordinal) ||
              name.StartsWith("Tap", StringComparison.Ordinal) || name.StartsWith("Inspect", StringComparison.Ordinal))) {
            return false;
        }

        var receiver = invocation.Instance ?? (invocation.TargetMethod.IsExtensionMethod && invocation.Arguments.Length > 0 ? invocation.Arguments[0].Value : null);
        while (receiver is IConversionOperation conversion) {
            receiver = conversion.Operand;
        }

        if (receiver?.Type is not INamedTypeSymbol receiverType) {
            return false;
        }

        if (SymbolEqualityComparer.Default.Equals(receiverType.OriginalDefinition, type.OriginalDefinition)) {
            return true;
        }

        return receiverType is {
                   TypeArguments.Length: 1,
                   Name: "Task" or "ValueTask",
                   ContainingNamespace: { Name: "Tasks", ContainingNamespace: { Name: "Threading", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
               } &&
               receiverType.TypeArguments[0] is INamedTypeSymbol inner &&
               SymbolEqualityComparer.Default.Equals(inner.OriginalDefinition, type.OriginalDefinition);
    }

    private static bool IsResult(INamedTypeSymbol type) {
        if (type.IsUnion) {
            return true;
        }

        if (!s_resultNames.Contains(type.Name)) {
            return false;
        }

        foreach (var member in type.OriginalDefinition.GetMembers()) {
            if (s_outcomeMembers.Contains(member.Name)) {
                return true;
            }
        }

        return false;
    }
}
