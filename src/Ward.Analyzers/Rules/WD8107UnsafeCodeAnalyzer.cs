#pragma warning disable RSEXPERIMENTAL006 // WD8107 also checks the memory-safety preview's unsafe(expr) syntax.

using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Ward.Rules;

/// <summary>WD8107 reports the written forms of unsafe code in core, including annotated union bodies.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8107UnsafeCodeAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8107];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterSyntaxNodeAction(Analyze,
                        SyntaxKind.PointerType, SyntaxKind.FunctionPointerType, SyntaxKind.AddressOfExpression,
                        SyntaxKind.FixedStatement, SyntaxKind.UnsafeStatement, SyntaxKind.UnsafeExpression,
                        SyntaxKind.ClassDeclaration, SyntaxKind.StructDeclaration, SyntaxKind.RecordDeclaration,
                        SyntaxKind.RecordStructDeclaration, SyntaxKind.UnionDeclaration, SyntaxKind.InterfaceDeclaration,
                        SyntaxKind.EnumDeclaration, SyntaxKind.DelegateDeclaration, SyntaxKind.MethodDeclaration,
                        SyntaxKind.LocalFunctionStatement, SyntaxKind.ConstructorDeclaration, SyntaxKind.DestructorDeclaration,
                        SyntaxKind.OperatorDeclaration, SyntaxKind.ConversionOperatorDeclaration, SyntaxKind.FieldDeclaration,
                        SyntaxKind.EventFieldDeclaration, SyntaxKind.EventDeclaration, SyntaxKind.PropertyDeclaration,
                        SyntaxKind.IndexerDeclaration, SyntaxKind.ExtensionBlockDeclaration,
                        SyntaxKind.SimpleLambdaExpression, SyntaxKind.ParenthesizedLambdaExpression, SyntaxKind.AnonymousMethodExpression);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        var syntax = context.Node;
        var location = syntax switch
        {
            PointerTypeSyntax or FunctionPointerTypeSyntax => syntax.GetLocation(),
            PrefixUnaryExpressionSyntax address => address.OperatorToken.GetLocation(),
            FixedStatementSyntax statement => statement.FixedKeyword.GetLocation(),
            UnsafeStatementSyntax statement => statement.UnsafeKeyword.GetLocation(),
            UnsafeExpressionSyntax expression => expression.Keyword.GetLocation(),
            _ => ModifierLocation(syntax)
        };
        if (location is not null)
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8107, location));
    }

    private static Location? ModifierLocation(SyntaxNode syntax)
    {
        foreach (var token in syntax.ChildTokens())
            if (token.IsKind(SyntaxKind.UnsafeKeyword))
                return token.GetLocation();

        return null;
    }
}
