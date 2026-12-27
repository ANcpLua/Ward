using System.Collections.Immutable;
using System.Linq;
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
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8303, nullable.QuestionToken.GetLocation()));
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
            case IConditionalOperation { WhenFalse: { } whenFalse } conditional:
                ReportNullOrDefault(context, conditional.WhenTrue);
                ReportNullOrDefault(context, whenFalse);
                break;
            case ISwitchExpressionOperation switchExpression:
                foreach (var arm in switchExpression.Arms)
                    ReportNullOrDefault(context, arm.Value);
                break;
            case ICoalesceOperation coalesce:
                ReportNullOrDefault(context, coalesce.WhenNull);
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
