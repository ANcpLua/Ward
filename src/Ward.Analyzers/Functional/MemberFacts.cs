using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     The facts of the precondition grammar (docs/model/purity.md, "The member table"). A fact is decided at analysis time from
///     the use: its type arguments, the nullable state of an argument, or the value of a constant argument. A fact that
///     the use does not prove is unknown to the guard, so it never excuses a use.
/// </summary>
internal static class MemberFacts
{
    public static readonly ImmutableHashSet<string> Names =
        ImmutableHashSet.Create("comparable", "nullable", "floating", "vector", "real", "comparer", "culturefree", "exact", "nullvalue", "nonempty", "format",
            "composite", "invariant", "distinct", "samevalue", "zonefree", "zoned", "dated", "replacing", "empty", "address");

    // The static encodings whose fallbacks replace invalid input. Each instance is read-only, so its fallbacks stay
    // replacement fallbacks (measured 2026-12-01 with SDK 11.0.100, docs/model/purity.md, "The member table").
    private static readonly ImmutableHashSet<string> ReplacingEncodings =
        ImmutableHashSet.Create(StringComparer.Ordinal, "UTF8", "Unicode", "BigEndianUnicode", "UTF32", "ASCII", "Latin1");

    public static bool Holds(Precondition.Fact fact, MemberUse use)
    {
        var compilation = use.Operation.SemanticModel?.Compilation;
        if (compilation is null || fact.Arguments.IsEmpty)
            return false;

        var first = fact.Arguments[0];
        return fact.Name switch
        {
            "comparable" => TypeArgument(use.Member, first) is { } comparable && IsComparable(comparable, compilation, 0),
            "nullable" => TypeArgument(use.Member, first) is { } type && HoldsNull(type),
            "floating" => TypeArgument(use.Member, first) is { } number && IsBinaryFloatingPoint(number),
            "vector" => TypeArgument(use.Member, first) is { } element && IsVectorElement(element),
            "real" => TypeArgument(use.Member, first) is { } source && !IsNarrowComplex(source),
            "comparer" => use.Argument(first) is { } value && IsOwnComparer(value),
            "culturefree" => use.Argument(first) is { } defaultComparer && IsCultureFreeDefaultComparer(defaultComparer),
            "exact" => IsExactArrayArgument(use, first, compilation),
            "nullvalue" => IsNullArgument(use, first),
            "nonempty" => use.Argument(first) is { } text
                          && FormatFacts.Text(text).ConstantValue is { HasValue: true, Value: string { Length: > 0 } },
            "invariant" => use.Argument(first) is { } provider && IsInvariantProvider(provider),
            "replacing" => use.Value(first) is { } encoding && IsReplacingEncoding(encoding),
            "empty" => use.Value(first) is { } collection && IsEmptyInstance(collection),
            "format" => use.Argument(first) is { } format && FormatFacts.Accepts(use.Member.ContainingType, format),
            "composite" => FormatFacts.FormatsArguments(use, first),
            "distinct" => DistinctKeys.Holds(use, fact.Arguments),
            "samevalue" => DistinctKeys.SameValueHolds(use, fact.Arguments),
            "zonefree" or "zoned" or "dated" => use.Argument(first) is { } dateFormat
                                                && FormatFacts.DescribesDate(dateFormat, fact.Name, use.Member.Name == "ToString"),
            "address" => IsSafeAddress(use, fact.Arguments),
            _ => false
        };
    }

    /// <summary>
    ///     <c>Comparer&lt;T&gt;.Default</c> of a type whose default order reads no culture: the numeric types, <c>bool</c>,
    ///     <c>char</c>, enums, <c>Guid</c>, the date and time types, <c>Rune</c>, and <c>Nullable&lt;T&gt;</c> and
    ///     <c>ValueTuple</c> of these (measured 2026-12-05 with SDK 11.0.100 under de-DE and sv-SE, where
    ///     <c>Comparer&lt;string&gt;.Default</c> orders "ä" and "z" both ways).
    /// </summary>
    private static bool IsCultureFreeDefaultComparer(IOperation value)
    {
        return Strip(value) is IPropertyReferenceOperation { Instance: null, Property: { Name: "Default", ContainingType: { } comparer } }
               && SystemTypes.IsNamed(comparer, "System.Collections.Generic", "Comparer", 1)
               && OrdersWithoutCulture(comparer.TypeArguments[0], 0);
    }

