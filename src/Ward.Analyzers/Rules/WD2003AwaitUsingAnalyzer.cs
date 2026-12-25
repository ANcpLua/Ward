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
            !SyntaxFacts.IsInAsyncCode(declaration) ||
            !SyntaxFacts.CanAwaitAt(declaration)) {
            return;
        }

        var type = context.SemanticModel.GetTypeInfo(declaration.Declaration.Type, context.CancellationToken).Type;
        if (type is not null && SyntaxFacts.Implements(type, asyncDisposable) && HasOwnDisposeAsync(type) && !OpenedForReading(declaration.Declaration)) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2003, declaration.UsingKeyword.GetLocation(), type.Name));
        }
    }

    private static void AnalyzeStatement(SyntaxNodeAnalysisContext context, INamedTypeSymbol asyncDisposable) {
        var statement = (UsingStatementSyntax)context.Node;
        if (statement.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword) || !SyntaxFacts.IsInAsyncCode(statement) || !SyntaxFacts.CanAwaitAt(statement)) {
            return;
        }

        var type = statement.Declaration is { } declaration
            ? context.SemanticModel.GetTypeInfo(declaration.Type, context.CancellationToken).Type
            : statement.Expression is { } expression
                ? context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type
                : null;
        if (type is not null && SyntaxFacts.Implements(type, asyncDisposable) && HasOwnDisposeAsync(type) &&
            !(statement.Declaration is not null ? OpenedForReading(statement.Declaration) : IsOpenRead(statement.Expression))) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2003, statement.UsingKeyword.GetLocation(), type.Name));
        }
    }

    // Stream, TextWriter and the System.Data.Common base classes implement DisposeAsync by calling
    // Dispose, so `await using` changes nothing for a type that inherits theirs (nami: MemoryStream,
    // a TextWriter subclass and DuckDB.NET's command, connection and reader, 27 findings on 2026-12-11).
    private static readonly ImmutableHashSet<string> s_syncDefaults = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "System.IO.Stream", "System.IO.MemoryStream", "System.IO.UnmanagedMemoryStream", "System.IO.TextWriter", "System.IO.StringWriter",
        "System.Data.Common.DbConnection", "System.Data.Common.DbCommand", "System.Data.Common.DbDataReader",
        "System.Data.Common.DbTransaction", "System.Data.Common.DbBatch");

    // `ZipFile.OpenRead(...)`, `File.OpenRead(...)`: opened for reading, so disposing has nothing to
    // flush (nami: two read-only ZipArchive findings judged noise by the feedback agent, 2026-12-11).
    private static bool OpenedForReading(VariableDeclarationSyntax declaration) {
        foreach (var variable in declaration.Variables) {
            if (!IsOpenRead(variable.Initializer?.Value)) {
                return false;
            }
        }

        return declaration.Variables.Count > 0;
    }

    private static bool IsOpenRead(ExpressionSyntax? expression) =>
        expression is not null &&
        SyntaxFacts.WithoutParentheses(expression) is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "OpenRead" } };

    private static bool HasOwnDisposeAsync(ITypeSymbol type) {
        for (var current = type; current is not null; current = current.BaseType) {
            foreach (var member in current.GetMembers()) {
                if (member is IMethodSymbol { Parameters.Length: 0, Name: "DisposeAsync" or "System.IAsyncDisposable.DisposeAsync" }) {
                    // By namespace and name: the type of a `var` local carries a nullable annotation,
                    // and its display string ends in `?`.
                    return !s_syncDefaults.Contains($"{current.ContainingNamespace.ToDisplayString()}.{current.Name}");
                }
            }
        }

        return true;
    }
}
