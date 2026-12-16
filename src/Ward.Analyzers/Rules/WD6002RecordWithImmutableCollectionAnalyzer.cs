namespace Ward.Rules;

/// <summary>A record with a System.Collections.Immutable collection member whose synthesized Equals compares references.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD6002RecordWithImmutableCollectionAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD6002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static compilationContext => {
            if (ImmutableCollections.TryCreate(compilationContext.Compilation) is not { } symbols) {
                return;
            }

            compilationContext.RegisterSymbolAction(
                symbolContext => AnalyzeType(symbolContext, symbols),
                SymbolKind.NamedType);
        });

    private static void AnalyzeType(SymbolAnalysisContext context, ImmutableCollections symbols) {
        var type = (INamedTypeSymbol)context.Symbol;
        if (!type.IsRecord || type.IsImplicitlyDeclared || DefinesRecordEquals(type)) {
            return;
        }

        foreach (var member in type.GetMembers()) {
            // Synthesized record Equals compares every instance field (explicit fields and auto-property /
            // positional-parameter backing fields), and skips static members and computed properties.
            if (member is not IFieldSymbol { IsStatic: false } field) {
                continue;
            }

            if (symbols.Classify(field.Type) == ImmutableCollectionKind.None) {
                continue;
            }

            var reportSymbol = field.AssociatedSymbol ?? field;
            if (reportSymbol.Locations.IsEmpty || !reportSymbol.Locations[0].IsInSource) {
                continue;
            }

            var displayType = ImmutableCollections.UnwrapNullable(field.Type)!
                .ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD6002,
                reportSymbol.Locations[0],
                type.Name,
                reportSymbol.Name,
                displayType));
        }
    }

    private static bool DefinesRecordEquals(INamedTypeSymbol type) {
        foreach (var member in type.GetMembers(WellKnownMemberNames.ObjectEquals)) {
            if (member is IMethodSymbol { IsStatic: false, IsImplicitlyDeclared: false, ReturnType.SpecialType: SpecialType.System_Boolean, Parameters.Length: 1 } method &&
                method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type)) {
                return true;
            }
        }

        return false;
    }
}
