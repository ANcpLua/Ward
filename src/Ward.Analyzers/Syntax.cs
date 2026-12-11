namespace Ward;

internal static class SyntaxFacts {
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

    private static bool HasAwait(CompilationUnitSyntax unit) {
        foreach (var member in unit.Members) {
            if (member is GlobalStatementSyntax statement) {
                foreach (var token in statement.DescendantTokens()) {
                    if (token.IsKind(SyntaxKind.AwaitKeyword)) {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>The name of the member that contains the node, for messages.</summary>
    public static string ContainingMemberName(SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            switch (current) {
                case MethodDeclarationSyntax method:
                    return method.Identifier.Text;
                case LocalFunctionStatementSyntax local:
                    return local.Identifier.Text;
                case ConstructorDeclarationSyntax ctor:
                    return ctor.Identifier.Text;
                case PropertyDeclarationSyntax property:
                    return property.Identifier.Text;
                case AccessorDeclarationSyntax { Parent.Parent: PropertyDeclarationSyntax owner }:
                    return owner.Identifier.Text;
                case GlobalStatementSyntax:
                    return "top-level statements";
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
