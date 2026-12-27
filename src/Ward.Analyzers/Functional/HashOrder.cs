using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     The enumeration order of hash-ordered collections (docs/rules/WD8102.md). It follows the hash codes
///     of the keys, and for most key types these change from process to process.
/// </summary>
internal static class HashOrder
{
    private const int MaxDepth = 8;

    /// <summary>
    ///     <c>ImmutableHashSet&lt;T&gt;</c>, <c>ImmutableDictionary&lt;TKey, TValue&gt;</c>, <c>FrozenSet&lt;T&gt;</c>,
    ///     <c>FrozenDictionary&lt;TKey, TValue&gt;</c> and their builders. <paramref name="key" /> is the hashed type.
    /// </summary>
    private static bool IsHashOrdered(ITypeSymbol? type, out INamedTypeSymbol? collection, out ITypeSymbol? key)
    {
        collection = null;
        key = null;
        if (type is not INamedTypeSymbol named)
            return false;

        var outer = Mutators.IsNestedBuilder(named) && named.ContainingType is { } owner ? owner : named;
        var ns = outer.ContainingNamespace;
        var hashed = outer.ContainingType is null && (outer.Name, outer.Arity) switch
        {
            ("ImmutableHashSet", 1) or ("ImmutableDictionary", 2) => Mutators.IsCollectionsChild(ns, "Immutable"),
            ("FrozenSet", 1) or ("FrozenDictionary", 2) => Mutators.IsCollectionsChild(ns, "Frozen"),
            _ => false
        };

        if (!hashed)
            return false;

        collection = named;
        key = outer.TypeArguments[0];
        return true;
    }

    /// <summary>
    ///     A key whose hash code is the same in every process: the integral types, <c>bool</c>, <c>char</c>, enums,
    ///     <c>Guid</c>, <c>Nullable&lt;T&gt;</c> of one, a type parameter constrained to <c>Enum</c>, and a record struct
    ///     declared in source whose hash code the compiler writes and whose fields all have such keys. Measured on
    ///     2026-12-01: a record class hashes its <c>EqualityContract</c>, a <c>Type</c> whose hash code is the object's
    ///     identity, so its order changes with the hash codes the process handed out before.
    /// </summary>
    private static bool IsStableKey(ITypeSymbol? key, int depth = 0)
    {
        if (key is null || depth > MaxDepth)
            return false;

        return key switch
        {
            {
                SpecialType: SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_SByte or SpecialType.System_Byte
                or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32
                or SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr
                or SpecialType.System_Enum
            } => true,
            { TypeKind: TypeKind.Enum } => true,
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                => IsStableKey(nullable.TypeArguments[0], depth + 1),
            ITypeParameterSymbol parameter => parameter.ConstraintTypes.Any(static constraint => constraint.SpecialType == SpecialType.System_Enum),
            INamedTypeSymbol named when Mutators.IsSystemType(named, "Guid") => true,
            INamedTypeSymbol { IsRecord: true, IsValueType: true } record => IsStableRecordStruct(record, depth),
            _ => false
        };
    }

    private static bool IsStableRecordStruct(INamedTypeSymbol record, int depth)
    {
        // A referenced assembly hands the compiler no private fields, so the members of such a record stay unknown.
        if (record.DeclaringSyntaxReferences.IsEmpty)
            return false;

        foreach (var member in record.GetMembers())
            switch (member)
            {
                case IMethodSymbol { Name: "GetHashCode", Parameters.Length: 0, IsImplicitlyDeclared: false }:
                    return false;
                case IFieldSymbol { IsStatic: false } field when !IsStableKey(field.Type, depth + 1):
                    return false;
            }

        return true;
    }

    /// <summary>
    ///     A value that enumerates in hash order with a key that varies: an expression of a hash-ordered type, or its
    ///     <c>Keys</c>, <c>Values</c> or <c>Items</c>. <paramref name="name" /> describes it for the message.
    /// </summary>
    public static bool IsSource(IOperation operation, out string name)
    {
        name = "";
        if (operation is IConversionOperation || operation.IsImplicit)
            return false;

        if (IsHashOrdered(operation.Type, out var collection, out var key))
        {
            if (IsStableKey(key))
                return false;

            name = collection!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            return true;
        }

        if (operation is not IPropertyReferenceOperation { Property.Name: "Keys" or "Values" or "Items" } property
            || !IsHashOrdered(property.Instance?.Type, out collection, out key) || IsStableKey(key))
            return false;

        name = collection!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + "." + property.Property.Name;
        return true;
    }

