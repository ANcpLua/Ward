using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>WD7004 requires each direct case of a closed class to be sealed or closed.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7004OpenUnionCaseAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7004];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!SyntaxFacts.IsTestAssembly(start.Compilation))
                start.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
        });
    }

    private static void Analyze(SymbolAnalysisContext context)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type is { IsSealed: false, IsClosed: false, BaseType: { IsClosed: true } union }
            && CoreScope.IsDeclaredInSource(type)
            && type.Locations is { Length: > 0 } locations
            && locations[0].IsInSource)
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7004, locations[0], type.Name, union.Name));
    }
}
