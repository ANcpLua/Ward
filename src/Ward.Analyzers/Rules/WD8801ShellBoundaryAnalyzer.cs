using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>WD8801 reports Shell values entering the functional core.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8801ShellBoundaryAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8801];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        EntryRule.Register(context, Descriptors.WD8801, PurityClass.Shell);
    }
}