    /// <summary>
    ///     Whether the use of <paramref name="source" /> lets its order out, that is, whether a result can differ between
    ///     two enumeration orders (docs/rules/WD8102.md, order-free use).
    /// </summary>
    public static bool LetsOrderOut(IOperation source, Compilation compilation)
    {
        var current = source;
        // The pairs of a dictionary have distinct keys, until a chain changes the elements.
        var distinctKeys = IsHashOrdered(source.Type, out var sourceType, out _) && IsDictionary(sourceType);
        for (var step = 0; step < 64; step++)
        {
            while (current.Parent is IConversionOperation conversion)
                current = conversion;

            switch (current.Parent)
            {
                case IArgumentOperation argument:
                    switch (ArgumentUse(argument, distinctKeys, compilation))
                    {
                        case Use.OrderFree:
                            return false;
                        case Use.Ordered:
                            return true;
                        case Use.Chain when argument.Parent is { } chain:
                            current = chain;
                            distinctKeys = false;
                            continue;
                        default:
                            return IsEnumerableOutside(current.Type);
                    }
                case IInvocationOperation invocation when invocation.Instance == current:
                    return ReceiverLetsOut(invocation, current.Type, compilation);
                case IPropertyReferenceOperation property when property.Instance == current:
                    return property.Property is { IsIndexer: true, Parameters.Length: 1 } indexer && IsPosition(indexer.Parameters[0].Type);
                case IForEachLoopOperation loop when loop.Collection == current:
                    return true;
                case ISpreadOperation { Parent: ICollectionExpressionOperation collection }:
                    return !KeepsOrderFree(collection, compilation);
                case { } parent when WholeOfAlternative(current, parent) is { } whole:
                    // An alternative of a hash-ordered type is classified with the whole expression.
                    if (IsSource(whole, out _))
                        return false;

                    current = whole;
                    continue;
                case IIsPatternOperation pattern when pattern.Value == current:
                    return HasListPattern(pattern.Pattern);
                case ISwitchExpressionOperation switchExpression when switchExpression.Value == current:
                    return switchExpression.Arms.Any(static arm => HasListPattern(arm.Pattern));
                case ISwitchOperation switchStatement when switchStatement.Value == current:
                    return switchStatement.Cases.SelectMany(static section => section.Clauses).OfType<IPatternCaseClauseOperation>()
                        .Any(static clause => HasListPattern(clause.Pattern));
                default:
                    return IsEnumerableOutside(current.Type);
            }
        }

        return true;
    }

    /// <summary>The conditional, coalescing or switch expression of which <paramref name="current" /> is a result.</summary>
    private static IOperation? WholeOfAlternative(IOperation current, IOperation parent)
    {
        return parent switch
        {
            IConditionalOperation conditional when conditional.Condition != current => conditional,
            ICoalesceOperation coalesce => coalesce,
            ISwitchExpressionArmOperation arm when arm.Value == current => arm.Parent,
            _ => null
        };
    }

    private enum Use
    {
        OrderFree,
        Ordered,
        Chain,
        Passed
    }

