namespace Ward;

internal static class SyntaxFacts {
    private const int MaxQuotedLength = 60;

    /// <summary>
    /// Code for a message, which is one line of build output: line breaks and indentation become one space and a
    /// long expression is cut. The fuzz test found a message of two lines on 2026-12-23, of which a build prints
    /// the second without its rule ID.
    /// </summary>
    public static string Quote(SyntaxNode node) {
        var text = OneLine(node);
        return text.Length <= MaxQuotedLength ? text : text.Substring(0, MaxQuotedLength - 1) + "…";
    }

    /// <summary>The code of a node without its line breaks, uncut, for advice that is written back into the code.</summary>
    public static string OneLine(SyntaxNode node) =>
        string.Join(" ", node.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(static line => line.Trim()));

    /// <summary>Whether the node runs inside an async method, async lambda or async local function.</summary>
    public static bool IsInAsyncCode(SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            switch (current) {
                case MethodDeclarationSyntax method:
                    return method.Modifiers.Any(SyntaxKind.AsyncKeyword);
                case LocalFunctionStatementSyntax local:
                    return local.Modifiers.Any(SyntaxKind.AsyncKeyword);
                case AnonymousFunctionExpressionSyntax lambda:
                    return lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword);
                case GlobalStatementSyntax:
                    return current.Parent is CompilationUnitSyntax unit && HasAwait(unit);
                case AccessorDeclarationSyntax or ConstructorDeclarationSyntax or OperatorDeclarationSyntax:
                    return false;
            }
        }

        return false;
    }

    public static ExpressionSyntax WithoutParentheses(ExpressionSyntax expression) {
        while (expression is ParenthesizedExpressionSyntax inner) {
            expression = inner.Expression;
        }

        return expression;
    }

    public static bool CanAwaitAt(SyntaxNode node) => WhatForbidsAwaitAt(node) is null;

    /// <summary>
    /// What keeps an `await` from compiling at the node, given that it is in async code: the body of a `lock`
    /// (CS1996), an exception filter (CS7094) or a query past what it reads first (CS1995), each of the same
    /// function, and an unsafe context unless the code builds with LangVersion preview (CS8652 with SDK 11.0.101
    /// on 2026-12-11: the "updated memory safety rules" that allow it were a preview feature; look again when
    /// they ship). The 2026-12-11 debunk applied WD2003's fix, `await using`, inside a `lock` and got CS1996.
    /// </summary>
    public static string? WhatForbidsAwaitAt(SyntaxNode node) {
        var unsafeBlocks = node.SyntaxTree.Options is not CSharpParseOptions { LanguageVersion: LanguageVersion.Preview };
        var sameFunction = true;
        for (SyntaxNode child = node, current = node.Parent!; current is not null; child = current, current = current.Parent!) {
            switch (current) {
                case LockStatementSyntax locked when sameFunction && child == locked.Statement:
                    return "lock";
                case CatchFilterClauseSyntax when sameFunction:
                    return "exception filter";
                case QueryClauseSyntax or SelectOrGroupClauseSyntax when sameFunction && !IsReadFirst(current, child):
                    return "query";
                case UnsafeStatementSyntax when unsafeBlocks:
                    return "unsafe code";
                case LocalFunctionStatementSyntax local:
                    if (unsafeBlocks && local.Modifiers.Any(SyntaxKind.UnsafeKeyword)) {
                        return "unsafe code";
                    }

                    sameFunction = false;
                    break;
                case AnonymousFunctionExpressionSyntax:
                    // A lock around a lambda does not hold where the lambda awaits; an unsafe block does.
                    sameFunction = false;
                    break;
                case MemberDeclarationSyntax member when unsafeBlocks && member.Modifiers.Any(SyntaxKind.UnsafeKeyword):
                    return "unsafe code";
            }
        }

        return null;
    }

    // `from id in await LoadAsync()` and `join x in await LoadAsync()` are read before the query runs.
    private static bool IsReadFirst(SyntaxNode clause, SyntaxNode child) => clause switch {
        FromClauseSyntax { Parent: QueryExpressionSyntax } from => child == from.Expression,
        JoinClauseSyntax join => child == join.InExpression,
        _ => false,
    };

    private static bool HasAwait(CompilationUnitSyntax unit) {
        foreach (var member in unit.Members) {
            if (member is GlobalStatementSyntax statement && ContainsTopLevelAwait(statement)) {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsTopLevelAwait(SyntaxNode root) {
        foreach (var child in root.ChildNodesAndTokens()) {
            if (child.IsToken) {
                if (child.IsKind(SyntaxKind.AwaitKeyword)) {
                    return true;
                }

                continue;
            }

            var node = child.AsNode()!;
            if (node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax) {
                continue;
            }

            if (ContainsTopLevelAwait(node)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>The name of the member that contains the node, for messages; `?` for one that has no name yet.</summary>
    public static string ContainingMemberName(SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            var name = current switch {
                MethodDeclarationSyntax method => method.Identifier.Text,
                LocalFunctionStatementSyntax local => local.Identifier.Text,
                ConstructorDeclarationSyntax constructor => constructor.Identifier.Text,
                PropertyDeclarationSyntax property => property.Identifier.Text,
                AccessorDeclarationSyntax { Parent.Parent: PropertyDeclarationSyntax owner } => owner.Identifier.Text,
                GlobalStatementSyntax => "top-level statements",
                _ => null,
            };
            if (name is not null) {
                return name.Length > 0 ? name : "?";
            }
        }

        return "?";
    }

    /// <summary>A test project: it references MSTest, xUnit, NUnit or TUnit.</summary>
    public static bool IsTestAssembly(Compilation compilation) {
        foreach (var reference in compilation.ReferencedAssemblyNames) {
            if (reference.Name is "Microsoft.VisualStudio.TestPlatform.TestFramework" or "MSTest.TestFramework" or "xunit.core" or "xunit.v3.core" or "nunit.framework" or "TUnit.Core") {
                return true;
            }
        }

        return false;
    }

    public static bool InheritsFrom(ITypeSymbol? type, INamedTypeSymbol baseType) {
        for (var current = type; current is not null; current = current.BaseType) {
            if (SymbolEqualityComparer.Default.Equals(current, baseType)) {
                return true;
            }
        }

        return false;
    }

    public static bool Implements(ITypeSymbol type, INamedTypeSymbol interfaceType) {
        if (SymbolEqualityComparer.Default.Equals(type, interfaceType)) {
            return true;
        }

        foreach (var candidate in type.AllInterfaces) {
            if (SymbolEqualityComparer.Default.Equals(candidate, interfaceType)) {
                return true;
            }
        }

        return false;
    }
}
