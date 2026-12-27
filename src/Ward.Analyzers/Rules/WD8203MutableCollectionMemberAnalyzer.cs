using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>WD8203 reports mutable collections and writable memory held in a field or property of a core type.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8203MutableCollectionMemberAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8203];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterSymbolAction(Analyze, SymbolKind.Field, SymbolKind.Property);
        });
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var symbol = context.Symbol;
        var type = symbol switch
        {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null
        };

        if (type is null
            || !CoreScope.IsDeclaredInSource(symbol)
            || !CoreScope.IsInCore(symbol)
            || !HasMutableType(type))
            return;

        var location = symbol.Locations.IsEmpty ? null : symbol.Locations[0];
        if (location is { IsInSource: true })
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8203, location));
    }

    private static bool HasMutableType(ITypeSymbol type)
    {
        return type switch
        {
            IArrayTypeSymbol => true,
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                => HasMutableType(nullable.TypeArguments[0]),
            INamedTypeSymbol named => IsForbiddenNamedType(named),
            _ => false
        };
    }

    private static bool IsForbiddenNamedType(INamedTypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_Array || Mutators.IsStringBuilder(type)
            || Mutators.IsSystemType(type, "Memory", 1) || Mutators.IsSystemType(type, "ArraySegment", 1))
            return true;

        var ns = type.ContainingNamespace;
        return Mutators.IsCollectionsNamespace(ns)
               || Mutators.IsCollectionsChild(ns, "Generic")
               || Mutators.IsCollectionsChild(ns, "ObjectModel")
               || (Mutators.IsNestedBuilder(type) && Mutators.IsCollectionsChild(ns, "Immutable"));
    }
}