    private static Use ArgumentUse(IArgumentOperation argument, bool distinctKeys, Compilation compilation)
    {
        var call = argument.Parent;
        var method = call switch
        {
            IInvocationOperation invocation => invocation.TargetMethod,
            IObjectCreationOperation creation => creation.Constructor,
            _ => null
        };

        if (method is null || argument.Parameter is not { } parameter)
            return Use.Passed;

        var arguments = call is IInvocationOperation called ? called.Arguments : ((IObjectCreationOperation)call!).Arguments;

        // The callee receives a hash-ordered collection, and its own uses are checked where they are.
        if (IsHashOrdered(parameter.Type, out _, out _))
            return Use.OrderFree;

        // Another hash-ordered collection, or the collection's own set algebra and set comparison.
        if (IsHashOrdered(call.Type, out _, out _) && IsImmutableOrFrozen(method.ContainingType)
            || call is IInvocationOperation { Instance: { } receiver }
            && (IsHashOrdered(receiver.Type, out _, out _) || SortedCollections.IsSorted(receiver.Type, out _))
            || method is { Name: "SetEquals" or "IsSubsetOf" or "IsSupersetOf" or "IsProperSubsetOf" or "IsProperSupersetOf" or "Overlaps", ReturnType.SpecialType: SpecialType.System_Boolean })
            return Use.OrderFree;

        // A lookup through an extension method, such as GetValueOrDefault of a dictionary.
        if (method.IsExtensionMethod && parameter.Ordinal == 0 && IsLookup(method.Name))
            return Use.OrderFree;

        // A sorted collection that the call creates sorts by its comparer.
        if (SortedCollections.IsSorted(call.Type, out var sortKey) && SystemTypes.IsDeclaredInSystem(method.ContainingType))
            return SortedCollections.OrdersWithoutCulture(sortKey, SortedCollections.ComparerArgument(arguments), compilation)
                ? Use.OrderFree
                : Use.Ordered;

        return method.ContainingType is { } owner && SystemTypes.IsLinqOperatorClass(owner)
            ? LinqUse(method, parameter, arguments, distinctKeys, compilation)
            : Use.Passed;
    }

    private static Use LinqUse(IMethodSymbol method, IParameterSymbol parameter, ImmutableArray<IArgumentOperation> arguments,
        bool distinctKeys, Compilation compilation)
    {
        var source = parameter.Ordinal == 0;
        switch (method.Name)
        {
            case "Any" or "All" or "Count" or "LongCount" or "Contains" or "Min" or "Max":
                return Use.OrderFree;
            case "Sum":
                return SystemTypes.IsBuiltInIntegralOrDecimal(method.ReturnType) ? Use.OrderFree : Use.Ordered;
            case "Order" or "OrderDescending" when source:
                return SortedCollections.OrdersWithoutCulture(method.TypeArguments[0], SortedCollections.ComparerArgument(arguments), compilation)
                    ? Use.OrderFree
                    : Use.Ordered;
            case "OrderBy" or "OrderByDescending" when source:
                return SelectsDistinctKey(arguments, distinctKeys) && SortedCollections.OrdersWithoutCulture(method.TypeArguments[1],
                    SortedCollections.ComparerArgument(arguments), compilation)
                    ? Use.OrderFree
                    : Use.Ordered;
            case "Select" or "Where" or "SelectMany" when source:
                return method.Parameters.Length >= 2
                       && method.Parameters[1].Type is INamedTypeSymbol { DelegateInvokeMethod.Parameters.Length: 1 }
                    ? Use.Chain
                    : Use.Ordered;
            case "OfType" or "Cast" when source:
                return Use.Chain;
            case "Distinct" when source:
                var comparer = SortedCollections.ComparerArgument(arguments) ?? EqualityComparerArgument(arguments);
                return comparer is null || comparer.ConstantValue is { HasValue: true, Value: null } ? Use.Chain : Use.Ordered;
            // The second sequence of these operators is a set; its order does not reach the result.
            case "Except" or "Intersect" or "ExceptBy" or "IntersectBy" when parameter.Ordinal == 1:
                return Use.OrderFree;
            default:
                return Use.Ordered;
        }
    }

    private static IOperation? EqualityComparerArgument(ImmutableArray<IArgumentOperation> arguments)
    {
        foreach (var argument in arguments)
            if (argument.Parameter is { } parameter
                && MemberSyntax.IsType(parameter.OriginalDefinition.Type, "System.Collections.Generic", "IEqualityComparer"))
                return argument.Value;

        return null;
    }

