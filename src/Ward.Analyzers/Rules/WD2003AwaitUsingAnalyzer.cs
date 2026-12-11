namespace Ward.Rules;

/// <summary>`using` of an IAsyncDisposable in async code. Migrated from AL1304.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2003AwaitUsingAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2003];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (start.Compilation.GetTypeByMetadataName("System.IAsyncDisposable") is not { } asyncDisposable) {
                return;
            }

            start.RegisterSyntaxNodeAction(ctx => AnalyzeDeclaration(ctx, asyncDisposable), SyntaxKind.LocalDeclarationStatement);
            start.RegisterSyntaxNodeAction(ctx => AnalyzeStatement(ctx, asyncDisposable), SyntaxKind.UsingStatement);
        });

    private static void AnalyzeDeclaration(SyntaxNodeAnalysisContext context, INamedTypeSymbol asyncDisposable) {
        var declaration = (LocalDeclarationStatementSyntax)context.Node;
        if (declaration.UsingKeyword.IsKind(SyntaxKind.None) ||
            declaration.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) ||
            !SyntaxFacts.IsInAsyncCode(declaration)) {
            return;
        }

        var type = context.SemanticModel.GetTypeInfo(declaration.Declaration.Type, context.CancellationToken).Type;
        if (type is not null && SyntaxFacts.Implements(type, asyncDisposable)) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2003, declaration.UsingKeyword.GetLocation(), type.Name));
        }
    }

    private static void AnalyzeStatement(SyntaxNodeAnalysisContext context, INamedTypeSymbol asyncDisposable) {
        var statement = (UsingStatementSyntax)context.Node;
        if (statement.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) || !SyntaxFacts.IsInAsyncCode(statement)) {
            return;
        }

        var type = statement.Declaration is { } declaration
            ? context.SemanticModel.GetTypeInfo(declaration.Type, context.CancellationToken).Type
            : statement.Expression is { } expression
                ? context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type
                : null;
        if (type is not null && SyntaxFacts.Implements(type, asyncDisposable)) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2003, statement.UsingKeyword.GetLocation(), type.Name));
        }
    }
}
