using Microsoft.CodeAnalysis;

namespace Ward.Functional;

/// <summary>Classifies framework types: the numeric kinds, the LINQ operator classes and the System namespaces.</summary>
internal static class SystemTypes
{
    /// <summary>The type argument of <c>Nullable&lt;T&gt;</c>, or the type itself.</summary>
    public static ITypeSymbol? UnderlyingType(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;
    }

    /// <summary>The built-in integral types, <c>char</c> and the native integers, also inside <c>Nullable&lt;T&gt;</c>.</summary>
    public static bool IsBuiltInIntegral(ITypeSymbol? type)
    {
        return UnderlyingType(type)?.SpecialType is SpecialType.System_SByte or SpecialType.System_Byte
            or SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32
            or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
            or SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Char;
    }

    public static bool IsDecimal(ITypeSymbol? type)
    {
        return UnderlyingType(type)?.SpecialType == SpecialType.System_Decimal;
    }

    /// <summary>The built-in integral types and <c>decimal</c>, also inside <c>Nullable&lt;T&gt;</c>.</summary>
    public static bool IsBuiltInIntegralOrDecimal(ITypeSymbol? type)
    {
        return IsBuiltInIntegral(type) || IsDecimal(type);
    }

    /// <summary>The unsigned integral types, <c>char</c> and <c>UInt128</c>, also inside <c>Nullable&lt;T&gt;</c>.</summary>
    public static bool IsUnsigned(ITypeSymbol? type)
    {
        var underlying = UnderlyingType(type);
        return underlying?.SpecialType is SpecialType.System_Byte or SpecialType.System_UInt16 or SpecialType.System_UInt32
                   or SpecialType.System_UInt64 or SpecialType.System_UIntPtr or SpecialType.System_Char
               || Mutators.IsSystemType(underlying, "UInt128");
    }

    /// <summary><c>Int128</c>, <c>UInt128</c> and <c>System.Numerics.BigInteger</c>.</summary>
    public static bool IsWideInteger(ITypeSymbol? type)
    {
        return Mutators.IsSystemType(type, "Int128") || Mutators.IsSystemType(type, "UInt128")
               || type is { Name: "BigInteger", ContainingType: null, ContainingNamespace: { Name: "Numerics" } numerics }
               && IsSystemNamespace(numerics.ContainingNamespace);
    }

    /// <summary>
    ///     The types whose division and remainder fail on a zero divisor: the built-in integral types,
    ///     <c>decimal</c> and the wide integers, also inside <c>Nullable&lt;T&gt;</c>.
    /// </summary>
    public static bool HasIntegerDivision(ITypeSymbol? type)
    {
        return IsBuiltInIntegralOrDecimal(type) || IsWideInteger(UnderlyingType(type));
    }

    /// <summary><c>System.Linq.Enumerable</c> or <c>System.Linq.ImmutableArrayExtensions</c>, or a type nested in one.</summary>
    public static bool IsLinqOperatorClass(INamedTypeSymbol type)
    {
        var outermost = type;
        while (outermost.ContainingType is { } owner)
            outermost = owner;

        return outermost.MetadataName is "Enumerable" or "ImmutableArrayExtensions"
               && outermost.ContainingNamespace is { Name: "Linq" } linq
               && IsSystemNamespace(linq.ContainingNamespace);
    }

    /// <summary>True for a type declared in <c>System</c> or a namespace below it.</summary>
    public static bool IsDeclaredInSystem(ITypeSymbol? type)
    {
        var ns = type?.ContainingNamespace;
        while (ns is { ContainingNamespace.IsGlobalNamespace: false })
            ns = ns.ContainingNamespace;

        return IsSystemNamespace(ns);
    }

    /// <summary>True for the top-level type <paramref name="name" /> with <paramref name="arity" /> in namespace <paramref name="ns" />.</summary>
    public static bool IsNamed(ITypeSymbol? type, string ns, string name, int arity = 0)
    {
        return type is INamedTypeSymbol { ContainingType: null } named && named.Name == name && named.Arity == arity
               && named.ContainingNamespace?.ToDisplayString() == ns;
    }

    public static bool IsSystemNamespace(INamespaceSymbol? ns)
    {
        return ns is { Name: "System", ContainingNamespace.IsGlobalNamespace: true };
    }
}
