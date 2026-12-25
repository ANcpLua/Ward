namespace Ward.Rules;

/// <summary>A write to a primary constructor parameter. Migrated from AL1000.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD3002PrimaryConstructorParameterAssignedAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD3002];

    protected override void Register(AnalysisContext context) {
        context.RegisterOperationAction(AnalyzeAssignment, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment, OperationKind.CoalesceAssignment, OperationKind.DeconstructionAssignment);
        context.RegisterOperationAction(AnalyzeIncrement, OperationKind.Increment, OperationKind.Decrement);
        context.RegisterOperationAction(AnalyzeArgument, OperationKind.Argument);
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context) =>
        Check(((IAssignmentOperation)context.Operation).Target, context);

    private static void AnalyzeIncrement(OperationAnalysisContext context) =>
        Check(((IIncrementOrDecrementOperation)context.Operation).Target, context);

    private static void AnalyzeArgument(OperationAnalysisContext context) {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.Parameter?.RefKind is RefKind.Ref or RefKind.Out) {
            Check(argument.Value, context);
        }
    }

    private static void Check(IOperation target, OperationAnalysisContext context) {
        if (target is ITupleOperation tuple) {
            foreach (var element in tuple.Elements) {
                Check(element, context);
            }

            return;
        }

        if (target is not IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } constructor } reference) {
            return;
        }

        foreach (var syntax in constructor.DeclaringSyntaxReferences) {
            if (syntax.GetSyntax(context.CancellationToken) is TypeDeclarationSyntax) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD3002, target.Syntax.GetLocation(), reference.Parameter.Name));
                return;
            }
        }
    }
}
