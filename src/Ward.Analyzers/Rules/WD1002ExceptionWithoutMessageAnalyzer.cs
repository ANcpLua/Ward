using Ward.Functional;

namespace Ward.Rules;

/// <summary>`throw new T()` without a message where T takes one. New in Ward.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD1002ExceptionWithoutMessageAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD1002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterOperationAction(Analyze, OperationKind.Throw);

    private static void Analyze(OperationAnalysisContext context) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        AnalyzeThrown(((IThrowOperation)context.Operation).Exception, context);
    }

    private static void AnalyzeThrown(IOperation? thrown, OperationAnalysisContext context) {
        thrown = SyntaxFacts.UnwrapOperation(thrown);
        switch (thrown) {
            case IConditionalOperation conditional:
                AnalyzeThrown(conditional.WhenTrue, context);
                AnalyzeThrown(conditional.WhenFalse, context);
                return;
            case ICoalesceOperation coalesce:
                AnalyzeThrown(coalesce.Value, context);
                AnalyzeThrown(coalesce.WhenNull, context);
                return;
        }

        if (thrown is not IObjectCreationOperation { Type: INamedTypeSymbol type } creation ||
            !creation.Arguments.All(static argument => argument.ArgumentKind == ArgumentKind.DefaultValue)) {
            return;
        }

        // A custom exception declared in source chooses its own default message. The framework types
        // listed here have a default message that is accurate where they are thrown (nami and RefTrace:
        // 34 `throw new NotSupportedException()` in Stream overrides and the like, 2026-12-11), or a name
        // that says what happened, as OperationCanceledException's and TimeoutException's do (the
        // 2026-12-11 debunk).
        if (IsExemptFrameworkException(type) ||
            type.Locations.Any(static location => location.IsInSource) ||
            !HasMessageConstructor(type)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD1002, creation.Syntax.GetLocation(), type.Name));
    }

    private static bool IsExemptFrameworkException(INamedTypeSymbol type) => type switch {
        {
            Name: "NotImplementedException" or "NotSupportedException" or "OperationCanceledException" or "TimeoutException",
            ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
        } => true,
        {
            Name: "UnreachableException",
            ContainingNamespace: { Name: "Diagnostics", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } },
        } => true,
        {
            Name: "TaskCanceledException",
            ContainingNamespace: { Name: "Tasks", ContainingNamespace: { Name: "Threading", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } },
        } => true,
        _ => false,
    };

    private static bool HasMessageConstructor(INamedTypeSymbol type) {
        foreach (var constructor in type.InstanceConstructors) {
            if (constructor.DeclaredAccessibility != Accessibility.Public ||
                constructor.Parameters.Length < 1 ||
                constructor.Parameters[0].Type.SpecialType != SpecialType.System_String) {
                continue;
            }

            var restOptional = true;
            for (var i = 1; i < constructor.Parameters.Length; i++) {
                if (!constructor.Parameters[i].IsOptional) {
                    restOptional = false;
                    break;
                }
            }

            if (restOptional) {
                return true;
            }
        }

        return false;
    }
}
