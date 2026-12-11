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
        var value = ((IExpressionStatementOperation)context.Operation).Operation;
        ITypeSymbol? type;
        if (value is IAwaitOperation awaited) {
            type = awaited.Type;
            value = awaited.Operation;
        } else {
            type = value.Type;
        }

        if (value is not IInvocationOperation invocation || type is not INamedTypeSymbol named || !IsResult(named)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD1101,
            context.Operation.Syntax.GetLocation(),
            named.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            invocation.TargetMethod.Name));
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
