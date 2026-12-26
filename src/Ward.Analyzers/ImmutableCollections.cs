namespace Ward;

internal enum ImmutableCollectionKind {
    ImmutableArray,
    Sequence,
    Set,
    Dictionary,
}

/// <summary>
/// Shared lookup for the System.Collections.Immutable types that compare references rather than elements
/// (WD6001 direct comparisons, WD6002 record members).
/// </summary>
internal sealed class ImmutableCollections {
    private readonly INamedTypeSymbol? _immutableArray;
    private readonly ImmutableArray<INamedTypeSymbol> _sequences;
    private readonly ImmutableArray<INamedTypeSymbol> _sets;
    private readonly ImmutableArray<INamedTypeSymbol> _dictionaries;
    private readonly INamedTypeSymbol? _enumerableOfT;
    private readonly INamedTypeSymbol? _readOnlyDictionaryOfKV;
    private readonly INamedTypeSymbol? _dictionaryOfKV;
    private readonly INamedTypeSymbol? _equalityComparerOfT;
    private readonly INamedTypeSymbol? _equatableOfT;

    private ImmutableCollections(
        INamedTypeSymbol? immutableArray,
        ImmutableArray<INamedTypeSymbol> sequences,
        ImmutableArray<INamedTypeSymbol> sets,
        ImmutableArray<INamedTypeSymbol> dictionaries,
        INamedTypeSymbol? enumerableOfT,
        INamedTypeSymbol? readOnlyDictionaryOfKV,
        INamedTypeSymbol? dictionaryOfKV,
        INamedTypeSymbol? equalityComparerOfT,
        INamedTypeSymbol? equatableOfT) {
        _immutableArray = immutableArray;
        _sequences = sequences;
        _sets = sets;
        _dictionaries = dictionaries;
        _enumerableOfT = enumerableOfT;
        _readOnlyDictionaryOfKV = readOnlyDictionaryOfKV;
        _dictionaryOfKV = dictionaryOfKV;
        _equalityComparerOfT = equalityComparerOfT;
        _equatableOfT = equatableOfT;
    }

    public static ImmutableCollections? TryCreate(Compilation compilation) {
        var immutableArray = compilation.GetTypeByMetadataName("System.Collections.Immutable.ImmutableArray`1");
        var sequences = Collect(
            compilation,
            "System.Collections.Immutable.ImmutableList`1",
            "System.Collections.Immutable.IImmutableList`1",
            "System.Collections.Immutable.ImmutableQueue`1",
            "System.Collections.Immutable.IImmutableQueue`1",
            "System.Collections.Immutable.ImmutableStack`1",
            "System.Collections.Immutable.IImmutableStack`1");
        var sets = Collect(
            compilation,
            "System.Collections.Immutable.ImmutableHashSet`1",
            "System.Collections.Immutable.ImmutableSortedSet`1",
            "System.Collections.Immutable.IImmutableSet`1");
        var dictionaries = Collect(
            compilation,
            "System.Collections.Immutable.ImmutableDictionary`2",
            "System.Collections.Immutable.ImmutableSortedDictionary`2",
            "System.Collections.Immutable.IImmutableDictionary`2");

        if (immutableArray is null && sequences.IsEmpty && sets.IsEmpty && dictionaries.IsEmpty) {
            return null;
        }

        var enumerableOfT = compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
        return new ImmutableCollections(
            immutableArray,
            sequences,
            sets,
            dictionaries,
            enumerableOfT.TypeKind == TypeKind.Error ? null : enumerableOfT,
            compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyDictionary`2"),
            compilation.GetTypeByMetadataName("System.Collections.Generic.IDictionary`2"),
            compilation.GetTypeByMetadataName("System.Collections.Generic.EqualityComparer`1"),
            compilation.GetTypeByMetadataName("System.IEquatable`1"));
    }

