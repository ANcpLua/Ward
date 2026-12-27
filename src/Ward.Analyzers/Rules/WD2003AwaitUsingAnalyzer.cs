using Ward.Functional;

namespace Ward.Rules;

/// <summary>`using` of an IAsyncDisposable in async code. Migrated from AL1304.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2003AwaitUsingAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2003];

    // Stream, TextWriter and the System.Data.Common base classes implement DisposeAsync by calling
    // Dispose, so `await using` changes nothing for a type that inherits theirs (nami: MemoryStream,
    // a TextWriter subclass and DuckDB.NET's command, connection and reader, 27 findings on 2026-12-11).
    private static readonly string[] s_syncDefaultNames = [
        "System.IO.Stream", "System.IO.MemoryStream", "System.IO.UnmanagedMemoryStream", "System.IO.TextWriter", "System.IO.StringWriter",
        "System.Data.Common.DbConnection", "System.Data.Common.DbCommand", "System.Data.Common.DbDataReader",
        "System.Data.Common.DbTransaction", "System.Data.Common.DbBatch",
    ];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (start.Compilation.GetTypeByMetadataName("System.IAsyncDisposable") is not { } asyncDisposable ||
                asyncDisposable.GetMembers("DisposeAsync").OfType<IMethodSymbol>().FirstOrDefault(static m => m.Parameters.IsEmpty) is not { } disposeAsync) {
                return;
            }

            var syncDefaults = ImmutableArray.CreateBuilder<INamedTypeSymbol>(s_syncDefaultNames.Length);
            foreach (var name in s_syncDefaultNames) {
                if (start.Compilation.GetTypeByMetadataName(name) is { } symbol) {
                    syncDefaults.Add(symbol);
                }
            }

            var defaults = syncDefaults.ToImmutable();
            start.RegisterSyntaxNodeAction(
                ctx => Analyze(ctx, asyncDisposable, disposeAsync, defaults),
                SyntaxKind.LocalDeclarationStatement,
                SyntaxKind.UsingStatement);
        });

    private static void Analyze(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol asyncDisposable,
        IMethodSymbol disposeAsync,
        ImmutableArray<INamedTypeSymbol> syncDefaults) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        SyntaxToken usingKeyword;
        VariableDeclarationSyntax? declaration;
        ExpressionSyntax? expression;
        if (context.Node is LocalDeclarationStatementSyntax local) {
            if (local.UsingKeyword.IsKind(SyntaxKind.None) || local.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword)) {
                return;
            }

            usingKeyword = local.UsingKeyword;
            declaration = local.Declaration;
            expression = null;
        } else {
            var statement = (UsingStatementSyntax)context.Node;
            if (statement.AwaitKeyword.IsKind(SyntaxKind.AwaitKeyword)) {
                return;
            }

            usingKeyword = statement.UsingKeyword;
            declaration = statement.Declaration;
            expression = statement.Expression;
        }

        if (!SyntaxFacts.IsInAsyncCode(context.Node) || !SyntaxFacts.CanAwaitAt(context.Node)) {
            return;
        }

        var type = declaration is not null
            ? context.SemanticModel.GetTypeInfo(declaration.Type, context.CancellationToken).Type
            : expression is not null
                ? context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type
                : null;
        if (type is not null &&
            !type.IsRefLikeType &&
            type is not ITypeParameterSymbol { AllowsRefLikeType: true } &&
            SyntaxFacts.Implements(type, asyncDisposable) &&
            HasOwnDisposeAsync(type, disposeAsync, syncDefaults) &&
            !(declaration is not null ? OpenedForReading(declaration) : IsOpenRead(expression))) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2003, usingKeyword.GetLocation(), type.Name));
        }
    }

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
        SyntaxFacts.UnwrapExpression(expression) is InvocationExpressionSyntax {
            Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "OpenRead" } or SimpleNameSyntax { Identifier.Text: "OpenRead" },
        };

    private static bool HasOwnDisposeAsync(
        ITypeSymbol type,
        IMethodSymbol disposeAsync,
        ImmutableArray<INamedTypeSymbol> syncDefaults,
        HashSet<ITypeParameterSymbol>? visited = null) {
        if (type is ITypeParameterSymbol typeParam) {
            visited ??= new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
            if (!visited.Add(typeParam)) {
                return true;
            }

            foreach (var constraint in typeParam.ConstraintTypes) {
                if (constraint.TypeKind is TypeKind.Class or TypeKind.TypeParameter &&
                    !HasOwnDisposeAsync(constraint, disposeAsync, syncDefaults, visited)) {
                    return false;
                }
            }

            return true;
        }

        var impl = type.FindImplementationForInterfaceMember(disposeAsync);
        if (impl is null || !SyntaxFacts.Contains(syncDefaults, impl.ContainingType.OriginalDefinition)) {
            return true;
        }

        // `FindImplementationForInterfaceMember` returns the slot-introducing method (e.g. Stream.DisposeAsync);
        // walk derived types to see whether a non-sync-default type overrides that virtual slot (e.g. FileStream).
        for (var current = type;
             current is not null && !SymbolEqualityComparer.Default.Equals(current, impl.ContainingType);
             current = current.BaseType) {
            foreach (var member in current.GetMembers(impl.Name)) {
                if (member is IMethodSymbol { IsOverride: true } method && Overrides(method, impl)) {
                    return !SyntaxFacts.Contains(syncDefaults, current.OriginalDefinition);
                }
            }
        }

        return false;
    }

    private static bool Overrides(IMethodSymbol method, ISymbol target) {
        for (var current = method.OverriddenMethod; current is not null; current = current.OverriddenMethod) {
            if (SymbolEqualityComparer.Default.Equals(current, target)) {
                return true;
            }
        }

        return false;
    }
}
