namespace Ward.Rules;

/// <summary>`DateTime.Now`, `UtcNow` and the DateTimeOffset pair where TimeProvider exists. Migrated from AL1701.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD3001SystemClockReadAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD3001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var compilation = start.Compilation;
            if (compilation.GetTypeByMetadataName("System.TimeProvider") is not { } timeProvider || IsTestAssembly(compilation)) {
                return;
            }

            var dateTime = compilation.GetSpecialType(SpecialType.System_DateTime);
            var dateTimeOffset = compilation.GetTypeByMetadataName("System.DateTimeOffset");
            start.RegisterOperationAction(ctx => Analyze(ctx, timeProvider, dateTime, dateTimeOffset), OperationKind.PropertyReference);
        });

    // A test reads the clock to build data for a host that reads the same clock; FakeTimeProvider cannot
    // reach another process. nami's 22 findings on 2026-12-11 were all of that kind.
    private static bool IsTestAssembly(Compilation compilation) {
        foreach (var reference in compilation.ReferencedAssemblyNames) {
            if (reference.Name is "Microsoft.VisualStudio.TestPlatform.TestFramework" or "MSTest.TestFramework" or "xunit.core" or "xunit.v3.core" or "nunit.framework" or "TUnit.Core") {
                return true;
            }
        }

        return false;
    }

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol timeProvider, INamedTypeSymbol dateTime, INamedTypeSymbol? dateTimeOffset) {
        var property = ((IPropertyReferenceOperation)context.Operation).Property;
        var replacement = property.Name switch {
            "Now" => "GetLocalNow",
            "UtcNow" => "GetUtcNow",
            _ => null,
        };
        if (replacement is null) {
            return;
        }

        var owner = property.ContainingType;
        var isDateTime = SymbolEqualityComparer.Default.Equals(owner, dateTime);
        if (!isDateTime && !SymbolEqualityComparer.Default.Equals(owner, dateTimeOffset)) {
            return;
        }

        if (SyntaxFacts.InheritsFrom(context.ContainingSymbol.ContainingType, timeProvider)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD3001,
            context.Operation.Syntax.GetLocation(),
            isDateTime ? "DateTime" : "DateTimeOffset",
            property.Name,
            replacement));
    }
}
