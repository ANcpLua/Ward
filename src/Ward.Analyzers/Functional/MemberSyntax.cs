using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Functional;

internal static class MemberSyntax
{
    public static SyntaxToken NameToken(SyntaxNode syntax)
    {
        return syntax switch
        {
            InvocationExpressionSyntax invocation => NameToken(invocation.Expression),
            ParenthesizedExpressionSyntax parenthesized => NameToken(parenthesized.Expression),
            MemberAccessExpressionSyntax access => access.Name.Identifier,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier,
            SimpleNameSyntax name => name.Identifier,
            _ => default
        };
    }

    /// <summary>The rightmost name of a written type: <c>DateTime</c> in <c>System.DateTime</c>, <c>List</c> in <c>List&lt;int&gt;</c>.</summary>
    public static SyntaxToken RightmostNameToken(TypeSyntax type)
    {
        return type switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier,
            SimpleNameSyntax simple => simple.Identifier,
            PredefinedTypeSyntax predefined => predefined.Keyword,
            NullableTypeSyntax nullable => RightmostNameToken(nullable.ElementType),
            _ => type.GetLastToken()
        };
    }

    /// <summary>The whole element access, including the receiver of a conditional access such as <c>a?[i]</c>.</summary>
    public static Location ElementAccessLocation(SyntaxNode syntax)
    {
        var start = syntax.SpanStart;
        var current = syntax;
        while (current.Parent is { } parent)
        {
            if (parent is ConditionalAccessExpressionSyntax conditional && conditional.WhenNotNull == current)
                start = parent.SpanStart;
            else if (parent.SpanStart != current.SpanStart)
                break;

            current = parent;
        }

        return Location.Create(syntax.SyntaxTree, TextSpan.FromBounds(start, syntax.Span.End));
    }

    public static bool IsType(ITypeSymbol? type, string namespaceName, string name)
    {
        return type is INamedTypeSymbol { ContainingType: null } named
               && named.Name == name && named.ContainingNamespace.ToDisplayString() == namespaceName;
    }
}
