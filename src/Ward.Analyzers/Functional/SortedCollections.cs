using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     The sorted collections of the framework and the comparer a sort uses (docs/rules/WD8102.md and
///     "WD8106: current culture"). Without a comparer, text sorts by the current culture.
/// </summary>
internal static class SortedCollections
{
    /// <summary>
    ///     <c>ImmutableSortedSet&lt;T&gt;</c>, <c>ImmutableSortedDictionary&lt;TKey, TValue&gt;</c> and their builders,
    ///     <c>SortedSet&lt;T&gt;</c>, <c>SortedDictionary&lt;TKey, TValue&gt;</c> and <c>SortedList&lt;TKey, TValue&gt;</c>.
    ///     <paramref name="key" /> is the type the collection sorts by.
    /// </summary>
    public static bool IsSorted(ITypeSymbol? type, out ITypeSymbol? key)
    {
        key = null;
        if (type is not INamedTypeSymbol named)
            return false;

        if (Mutators.IsNestedBuilder(named) && named.ContainingType is { } owner)
            named = owner;

        var ns = named.ContainingNamespace;
        var sorted = named.ContainingType is null && (named.Name, named.Arity) switch
        {
            ("ImmutableSortedSet", 1) or ("ImmutableSortedDictionary", 2) => Mutators.IsCollectionsChild(ns, "Immutable"),
            ("SortedSet", 1) or ("SortedDictionary", 2) or ("SortedList", 2) => Mutators.IsCollectionsChild(ns, "Generic"),
            _ => false
        };

        if (sorted)
            key = named.TypeArguments[0];

        return sorted;
    }

    /// <summary>The argument bound to an <c>IComparer&lt;T&gt;</c>, <c>IComparer</c> or <c>Comparison&lt;T&gt;</c> parameter, or null.</summary>
    public static IOperation? ComparerArgument(ImmutableArray<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments)
            if (argument.Parameter is { } parameter && IsComparerType(parameter.OriginalDefinition.Type))
                return argument.Value;

        return null;
    }

    /// <summary>The comparer among the <c>with(…)</c> arguments of a collection expression, or null.</summary>
    public static IOperation? ConstructComparer(ICollectionExpressionOperation collection)
    {
        foreach (var argument in collection.ConstructArguments)
        {
            if (argument is IArgumentOperation { Parameter: { } parameter } bound)
            {
                if (IsComparerType(parameter.OriginalDefinition.Type))
                    return bound.Value;
            }
            else if (argument.Type is { } type && IsComparerType(type))
                return argument;
        }

        return null;
    }

    /// <summary>
    ///     A comparer parameter of a sort or search. Span sorting can infer a concrete strategy type, whose declared
    ///     constraint identifies the role.
    /// </summary>
    public static bool IsComparerType(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol typeParameter)
        {
            foreach (var constraint in typeParameter.ConstraintTypes)
                if (IsComparerType(constraint))
                    return true;

            return false;
        }

        return MemberSyntax.IsType(type, "System.Collections.Generic", "IComparer")
               || MemberSyntax.IsType(type, "System.Collections", "IComparer")
               || MemberSyntax.IsType(type, "System", "Comparison");
    }

    /// <summary>
    ///     Whether a sort by <paramref name="key" /> orders without the current culture: the key is not
    ///     <c>string</c>, or <paramref name="comparer" /> is given and is neither a null constant nor
    ///     <c>Comparer&lt;string&gt;.Default</c>.
    /// </summary>
    public static bool OrdersWithoutCulture(ITypeSymbol? key, IOperation? comparer, Compilation compilation)
    {
        return key?.SpecialType != SpecialType.System_String
               || comparer is not null && !IsDefaultStringComparer(comparer, compilation);
    }

    /// <summary>A null constant or <c>System.Collections.Generic.Comparer&lt;string&gt;.Default</c>, seen through reference conversions.</summary>
    public static bool IsDefaultStringComparer(IOperation value, Compilation compilation)
    {
        while (value is IConversionOperation { Conversion: { IsIdentity: true } or { IsReference: true } } conversion)
            value = conversion.Operand;

        return value.ConstantValue is { HasValue: true, Value: null }
               || value is IPropertyReferenceOperation { Property: { IsStatic: true, Name: "Default" } property }
               && property.ContainingType.TypeArguments.Length == 1
               && property.ContainingType.TypeArguments[0].SpecialType == SpecialType.System_String
               && !SymbolEqualityComparer.Default.Equals(property.ContainingAssembly, compilation.Assembly)
               && SymbolEqualityComparer.Default.Equals(property.ContainingType.OriginalDefinition,
                   compilation.GetTypeByMetadataName("System.Collections.Generic.Comparer`1"));
    }
}