    private static bool OrdersWithoutCulture(ITypeSymbol type, int depth)
    {
        if (depth > 8)
            return false;

        if (type.TypeKind == TypeKind.Enum)
            return true;

        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Char:
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_IntPtr:
            case SpecialType.System_UIntPtr:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
            case SpecialType.System_DateTime:
                return true;
        }

        if (type is not INamedTypeSymbol named)
            return false;

        if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            return OrdersWithoutCulture(named.TypeArguments[0], depth + 1);

        if (named.IsTupleType)
        {
            foreach (var element in named.TupleElements)
                if (!OrdersWithoutCulture(element.Type, depth + 1))
                    return false;

            return true;
        }

        return named is { ContainingType: null, Arity: 0 }
               && (SystemTypes.IsSystemNamespace(named.ContainingNamespace)
                   && named.Name is "Guid" or "DateTimeOffset" or "TimeSpan" or "DateOnly" or "TimeOnly" or "Int128" or "UInt128" or "Half"
                   || SystemTypes.IsNamed(named, "System.Text", "Rune")
                   || SystemTypes.IsNamed(named, "System.Numerics", "BigInteger")
                   || SystemTypes.IsNamed(named, "System.Numerics", "BFloat16")
                   || SystemTypes.IsNamed(named, "System.Numerics", "Decimal32")
                   || SystemTypes.IsNamed(named, "System.Numerics", "Decimal64")
                   || SystemTypes.IsNamed(named, "System.Numerics", "Decimal128")
                   || SystemTypes.IsNamed(named, "System.Runtime.InteropServices", "NFloat"));
    }

    // exact(p): the array or ArraySegment<T> that p (or this) receives is backed by an array of exactly that element
    // type at run time (PartialUseGuards.IsExactArray / IsExactArraySegment).
    private static bool IsExactArrayArgument(MemberUse use, string name, Compilation compilation)
    {
        if (name == "this")
            return use.Member.ContainingType is { } owner
                   && IsExactSegment(use.Operation, use.Value("this"), owner, compilation);

        if (use.Member is not IMethodSymbol method || use.Argument(name) is not { } value)
            return false;

        foreach (var parameter in method.Parameters)
            if (parameter.Name == name)
                return parameter.Type is IArrayTypeSymbol required
                    ? PartialUseGuards.IsExactArray(use.Operation, value, required)
                    : IsExactSegment(use.Operation, value, parameter.Type, compilation);

        return false;
    }

    // nullvalue(p): the argument for p is null at run time, which passes the element type check of every array: the
    // null constant through any conversion, or default of the parameter's own type (null, or a value of a value type,
    // whose array admits no derived array). A default converted to the parameter's type, as a boxed default(int), is a
    // value.
    private static bool IsNullArgument(MemberUse use, string name)
    {
        if (use.Argument(name) is not { } value)
            return false;

        var stripped = Strip(value);
        if (stripped.ConstantValue is { HasValue: true, Value: null })
            return true;

        if (stripped is not IDefaultValueOperation { Type: { } type })
            return false;

        ITypeSymbol? targetType = null;
        if (use.Member is IPropertySymbol property && name == "value")
            targetType = property.Type;
        else if (use.Member is IMethodSymbol method)
            foreach (var parameter in method.Parameters)
                if (parameter.Name == name)
                {
                    targetType = parameter.Type;
                    break;
                }

        return targetType is not null
               && (SymbolEqualityComparer.Default.Equals(type, targetType)
                   || targetType.IsReferenceType
                      && type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T });
    }

    private static bool IsExactSegment(IOperation use, IOperation? segment, ITypeSymbol type, Compilation compilation)
    {
        return type is INamedTypeSymbol { TypeArguments.Length: 1 } named
               && SystemTypes.IsNamed(named, "System", "ArraySegment", 1)
               && (segment is not null
                   ? PartialUseGuards.IsExactArraySegment(use, segment, named.TypeArguments[0], compilation)
                   : PartialUseGuards.AdmitsNoDerivedArray(named.TypeArguments[0]));
    }

    /// <summary>
    ///     A type that <c>Vector&lt;T&gt;</c> supports: the integral types, <c>nint</c>, <c>nuint</c>, <c>float</c> and
    ///     <c>double</c>. Any other element type throws <c>NotSupportedException</c> (measured 2026-12-05 with SDK 11.0.100
    ///     through <c>Vector&lt;T&gt;.IsSupported</c>, <c>Vector&lt;decimal&gt;</c> and <c>Vector&lt;char&gt;</c>).
    /// </summary>
    private static bool IsVectorElement(ITypeSymbol type)
    {
        return type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16
            or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
            or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr or SpecialType.System_Single
            or SpecialType.System_Double;
    }

    /// <summary>
    ///     <c>float</c> or <c>double</c>: a division by zero gives an infinity or NaN and throws nothing (measured
    ///     2026-12-05 with SDK 11.0.100 on <c>Vector&lt;float&gt;</c> and <c>Vector&lt;double&gt;</c>).
    /// </summary>
    private static bool IsBinaryFloatingPoint(ITypeSymbol type)
    {
        return type.SpecialType is SpecialType.System_Single or SpecialType.System_Double;
    }

    // real(T): double.CreateChecked from a Complex<U> whose parts are narrower than double throws OverflowException for
    // a value with an imaginary part, while Complex and Complex<double> give NaN (measured 2026-12-05 with SDK 11.0.100,
    // MemberTableRuntimeTests.DoubleFromComplex_Measure). A type parameter is trusted, as the INumberBase conversions are
    // (docs/BOUNDARIES.md).
    private static bool IsNarrowComplex(ITypeSymbol type)
    {
        return SystemTypes.IsNamed(type, "System.Numerics", "Complex", 1)
               && ((INamedTypeSymbol)type).TypeArguments[0].SpecialType != SpecialType.System_Double;
    }

    /// <summary>The type argument for the type parameter <paramref name="name" /> of the member or of a type around it.</summary>
    private static ITypeSymbol? TypeArgument(ISymbol member, string name)
    {
        if (member is IMethodSymbol method)
            for (var index = 0; index < method.TypeParameters.Length && index < method.TypeArguments.Length; index++)
                if (method.TypeParameters[index].Name == name)
                    return method.TypeArguments[index];

        for (var type = member.ContainingType; type is not null; type = type.ContainingType)
            for (var index = 0; index < type.TypeParameters.Length && index < type.TypeArguments.Length; index++)
                if (type.TypeParameters[index].Name == name)
                    return type.TypeArguments[index];

        return null;
    }

    /// <summary>
    ///     <c>Comparer&lt;T&gt;.Default</c> compares two values of the type without failing: the type converts implicitly to
    ///     <c>IComparable&lt;T&gt;</c> (its own interface, a constraint, or <c>IComparable&lt;Base&gt;</c> through the
    ///     contravariance of <c>IComparable&lt;in T&gt;</c>) or, outside type parameters, to <c>IComparable</c>; an enum;
    ///     <c>Nullable&lt;T&gt;</c> or a <c>ValueTuple</c> whose type arguments are comparable, since these compare their
    ///     parts with the default comparer; a <c>Tuple</c> whose parts are also comparable as objects, since it compares
    ///     them through <c>Comparer&lt;object&gt;</c>. An interface, <c>object</c>, <c>dynamic</c>, <c>System.Enum</c> and
    ///     <c>System.ValueType</c> can hold values of unrelated types and are not comparable. A type parameter is judged by
    ///     its <c>IComparable&lt;T&gt;</c> constraint, so <c>T : IComparable</c> alone, which <c>System.Enum</c> meets, is not.
    /// </summary>
    private static bool IsComparable(ITypeSymbol type, Compilation compilation, int depth)
    {
        if (depth > 8)
            return false;

        if (type is INamedTypeSymbol named)
        {
            if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                return IsComparable(named.TypeArguments[0], compilation, depth + 1);

            var system = named.ContainingType is null && SystemTypes.IsSystemNamespace(named.ContainingNamespace);
            if (named.IsTupleType || system && named.Name == "ValueTuple")
            {
                var parts = named.IsTupleType ? named.TupleUnderlyingType?.TypeArguments ?? named.TypeArguments : named.TypeArguments;
                foreach (var part in parts)
                    if (!IsComparable(part, compilation, depth + 1))
                        return false;

                return !parts.IsEmpty;
            }

            if (system && named.Name == "Tuple")
            {
                foreach (var part in named.TypeArguments)
                    if (!IsComparable(part, compilation, depth + 1) || !ComparableAsObject(part, compilation))
                        return false;

                return !named.TypeArguments.IsEmpty;
            }

            if (named.TypeKind == TypeKind.Enum)
                return true;
        }

        if (type.TypeKind is TypeKind.Interface or TypeKind.Error or TypeKind.Dynamic
            || type.SpecialType is SpecialType.System_Object or SpecialType.System_Enum or SpecialType.System_ValueType)
            return false;

        // The implicit conversion covers the interfaces of a type, the constraints of a type parameter, and the
        // contravariance of IComparable<in T>, as in Derived : Base, Base : IComparable<Base>.
        return compilation.GetTypeByMetadataName("System.IComparable`1") is { } generic && Converts(compilation, type, generic.Construct(type))
               || type.TypeKind != TypeKind.TypeParameter && ComparableAsObject(type, compilation);
    }

    // Comparer<object> needs the non-generic IComparable of the value; a Nullable<T> boxes to its value.
    private static bool ComparableAsObject(ITypeSymbol type, Compilation compilation)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];

        return type.TypeKind is not (TypeKind.Interface or TypeKind.TypeParameter or TypeKind.Dynamic)
               && type.SpecialType is not (SpecialType.System_Object or SpecialType.System_Enum or SpecialType.System_ValueType)
               && compilation.GetTypeByMetadataName("System.IComparable") is { } plain && Converts(compilation, type, plain);
    }

    private static bool Converts(Compilation compilation, ITypeSymbol source, ITypeSymbol destination)
    {
        return compilation.ClassifyCommonConversion(source, destination) is { Exists: true, IsImplicit: true, IsUserDefined: false };
    }

    /// <summary><c>default(T)</c> is null: a reference type, or <c>Nullable&lt;T&gt;</c>.</summary>
    private static bool HoldsNull(ITypeSymbol type)
    {
        return type.IsReferenceType || type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
    }

    /// <summary>
    ///     A comparer that orders the values itself: not null, as a constant other than null, a new object, or by its
    ///     nullable flow state; and not <c>Comparer&lt;T&gt;.Default</c>, which needs the values to be comparable. The
    ///     non-generic <c>Comparer.Default</c> and <c>Comparer.DefaultInvariant</c> are static fields (not properties),
    ///     so they count as comparers here: <c>Comparer.Default</c> reports at its own <c>hidden(culture)</c> row and
    ///     <c>Comparer.DefaultInvariant</c> reads no culture.
    /// </summary>
    private static bool IsOwnComparer(IOperation value)
    {
        var stripped = Strip(value);
        if (stripped is IPropertyReferenceOperation { Instance: null, Property: { Name: "Default" } property }
            && SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "Comparer", 1))
            return false;

        if (stripped.ConstantValue.HasValue)
            return stripped.ConstantValue.Value is not null;

        if (stripped is IObjectCreationOperation or IAnonymousObjectCreationOperation)
            return true;

        return value.SemanticModel is { } model
               && model.GetTypeInfo(stripped.Syntax).Nullability.FlowState == NullableFlowState.NotNull;
    }

    /// <summary>
    ///     <c>CultureInfo.InvariantCulture</c>. <c>NumberFormatInfo.InvariantInfo</c> and <c>DateTimeFormatInfo.InvariantInfo</c>
    ///     each answer for one kind of formatting and let the other fall back to the current culture, so they do not count.
    /// </summary>
    public static bool IsInvariantProvider(IOperation value)
    {
        return Strip(value) is IPropertyReferenceOperation { Instance: null, Property: { Name: "InvariantCulture" } property }
               && SystemTypes.IsNamed(property.ContainingType, "System.Globalization", "CultureInfo");
    }

    /// <summary>
    ///     One of the static encodings <c>Encoding.UTF8</c>, <c>Unicode</c>, <c>BigEndianUnicode</c>, <c>UTF32</c>,
    ///     <c>ASCII</c> and <c>Latin1</c>: they decode invalid bytes and encode unpaired surrogates or unmappable characters
    ///     to replacement characters instead of throwing, and they are read-only, so their fallbacks stay that way. An
    ///     encoding in a variable or field, or one created with <c>new</c>, can carry an exception fallback.
    /// </summary>
    private static bool IsReplacingEncoding(IOperation value)
    {
        return Strip(value) is IPropertyReferenceOperation { Instance: null, Property: { } property }
               && ReplacingEncodings.Contains(property.Name)
               && SystemTypes.IsNamed(property.ContainingType, "System.Text", "Encoding");
    }

    /// <summary>
    ///     The static <c>Empty</c> of an immutable or frozen collection, as the call writes it:
    ///     <c>ImmutableSortedDictionary&lt;string, int&gt;.Empty</c>. It holds no elements, so a member whose failure needs
    ///     elements, such as <c>WithComparers</c> with keys that collide under the new comparer, has nothing to fail on. A
    ///     collection in a variable, field or parameter, or one that a call such as <c>Empty.Add</c> returns, can hold
    ///     elements.
    /// </summary>
    private static bool IsEmptyInstance(IOperation value)
    {
        if (Strip(value) is not ((IFieldReferenceOperation or IPropertyReferenceOperation { Property.Parameters.IsEmpty: true })
            and IMemberReferenceOperation { Instance: null, Member: { Name: "Empty", ContainingType: { } collection } member }))
            return false;

        var type = member switch
        {
            IFieldSymbol field => field.Type,
            IPropertySymbol property => property.Type,
            _ => null
        };

        return SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, collection.OriginalDefinition)
               && collection.ContainingNamespace?.ToDisplayString() is "System.Collections.Immutable" or "System.Collections.Frozen";
    }

    /// <summary>
    ///     A constant URI string that reads neither the platform's path rules nor a registered scheme parser
    ///     (<see cref="ConstantMembers.IsSafeAddress" />). With one argument (such as the <c>UriCreationOptions</c>
    ///     overload of <c>Uri.TryCreate</c>), the string is checked with <see cref="UriKind.Absolute" />.
    /// </summary>
    private static bool IsSafeAddress(MemberUse use, ImmutableArray<string> arguments)
    {
        if (use.Argument(arguments[0]) is not { } rawText
            || FormatFacts.Text(rawText).ConstantValue is not { HasValue: true, Value: string text })
            return false;

        UriKind kind;
        if (arguments.Length == 2)
        {
            if (use.Argument(arguments[1]) is not { } rawKind
                || Strip(rawKind).ConstantValue is not { HasValue: true, Value: int numeric }
                || numeric is < 0 or > 2)
                return false;

            kind = (UriKind)numeric;
        }
        else
        {
            kind = UriKind.Absolute;
        }

        return ConstantMembers.IsSafeAddress(text, kind);
    }

    /// <summary>The operand behind parentheses and conversions without an operator method.</summary>
    public static IOperation Strip(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation { OperatorMethod: null, IsTryCast: false } conversion:
                    operation = conversion.Operand;
                    break;
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    break;
                default:
                    return operation;
            }
        }
    }
}
