using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ward.Functional;

/// <summary>
///     Matches the Ward functional-core marker by full metadata name. A copy of the attribute in any assembly counts.
/// </summary>
internal static class WardAttributes
{
    public const string FunctionalCore = "FunctionalCoreAttribute";

    public const string Namespace = "Ward";

    private static bool Is(INamedTypeSymbol? type, string metadataName)
    {
        return type is
               {
                   ContainingType: null,
                   ContainingNamespace: { Name: Namespace, ContainingNamespace.IsGlobalNamespace: true }
               }
               && type.MetadataName == metadataName;
    }

    /// <summary>True when one of <paramref name="attributes" /> is <c>Ward.</c><paramref name="metadataName" />.</summary>
    public static bool Contains(ImmutableArray<AttributeData> attributes, string metadataName)
    {
        foreach (var attribute in attributes)
            if (Is(attribute.AttributeClass, metadataName))
                return true;

        return false;
    }

    /// <summary>
    ///     True when one of <paramref name="attributes" /> is <c>Ward.</c><paramref name="metadataName" /> and was
    ///     written in source.
    /// </summary>
    public static bool ContainsInSource(ImmutableArray<AttributeData> attributes, string metadataName)
    {
        foreach (var attribute in attributes)
            if (attribute.ApplicationSyntaxReference is not null && Is(attribute.AttributeClass, metadataName))
                return true;

        return false;
    }

    /// <summary>
    ///     True when one of the attributes written directly in <paramref name="attributeLists" /> is
    ///     <c>Ward.</c><paramref name="metadataName" />, without merging partial declarations.
    /// </summary>
    public static bool Contains(SyntaxList<AttributeListSyntax> attributeLists, SemanticModel model,
        string metadataName, CancellationToken cancellationToken)
    {
        foreach (var list in attributeLists)
        {
            if (list.Target is not null && !list.Target.Identifier.IsKind(SyntaxKind.TypeKeyword))
                continue;

            foreach (var attribute in list.Attributes)
                if (Is(model.GetTypeInfo(attribute, cancellationToken).Type as INamedTypeSymbol, metadataName))
                    return true;
        }

        return false;
    }
}