    /// <summary>
    ///     A key selector written as a lambda that returns its parameter, as the one of <c>orderby name</c>, or, over the
    ///     pairs of a dictionary, the <c>Key</c> of its parameter. Either key differs between two elements.
    /// </summary>
    private static bool SelectsDistinctKey(ImmutableArray<IArgumentOperation> arguments, bool distinctKeys)
    {
        var selector = arguments.FirstOrDefault(static argument => argument.Parameter?.Ordinal == 1)?.Value;
        while (selector is IConversionOperation or IDelegateCreationOperation)
            selector = selector is IConversionOperation conversion ? conversion.Operand : ((IDelegateCreationOperation)selector).Target;

        if (selector is not IAnonymousFunctionOperation { Symbol.Parameters.Length: 1, Body.Operations.Length: 1 } lambda
            || lambda.Body.Operations[0] is not IReturnOperation returned)
            return false;

        var element = lambda.Symbol.Parameters[0];
        return Unwrap(returned.ReturnedValue) switch
        {
            IParameterReferenceOperation reference => SymbolEqualityComparer.Default.Equals(reference.Parameter, element),
            IPropertyReferenceOperation { Property.Name: "Key", Instance: IParameterReferenceOperation reference }
                => distinctKeys && SymbolEqualityComparer.Default.Equals(reference.Parameter, element),
            _ => false
        };
    }

    private static bool IsDictionary(INamedTypeSymbol? collection)
    {
        var outer = collection is { ContainingType: { } owner } && Mutators.IsNestedBuilder(collection) ? owner : collection;
        return outer is { Arity: 2 };
    }

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
            operation = conversion.Operand;

        return operation;
    }

    private static bool ReceiverLetsOut(IInvocationOperation invocation, ITypeSymbol? receiver, Compilation compilation)
    {
        var method = invocation.TargetMethod;
        if (IsHashOrdered(receiver, out _, out _))
            return method.Name is "GetEnumerator" or "CopyTo";

        if (IsLookup(method.Name))
            return false;

        // ImmutableArray<T>.Sort of the keys, values or items of a frozen collection.
        if (method.Name != "Sort" || method.Parameters.Length > 1)
            return true;

        var element = receiver is INamedTypeSymbol { TypeArguments.Length: 1 } named ? named.TypeArguments[0] : null;
        return !SortedCollections.OrdersWithoutCulture(element, SortedCollections.ComparerArgument(invocation.Arguments), compilation);
    }

    /// <summary>Members whose result is the same for every enumeration order: membership, lookup and set comparison.</summary>
    private static bool IsLookup(string name)
    {
        return name is "Contains" or "ContainsKey" or "ContainsValue" or "TryGetValue" or "TryGetKey" or "GetValueOrDefault"
            or "SetEquals" or "IsSubsetOf" or "IsSupersetOf" or "IsProperSubsetOf" or "IsProperSupersetOf" or "Overlaps"
            or "Equals" or "GetHashCode" or "ToString";
    }

    private static bool KeepsOrderFree(ICollectionExpressionOperation collection, Compilation compilation)
    {
        if (IsHashOrdered(collection.Type, out _, out _))
            return true;

        if (!SortedCollections.IsSorted(collection.Type, out var key))
            return false;

        return SortedCollections.OrdersWithoutCulture(key, SortedCollections.ConstructComparer(collection), compilation);
    }

    private static bool HasListPattern(IPatternOperation pattern)
    {
        return pattern.DescendantsAndSelf().Any(static operation => operation is IListPatternOperation);
    }

    private static bool IsPosition(ITypeSymbol type)
    {
        return type.SpecialType == SpecialType.System_Int32 || Mutators.IsSystemType(type, "Index") || Mutators.IsSystemType(type, "Range");
    }

    private static bool IsImmutableOrFrozen(INamedTypeSymbol? type)
    {
        while (type?.ContainingType is { } owner)
            type = owner;

        var ns = type?.ContainingNamespace;
        return Mutators.IsCollectionsChild(ns, "Immutable") || Mutators.IsCollectionsChild(ns, "Frozen");
    }

    /// <summary>A sequence type outside the hash-ordered collections, which keeps the order it receives.</summary>
    private static bool IsEnumerableOutside(ITypeSymbol? type)
    {
        if (type is null || type.SpecialType == SpecialType.System_String || IsHashOrdered(type, out _, out _))
            return false;

        return type.SpecialType == SpecialType.System_Collections_IEnumerable
               || type.AllInterfaces.Any(static candidate => candidate.SpecialType == SpecialType.System_Collections_IEnumerable);
    }
}
