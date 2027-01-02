using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Rules;

/// <summary>
///     Reports null or default returned into a type that can hold null, nullable result annotations,
///     and the null-forgiving operator in the functional core.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8303ReturnNullAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8303];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterOperationAction(AnalyzeReturn, OperationKind.Return, OperationKind.YieldReturn);
                    start.RegisterSyntaxNodeAction(AnalyzeResultType, SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement,
                        SyntaxKind.OperatorDeclaration, SyntaxKind.ConversionOperatorDeclaration);
                    start.RegisterSyntaxNodeAction(AnalyzeNullForgiving, SyntaxKind.SuppressNullableWarningExpression);
        });
    }

    private static void AnalyzeResultType(SyntaxNodeAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        var resultType = context.Node switch
        {
            MethodDeclarationSyntax method => method.ReturnType,
            LocalFunctionStatementSyntax local => local.ReturnType,
            OperatorDeclarationSyntax @operator => @operator.ReturnType,
            ConversionOperatorDeclarationSyntax conversion => conversion.Type,
            _ => null
        };

        if (resultType is null)
            return;

        foreach (var nullable in resultType.DescendantNodesAndSelf().OfType<NullableTypeSyntax>())
            if (!IsInput(nullable, resultType, context.SemanticModel, context.CancellationToken))
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8303, nullable.QuestionToken.GetLocation()));
    }

    // What a returned Func<string?, int> or IComparer<string?> takes is no missing result. What it hands to a function
    // that it takes is one: in Func<Func<string?, int>, int> the two `in` make an output.
    private static bool IsInput(SyntaxNode type, SyntaxNode resultType, SemanticModel model, CancellationToken cancellationToken)
    {
        var isInput = false;
        for (var node = type; node != resultType && node.Parent is { } parent; node = parent)
            if (parent is TypeArgumentListSyntax { Parent: GenericNameSyntax generic } list
                && model.GetSymbolInfo(generic, cancellationToken).Symbol is INamedTypeSymbol named
                && named.TypeParameters[list.Arguments.IndexOf((TypeSyntax)node)].Variance == VarianceKind.In)
                isInput = !isInput;

        return isInput;
    }

    private static void AnalyzeNullForgiving(SyntaxNodeAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        var syntax = (PostfixUnaryExpressionSyntax)context.Node;
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8303, syntax.OperatorToken.GetLocation()));
    }

    private static void AnalyzeReturn(OperationAnalysisContext context)
    {
        if (context.Operation is not IReturnOperation { ReturnedValue: { Type: { } type } value }
            || !CanBeNull(type)
            || !CoreScope.IsInCore(context.ContainingSymbol))
            return;

        ReportNullOrDefault(context, value);
    }

    private static bool CanBeNull(ITypeSymbol type)
    {
        return !type.IsValueType
               || type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer
               || type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
    }

    private static void ReportNullOrDefault(OperationAnalysisContext context, IOperation value)
    {
        switch (value)
        {
            case IConversionOperation conversion:
                ReportNullOrDefault(context, conversion.Operand);
                break;
            // A null on the left of ?? is never the value.
            case ICoalesceOperation coalesce:
                ReportNullOrDefault(context, coalesce.WhenNull);
                break;
            case IConditionalOperation or ISwitchExpressionOperation:
                foreach (var alternative in SyntaxFacts.Alternatives(value))
                    ReportNullOrDefault(context, alternative);
                break;
            // `return x = null;` and `return x ??= null;` return the assigned null.
            case ISimpleAssignmentOperation { IsRef: false } assignment:
                ReportNullOrDefault(context, assignment.Value);
                break;
            case ICoalesceAssignmentOperation coalesceAssignment:
                ReportNullOrDefault(context, coalesceAssignment.Value);
                break;
            case ILiteralOperation { ConstantValue: { HasValue: true, Value: null } }:
            case IDefaultValueOperation:
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8303, value.Syntax.GetLocation()));
                break;
        }
    }
}
