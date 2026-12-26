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
        if (!type.IsRecord || type.IsImplicitlyDeclared) {
            return;
        }

        var checkedEquals = false;
        foreach (var member in type.GetMembers()) {
            // Synthesized record Equals compares every instance field (explicit fields and auto-property /
            // positional-parameter backing fields), and skips static members and computed properties.
            if (member is not IFieldSymbol { IsStatic: false } field ||
                FindImmutableCollection(field.Type, symbols) is not { } collectionType) {
                continue;
            }

            if (!checkedEquals) {
                if (DefinesRecordEquals(type)) {
                    return;
                }

                checkedEquals = true;
            }

            var reportSymbol = field.AssociatedSymbol ?? field;
            var memberName = reportSymbol.Name;
            // Captured primary constructor parameter backing field `<items>P` on a derived record.
            if (field.AssociatedSymbol is null && memberName.Length > 3 && memberName[0] == '<' && memberName.EndsWith(">P", StringComparison.Ordinal)) {
                memberName = memberName.Substring(1, memberName.Length - 3);
            }

            if (memberName.Length == 0 || reportSymbol.Locations.IsEmpty || !reportSymbol.Locations[0].IsInSource) {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.WD6002,
                reportSymbol.Locations[0],
                type.Name,
                memberName,
                collectionType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }
    }

    private static INamedTypeSymbol? FindImmutableCollection(ITypeSymbol type, ImmutableCollections symbols) {
        if (symbols.TryClassify(type, out _, out var collectionType)) {
            return collectionType;
        }

        // ValueTuple.Equals delegates to EqualityComparer<TElement>.Default, which uses reference equality.
        if (ImmutableCollections.UnwrapNullable(type) is INamedTypeSymbol named &&
            (named.IsTupleType ||
             (named.Name == "ValueTuple" && named.ContainingNamespace is { Name: "System", ContainingNamespace.IsGlobalNamespace: true }))) {
            foreach (var elementType in named.TypeArguments) {
                if (FindImmutableCollection(elementType, symbols) is { } found) {
                    return found;
                }
            }
        }

        return null;
    }

    private static bool DefinesRecordEquals(INamedTypeSymbol type) {
        foreach (var member in type.GetMembers(WellKnownMemberNames.ObjectEquals)) {
            if (member is IMethodSymbol {
                    IsStatic: false,
                    IsImplicitlyDeclared: false,
                    DeclaredAccessibility: Accessibility.Public,
                    ExplicitInterfaceImplementations.IsEmpty: true,
                    Arity: 0,
                    ReturnType.SpecialType: SpecialType.System_Boolean,
                    Parameters.Length: 1,
                } method &&
                method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, type)) {
                return true;
            }
        }

        return false;
    }
}
