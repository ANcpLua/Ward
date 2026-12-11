namespace Ward.Rules;

/// <summary>`throw new T()` without a message where T takes one. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1002ExceptionWithoutMessageAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterOperationAction(Analyze, OperationKind.Throw);

    private static void Analyze(OperationAnalysisContext context) {
        var thrown = ((IThrowOperation)context.Operation).Exception;
        while (thrown is IConversionOperation conversion) {
            thrown = conversion.Operand;
        }

        if (thrown is not IObjectCreationOperation { Arguments.Length: 0, Initializer: null, Type: INamedTypeSymbol type } creation) {
            return;
        }

        if (type.Name is "NotImplementedException" or "OperationCanceledException" or "TaskCanceledException" ||
            !HasMessageConstructor(type)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD1002, creation.Syntax.GetLocation(), type.Name));
    }

    private static bool HasMessageConstructor(INamedTypeSymbol type) {
        foreach (var constructor in type.InstanceConstructors) {
            if (constructor.DeclaredAccessibility == Accessibility.Public &&
                constructor.Parameters.Length >= 1 &&
                constructor.Parameters[0].Type.SpecialType == SpecialType.System_String) {
                return true;
            }
        }

        return false;
    }
}
