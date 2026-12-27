using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>WD8401 closes inheritance in the functional core.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8401OpenCoreClassAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8401];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
        });
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type is
            {
                TypeKind: TypeKind.Class, IsSealed: false, IsStatic: false, IsClosed: false,
                BaseType: not { IsClosed: true }
            }
            && CoreScope.IsInCore(type)
            && CoreScope.IsDeclaredInSource(type)
            && type.Locations is { Length: > 0 } locations
            && locations[0].IsInSource)
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8401, locations[0], type.Name));
    }
}
