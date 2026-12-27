using System.Collections.Immutable;
using System.Linq;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>
///     WD8405: core code writes a flag tuple, a tuple with a <c>bool</c> element and an element of another type, in
///     the result type of a member, local function, lambda or delegate.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8405FlagTupleAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8405];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterSyntaxNodeAction(AnalyzeResultType,
                        SyntaxKind.MethodDeclaration, SyntaxKind.LocalFunctionStatement, SyntaxKind.ParenthesizedLambdaExpression,
                        SyntaxKind.PropertyDeclaration, SyntaxKind.IndexerDeclaration, SyntaxKind.OperatorDeclaration,
                        SyntaxKind.ConversionOperatorDeclaration, SyntaxKind.DelegateDeclaration);
                    start.RegisterSyntaxNodeAction(AnalyzePositionalProperties,
                        SyntaxKind.RecordDeclaration, SyntaxKind.RecordStructDeclaration);
        });
    }

    private static void AnalyzeResultType(SyntaxNodeAnalysisContext context)
    {
        var resultType = context.Node switch
        {
            MethodDeclarationSyntax method => method.ReturnType,
            LocalFunctionStatementSyntax local => local.ReturnType,
            ParenthesizedLambdaExpressionSyntax lambda => lambda.ReturnType,
            BasePropertyDeclarationSyntax property => property.Type,
            OperatorDeclarationSyntax @operator => @operator.ReturnType,
            ConversionOperatorDeclarationSyntax conversion => conversion.Type,
            DelegateDeclarationSyntax @delegate => @delegate.ReturnType,
            _ => null
        };

        if (resultType is not null && CoreScope.IsInCore(context.ContainingSymbol))
            ReportFlagTuples(context, resultType);
    }

    /// <summary>A positional parameter of a record declares a property whose type the parameter writes.</summary>
    private static void AnalyzePositionalProperties(SyntaxNodeAnalysisContext context)
    {
        var record = (RecordDeclarationSyntax)context.Node;
        if (record.ParameterList is not { } parameters
            || context.SemanticModel.GetDeclaredSymbol(record, context.CancellationToken) is not { } type
            || !CoreScope.IsInCore(type))
            return;

        foreach (var parameter in parameters.Parameters)
            if (parameter.Type is { } parameterType && DeclaresProperty(type, parameter, context.CancellationToken))
                ReportFlagTuples(context, parameterType);
    }

    private static bool DeclaresProperty(INamedTypeSymbol type, ParameterSyntax parameter, CancellationToken cancellationToken)
    {
        return type.GetMembers(parameter.Identifier.ValueText).OfType<IPropertySymbol>()
            .Any(property => property.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax(cancellationToken) == parameter));
    }

    private static void ReportFlagTuples(SyntaxNodeAnalysisContext context, TypeSyntax resultType)
    {
        foreach (var type in resultType.DescendantNodesAndSelf().OfType<TypeSyntax>())
            if (!IsPartOfName(type)
                && context.SemanticModel.GetTypeInfo(type, context.CancellationToken).Type is INamedTypeSymbol
                    { IsTupleType: true } tuple
                && IsFlagTuple(tuple))
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8405, type.GetLocation(), type.ToString()));
    }

    /// <summary>The parts of a qualified name bind as a whole: <c>System.ValueTuple&lt;bool, int&gt;</c> is one type.</summary>
    private static bool IsPartOfName(TypeSyntax type)
    {
        return type.Parent is QualifiedNameSyntax or AliasQualifiedNameSyntax;
    }

    /// <summary>A tuple with a <c>bool</c> element and an element of another type. All-<c>bool</c> tuples are flags.</summary>
    private static bool IsFlagTuple(INamedTypeSymbol tuple)
    {
        var flag = false;
        var value = false;
        foreach (var element in tuple.TupleElements)
            if (element.Type.SpecialType == SpecialType.System_Boolean)
                flag = true;
            else
                value = true;

        return flag && value;
    }
}
