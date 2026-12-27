using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>
///     WD8202: a property or indexer inside the functional core declares a <c>set</c> accessor, with or
///     without a body and with any accessibility. <c>init</c> accessors are allowed. Reported at the
///     <c>set</c> keyword; setters the compiler synthesizes have no keyword in source and are not reported.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8202SetAccessorAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8202];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SetAccessorDeclaration);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not AccessorDeclarationSyntax accessor || !CoreScope.IsInCore(context.ContainingSymbol))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8202, accessor.Keyword.GetLocation()));
    }
}
