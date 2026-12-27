using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Rules;

/// <summary>
///     WD8304 reports creating the default <c>ImmutableArray&lt;T&gt;</c> in the functional core. It wraps no array, so
///     <c>Length</c>, the indexer and a list pattern throw <c>NullReferenceException</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8304DefaultImmutableArrayAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8304];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterOperationAction(Analyze, OperationKind.DefaultValue, OperationKind.ObjectCreation);
        });
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        var operation = context.Operation;
        if (operation.IsImplicit
            || operation.Type is not INamedTypeSymbol { Name: "ImmutableArray", Arity: 1, ContainingType: null } array
            || !Mutators.IsCollectionsChild(array.ContainingNamespace, "Immutable")
            || operation is not (IDefaultValueOperation
                or IObjectCreationOperation { Constructor: { IsImplicitlyDeclared: true, Parameters.Length: 0 } })
            || !CoreScope.IsInCore(context.ContainingSymbol))
            return;

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8304, operation.Syntax.GetLocation(),
            array.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
    }
}
