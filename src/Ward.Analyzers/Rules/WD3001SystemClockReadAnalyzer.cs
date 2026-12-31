using Ward.Functional;

namespace Ward.Rules;

/// <summary>`DateTime.Now`, `UtcNow`, `Today` and the DateTimeOffset pair where TimeProvider exists. Migrated from AL1701.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD3001SystemClockReadAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD3001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            // A test reads the clock to build data for a host that reads the same clock; FakeTimeProvider
            // cannot reach another process. nami's 22 findings on 2026-12-11 were all of that kind.
            var compilation = start.Compilation;
            if (compilation.GetTypeByMetadataName("System.TimeProvider") is not { } timeProvider || SyntaxFacts.IsTestAssembly(compilation)) {
                return;
            }

            var dateTime = compilation.GetSpecialType(SpecialType.System_DateTime);
            var dateTimeOffset = compilation.GetTypeByMetadataName("System.DateTimeOffset");
            start.RegisterOperationAction(ctx => Analyze(ctx, timeProvider, dateTime, dateTimeOffset), OperationKind.PropertyReference);
        });

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol timeProvider, INamedTypeSymbol dateTime, INamedTypeSymbol? dateTimeOffset) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var property = ((IPropertyReferenceOperation)context.Operation).Property;
        var owner = property.ContainingType;
        var isDateTime = SymbolEqualityComparer.Default.Equals(owner, dateTime);
        if (!isDateTime && !SymbolEqualityComparer.Default.Equals(owner, dateTimeOffset)) {
            return;
        }

        var replacement = (isDateTime, property.Name) switch {
            (_, "Now") => "GetLocalNow()",
            (_, "UtcNow") => "GetUtcNow()",
            (true, "Today") => "GetLocalNow().Date",
            _ => null,
        };
        if (replacement is null) {
            return;
        }

        if (InsideNameOf(context.Operation) || SyntaxFacts.InheritsFrom(context.ContainingSymbol.ContainingType, timeProvider)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.WD3001,
            context.Operation.Syntax.GetLocation(),
            isDateTime ? "DateTime" : "DateTimeOffset",
            property.Name,
            replacement));
    }

    private static bool InsideNameOf(IOperation operation) {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent) {
            if (parent is INameOfOperation) {
                return true;
            }
        }

        return false;
    }
}
