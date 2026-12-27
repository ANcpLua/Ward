using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Rules;

/// <summary>WD7005 requires matching union cases in a switch.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD7005UnionTypeTestAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD7005];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (SyntaxFacts.IsTestAssembly(start.Compilation))
                return;

            var unions = new UnionModel(start.Compilation);
            start.RegisterOperationAction(operation => Analyze(operation, unions),
                OperationKind.IsType, OperationKind.IsPattern, OperationKind.Conversion);
        });
    }

    private static void Analyze(OperationAnalysisContext context, UnionModel unions)
    {
        var operation = context.Operation;
        var value = operation switch
        {
            IIsTypeOperation test => test.ValueOperand,
            IIsPatternOperation test when NamesType(test.Pattern) => test.Value,
            IConversionOperation { IsTryCast: true, Syntax: BinaryExpressionSyntax syntax } conversion
                when syntax.IsKind(SyntaxKind.AsExpression) => conversion.Operand,
            _ => null
        };
        if (value is null || unions.GetUnionOfExpression(value, context.CancellationToken) is not { } union)
            return;

        // `choice.Value is object` asks for null and picks no case.
        if (TestedType(operation) is { SpecialType: SpecialType.System_Object }
            && unions.GetUnionOfUpcast(value, context.CancellationToken) is null)
            return;

        // An is-expression without designation can have an implicit pattern spanning the whole expression.
        var pattern = operation.Syntax switch
        {
            IsPatternExpressionSyntax test => (SyntaxNode)test.Pattern,
            BinaryExpressionSyntax test => test.Right,
            _ => null
        };
        if (pattern is not null && !pattern.Span.IsEmpty)
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD7005, pattern.GetLocation(), union.Type.Name));
    }

    private static ITypeSymbol? TestedType(IOperation operation) => operation switch
    {
        IIsTypeOperation test => test.TypeOperand,
        IIsPatternOperation { Pattern: ITypePatternOperation type } => type.MatchedType,
        IIsPatternOperation { Pattern: IDeclarationPatternOperation declaration } => declaration.MatchedType,
        _ => null
    };

    private static bool NamesType(IPatternOperation pattern) => pattern switch
    {
        IBinaryPatternOperation binary => NamesType(binary.LeftPattern) || NamesType(binary.RightPattern),
        INegatedPatternOperation negated => NamesType(negated.Pattern),
        ITypePatternOperation or IDeclarationPatternOperation { MatchesNull: false }
            or IRecursivePatternOperation { Syntax: RecursivePatternSyntax { Type: not null } } => true,
        _ => false
    };
}
