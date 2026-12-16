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

    private ImmutableCollections(
        INamedTypeSymbol? immutableArray,
        ImmutableArray<INamedTypeSymbol> sequences,
        ImmutableArray<INamedTypeSymbol> sets,
        ImmutableArray<INamedTypeSymbol> dictionaries,
        INamedTypeSymbol? enumerableOfT,
        INamedTypeSymbol? readOnlyDictionaryOfKV,
        INamedTypeSymbol? dictionaryOfKV,
        INamedTypeSymbol? equalityComparerOfT) {
        _immutableArray = immutableArray;
        _sequences = sequences;
        _sets = sets;
        _dictionaries = dictionaries;
        _enumerableOfT = enumerableOfT;
        _readOnlyDictionaryOfKV = readOnlyDictionaryOfKV;
        _dictionaryOfKV = dictionaryOfKV;
        _equalityComparerOfT = equalityComparerOfT;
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
            compilation.GetTypeByMetadataName("System.Collections.Generic.EqualityComparer`1"));
    }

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

    public bool IsDefaultEqualityComparer(IOperation? instance) =>
        _equalityComparerOfT is not null &&
        instance is IPropertyReferenceOperation { Property.Name: "Default", Member.ContainingType: INamedTypeSymbol comparerType } &&
        SymbolEqualityComparer.Default.Equals(comparerType.OriginalDefinition, _equalityComparerOfT);

    public bool IsCompatibleOther(ImmutableCollectionKind kind, INamedTypeSymbol immutableType, ITypeSymbol? otherType) {
        var other = UnwrapNullable(otherType);
        if (other is null) {
            return false;
        }

        if (kind is ImmutableCollectionKind.ImmutableArray or ImmutableCollectionKind.Sequence or ImmutableCollectionKind.Set) {
            if (immutableType.TypeArguments.Length != 1 || _enumerableOfT is null) {
                return false;
            }

            var expectedEnumerable = _enumerableOfT.Construct(immutableType.TypeArguments[0]);
            return SyntaxFacts.Implements(other, expectedEnumerable);
        }

        if (kind == ImmutableCollectionKind.Dictionary) {
            if (immutableType.TypeArguments.Length != 2) {
                return false;
            }

            if (_readOnlyDictionaryOfKV is not null &&
                SyntaxFacts.Implements(other, _readOnlyDictionaryOfKV.Construct(immutableType.TypeArguments[0], immutableType.TypeArguments[1]))) {
                return true;
            }

            if (_dictionaryOfKV is not null &&
                SyntaxFacts.Implements(other, _dictionaryOfKV.Construct(immutableType.TypeArguments[0], immutableType.TypeArguments[1]))) {
                return true;
            }
        }

        return false;
    }

    public static string ComparisonFix(ImmutableCollectionKind kind) => kind switch {
        ImmutableCollectionKind.ImmutableArray => "compare elements with SequenceEqual (or AsSpan().SequenceEqual)",
        ImmutableCollectionKind.Sequence => "compare elements with SequenceEqual",
        ImmutableCollectionKind.Set => "compare elements with SetEquals",
        ImmutableCollectionKind.Dictionary => "compare Count and each key-value entry",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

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
