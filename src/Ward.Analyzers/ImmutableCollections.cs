namespace Ward;

internal enum ImmutableCollectionKind {
    None,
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
    private readonly ImmutableArray<INamedTypeSymbol> _sequences;
    private readonly ImmutableArray<INamedTypeSymbol> _sets;
    private readonly ImmutableArray<INamedTypeSymbol> _dictionaries;

    public INamedTypeSymbol? ImmutableArrayOfT { get; }
    public INamedTypeSymbol? EnumerableOfT { get; }
    public INamedTypeSymbol? ReadOnlyDictionaryOfKV { get; }
    public INamedTypeSymbol? DictionaryOfKV { get; }
    public INamedTypeSymbol? EqualityComparerOfT { get; }

    private ImmutableCollections(
        INamedTypeSymbol? immutableArray,
        ImmutableArray<INamedTypeSymbol> sequences,
        ImmutableArray<INamedTypeSymbol> sets,
        ImmutableArray<INamedTypeSymbol> dictionaries,
        INamedTypeSymbol? enumerableOfT,
        INamedTypeSymbol? readOnlyDictionaryOfKV,
        INamedTypeSymbol? dictionaryOfKV,
        INamedTypeSymbol? equalityComparerOfT) {
        ImmutableArrayOfT = immutableArray;
        _sequences = sequences;
        _sets = sets;
        _dictionaries = dictionaries;
        EnumerableOfT = enumerableOfT;
        ReadOnlyDictionaryOfKV = readOnlyDictionaryOfKV;
        DictionaryOfKV = dictionaryOfKV;
        EqualityComparerOfT = equalityComparerOfT;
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

        return new ImmutableCollections(
            immutableArray,
            sequences,
            sets,
            dictionaries,
            compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T),
            compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyDictionary`2"),
            compilation.GetTypeByMetadataName("System.Collections.Generic.IDictionary`2"),
            compilation.GetTypeByMetadataName("System.Collections.Generic.EqualityComparer`1"));
    }

    public ImmutableCollectionKind Classify(ITypeSymbol? type) {
        var unwrapped = UnwrapNullable(type);
        if (unwrapped is not INamedTypeSymbol named) {
            return ImmutableCollectionKind.None;
        }

        var definition = named.OriginalDefinition;
        if (ImmutableArrayOfT is not null && SymbolEqualityComparer.Default.Equals(definition, ImmutableArrayOfT)) {
            return ImmutableCollectionKind.ImmutableArray;
        }

        if (Contains(definition, _sequences)) {
            return ImmutableCollectionKind.Sequence;
        }

        if (Contains(definition, _sets)) {
            return ImmutableCollectionKind.Set;
        }

        if (Contains(definition, _dictionaries)) {
            return ImmutableCollectionKind.Dictionary;
        }

        return ImmutableCollectionKind.None;
    }

    public bool IsCompatibleOther(ImmutableCollectionKind kind, INamedTypeSymbol immutableType, ITypeSymbol? otherType) {
        var other = UnwrapNullable(otherType);
        if (other is null) {
            return false;
        }

        if (kind is ImmutableCollectionKind.ImmutableArray or ImmutableCollectionKind.Sequence or ImmutableCollectionKind.Set) {
            if (immutableType.TypeArguments.Length != 1 || EnumerableOfT is null) {
                return false;
            }

            var expectedEnumerable = EnumerableOfT.Construct(immutableType.TypeArguments[0]);
            return SyntaxFacts.Implements(other, expectedEnumerable);
        }

        if (kind == ImmutableCollectionKind.Dictionary) {
            if (immutableType.TypeArguments.Length != 2) {
                return false;
            }

            if (ReadOnlyDictionaryOfKV is not null &&
                SyntaxFacts.Implements(other, ReadOnlyDictionaryOfKV.Construct(immutableType.TypeArguments[0], immutableType.TypeArguments[1]))) {
                return true;
            }

            if (DictionaryOfKV is not null &&
                SyntaxFacts.Implements(other, DictionaryOfKV.Construct(immutableType.TypeArguments[0], immutableType.TypeArguments[1]))) {
                return true;
            }
        }

        return false;
    }

    public static ITypeSymbol? UnwrapNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } nullable
            ? nullable.TypeArguments[0]
            : type;

    public static string ComparisonFix(ImmutableCollectionKind kind) => kind switch {
        ImmutableCollectionKind.ImmutableArray => "compare elements with SequenceEqual (or AsSpan().SequenceEqual)",
        ImmutableCollectionKind.Sequence => "compare elements with SequenceEqual",
        ImmutableCollectionKind.Set => "compare elements with SetEquals",
        ImmutableCollectionKind.Dictionary => "compare Count and each key-value entry",
        _ => "compare elements instead",
    };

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
