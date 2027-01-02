using Ward.Functional;

namespace Ward.Rules;

/// <summary>A write to a primary constructor parameter. Migrated from AL1000.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD3002PrimaryConstructorParameterAssignedAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD3002];

    protected override void Register(AnalysisContext context) {
        context.RegisterOperationAction(AnalyzeAssignment, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment, OperationKind.CoalesceAssignment, OperationKind.DeconstructionAssignment);
        context.RegisterOperationAction(AnalyzeIncrement, OperationKind.Increment, OperationKind.Decrement);
        context.RegisterOperationAction(AnalyzeVariableInitializer, OperationKind.VariableInitializer);
        context.RegisterSyntaxNodeAction(AnalyzeRefOrOutArgument, SyntaxKind.Argument);
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var assignment = (IAssignmentOperation)context.Operation;
        Check(assignment.Target, context.ReportDiagnostic, context.CancellationToken);
        if (assignment is ISimpleAssignmentOperation { IsRef: true }) {
            Check(assignment.Value, context.ReportDiagnostic, context.CancellationToken);
        }
    }

    private static void AnalyzeIncrement(OperationAnalysisContext context) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        Check(((IIncrementOrDecrementOperation)context.Operation).Target, context.ReportDiagnostic, context.CancellationToken);
    }

    private static void AnalyzeVariableInitializer(OperationAnalysisContext context) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var initializer = (IVariableInitializerOperation)context.Operation;
        if (initializer.Parent is IVariableDeclaratorOperation { Symbol: { IsRef: true, RefKind: RefKind.Ref } }) {
            Check(initializer.Value, context.ReportDiagnostic, context.CancellationToken);
        }
    }

    private static void AnalyzeRefOrOutArgument(SyntaxNodeAnalysisContext context) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var argument = (ArgumentSyntax)context.Node;
        if (argument.RefKindKeyword.Kind() is not (SyntaxKind.RefKeyword or SyntaxKind.OutKeyword)) {
            return;
        }

        // `new ReadOnlySpan<int>(ref start)`: an `in` or `ref readonly` parameter takes `ref` and only reads.
        if (context.SemanticModel.GetOperation(argument, context.CancellationToken) is
            IArgumentOperation { Parameter.RefKind: RefKind.In or RefKind.RefReadOnlyParameter }) {
            return;
        }

        if (context.SemanticModel.GetOperation(argument.Expression, context.CancellationToken) is { } value) {
            Check(value, context.ReportDiagnostic, context.CancellationToken);
        }
    }

    private static void Check(IOperation? target, Action<Diagnostic> report, CancellationToken cancellationToken) {
        if (target is null) {
            return;
        }

        target = SyntaxFacts.UnwrapOperation(target) ?? target;
        switch (target) {
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements) {
                    Check(element, report, cancellationToken);
                }

                return;
            case IConditionalOperation conditional:
                Check(conditional.WhenTrue, report, cancellationToken);
                Check(conditional.WhenFalse, report, cancellationToken);
                return;
            case IMemberReferenceOperation { Instance: { Type: { IsValueType: true, IsReadOnly: false } } instance } member
                when member is not IPropertyReferenceOperation { Property: { ReturnsByRef: false, SetMethod.IsReadOnly: true } }:
                Check(instance, report, cancellationToken);
                return;
        }

        if (target is not IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor } reference) {
            return;
        }

        foreach (var syntax in constructor.DeclaringSyntaxReferences) {
            if (syntax.GetSyntax(cancellationToken) is TypeDeclarationSyntax) {
                report(Diagnostic.Create(Descriptors.WD3002, target.Syntax.GetLocation(), reference.Parameter.Name));
                return;
            }
        }
    }
}