    public bool IsImmutableArray(ITypeSymbol? type) =>
        _immutableArray is not null &&
        UnwrapNullable(type) is INamedTypeSymbol named &&
        SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _immutableArray);

    public bool TryClassify(ITypeSymbol? type, out ImmutableCollectionKind kind, out INamedTypeSymbol namedType) {
        if (UnwrapNullable(type) is INamedTypeSymbol named) {
            var definition = named.OriginalDefinition;
            if (_immutableArray is not null && SymbolEqualityComparer.Default.Equals(definition, _immutableArray)) {
                kind = ImmutableCollectionKind.ImmutableArray;
                namedType = named;
                return true;
            }

            if (Contains(definition, _sequences)) {
                kind = ImmutableCollectionKind.Sequence;
                namedType = named;
                return true;
            }

            if (Contains(definition, _sets)) {
                kind = ImmutableCollectionKind.Set;
                namedType = named;
                return true;
            }

            if (Contains(definition, _dictionaries)) {
                kind = ImmutableCollectionKind.Dictionary;
                namedType = named;
                return true;
            }
        }

        kind = default;
        namedType = null!;
        return false;
    }

    /// <summary>
    /// Whether a 1-parameter `Equals` method performs reference equality (rather than a user-defined override
    /// or overload on a value-equatable wrapper such as `EquatableArray&lt;T&gt;`).
    /// </summary>
    public bool IsReferenceEqualityMethod(IMethodSymbol method) {
        var containing = method.ContainingType;
        if (containing.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType) {
            return true;
        }

        var definition = containing.OriginalDefinition;
        if (definition.SpecialType == SpecialType.System_Nullable_T) {
            return true;
        }

        if (_immutableArray is not null && SymbolEqualityComparer.Default.Equals(definition, _immutableArray)) {
            return true;
        }

        return IsEquatableOfImmutableArray(containing);
    }

    public bool IsEquatableOfImmutableArray(ITypeSymbol? type) =>
        _equatableOfT is not null &&
        type is INamedTypeSymbol named &&
        SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _equatableOfT) &&
        named.TypeArguments.Length == 1 &&
        IsImmutableArray(named.TypeArguments[0]);

    public bool IsDefaultEqualityComparer(IOperation? instance) {
        if (_equalityComparerOfT is null || instance is null) {
            return false;
        }

        var current = instance;
        while (true) {
            if (current is IParenthesizedOperation parenthesized) {
                current = parenthesized.Operand;
            } else if (current is IConversionOperation { Conversion.IsUserDefined: false } conversion) {
                current = conversion.Operand;
            } else {
                break;
            }
        }

        return current is IPropertyReferenceOperation { Property.Name: "Default", Property.ContainingType: INamedTypeSymbol comparerType } &&
               SymbolEqualityComparer.Default.Equals(comparerType.OriginalDefinition, _equalityComparerOfT);
    }

    public bool IsCompatibleOther(Compilation compilation, ImmutableCollectionKind kind, INamedTypeSymbol immutableType, ITypeSymbol? otherType) {
        var other = UnwrapNullable(otherType);
        if (other is null) {
            return false;
        }

        if (kind is ImmutableCollectionKind.ImmutableArray or ImmutableCollectionKind.Sequence or ImmutableCollectionKind.Set) {
            if (_enumerableOfT is null) {
                return false;
            }

            if (ImplementsCovariantEnumerable(compilation, other, immutableType.TypeArguments[0])) {
                return true;
            }

            // Symmetric covariance when the non-immutable side has a broader element type, e.g.
            // ImmutableList<string>.Equals(object[]).
            return HasCovariantBaseEnumerable(compilation, other, immutableType.TypeArguments[0]);
        }

        var keyType = immutableType.TypeArguments[0];
        var valueType = immutableType.TypeArguments[1];
        if (_readOnlyDictionaryOfKV is not null &&
            SyntaxFacts.Implements(other, _readOnlyDictionaryOfKV.Construct(keyType, valueType))) {
            return true;
        }

        return _dictionaryOfKV is not null &&
               SyntaxFacts.Implements(other, _dictionaryOfKV.Construct(keyType, valueType));
    }

    public static bool IsNullableValueType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    public static string ComparisonFix(ImmutableCollectionKind kind, bool nullableArray) => kind switch {
        ImmutableCollectionKind.ImmutableArray when nullableArray => "unwrap the nullable array and compare elements with SequenceEqual (or AsSpan().SequenceEqual)",
        ImmutableCollectionKind.ImmutableArray => "compare elements with SequenceEqual (or AsSpan().SequenceEqual)",
        ImmutableCollectionKind.Sequence when nullableArray => "unwrap the nullable array and compare elements with SequenceEqual",
        ImmutableCollectionKind.Sequence => "compare elements with SequenceEqual",
        ImmutableCollectionKind.Set when nullableArray => "unwrap the nullable array and compare elements with SetEquals",
        ImmutableCollectionKind.Set => "compare elements with SetEquals",
        ImmutableCollectionKind.Dictionary => "compare Count and each key-value entry",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private bool ImplementsCovariantEnumerable(Compilation compilation, ITypeSymbol candidate, ITypeSymbol expectedElement) {
        if (MatchesEnumerable(compilation, candidate, expectedElement)) {
            return true;
        }

        foreach (var iface in candidate.AllInterfaces) {
            if (MatchesEnumerable(compilation, iface, expectedElement)) {
                return true;
            }
        }

        return false;
    }

    private bool HasCovariantBaseEnumerable(Compilation compilation, ITypeSymbol candidate, ITypeSymbol immutableElement) {
        if (MatchesReverseEnumerable(compilation, candidate, immutableElement)) {
            return true;
        }

        foreach (var iface in candidate.AllInterfaces) {
            if (MatchesReverseEnumerable(compilation, iface, immutableElement)) {
                return true;
            }
        }

        return false;
    }

    private bool MatchesReverseEnumerable(Compilation compilation, ITypeSymbol type, ITypeSymbol immutableElement) {
        if (type is not INamedTypeSymbol named ||
            !SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _enumerableOfT)) {
            return false;
        }

        var otherElement = named.TypeArguments[0];
        if (SymbolEqualityComparer.Default.Equals(immutableElement, otherElement)) {
            return true;
        }

        var conversion = compilation.ClassifyCommonConversion(immutableElement, otherElement);
        return conversion.IsIdentity || (conversion.IsImplicit && conversion.IsReference);
    }

    private bool MatchesEnumerable(Compilation compilation, ITypeSymbol type, ITypeSymbol expectedElement) {
        if (type is not INamedTypeSymbol named ||
            !SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _enumerableOfT)) {
            return false;
        }

        var element = named.TypeArguments[0];
        if (SymbolEqualityComparer.Default.Equals(element, expectedElement)) {
            return true;
        }

        var conversion = compilation.ClassifyCommonConversion(element, expectedElement);
        return conversion.IsIdentity || (conversion.IsImplicit && conversion.IsReference);
    }

    private static ITypeSymbol? UnwrapNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } nullable
            ? nullable.TypeArguments[0]
            : type;

    private static ImmutableArray<INamedTypeSymbol> Collect(Compilation compilation, params string[] metadataNames) {
        var builder = ImmutableArray.CreateBuilder<INamedTypeSymbol>(metadataNames.Length);
        foreach (var name in metadataNames) {
            if (compilation.GetTypeByMetadataName(name) is { } symbol) {
                builder.Add(symbol);
            }
        }

        return builder.ToImmutable();
    }

    private static bool Contains(INamedTypeSymbol definition, ImmutableArray<INamedTypeSymbol> candidates) {
        foreach (var candidate in candidates) {
            if (SymbolEqualityComparer.Default.Equals(definition, candidate)) {
                return true;
            }
        }

        return false;
    }
}
