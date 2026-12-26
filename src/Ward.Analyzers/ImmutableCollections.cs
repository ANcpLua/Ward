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
    private readonly ImmutableArray<(INamedTypeSymbol Symbol, ImmutableCollectionKind Kind)> _types;
    private readonly INamedTypeSymbol? _enumerableOfT;
    private readonly INamedTypeSymbol? _readOnlyDictionaryOfKV;
    private readonly INamedTypeSymbol? _dictionaryOfKV;
    private readonly INamedTypeSymbol? _equalityComparerOfT;
    private readonly INamedTypeSymbol? _equatableOfT;

    private ImmutableCollections(
        INamedTypeSymbol? immutableArray,
        ImmutableArray<(INamedTypeSymbol Symbol, ImmutableCollectionKind Kind)> types,
        INamedTypeSymbol? enumerableOfT,
        INamedTypeSymbol? readOnlyDictionaryOfKV,
        INamedTypeSymbol? dictionaryOfKV,
        INamedTypeSymbol? equalityComparerOfT,
        INamedTypeSymbol? equatableOfT) {
        _immutableArray = immutableArray;
        _types = types;
        _enumerableOfT = enumerableOfT;
        _readOnlyDictionaryOfKV = readOnlyDictionaryOfKV;
        _dictionaryOfKV = dictionaryOfKV;
        _equalityComparerOfT = equalityComparerOfT;
        _equatableOfT = equatableOfT;
    }

    private static readonly (string MetadataName, ImmutableCollectionKind Kind)[] s_knownTypes = [
        ("System.Collections.Immutable.ImmutableArray`1", ImmutableCollectionKind.ImmutableArray),
        ("System.Collections.Immutable.ImmutableList`1", ImmutableCollectionKind.Sequence),
        ("System.Collections.Immutable.IImmutableList`1", ImmutableCollectionKind.Sequence),
        ("System.Collections.Immutable.ImmutableQueue`1", ImmutableCollectionKind.Sequence),
        ("System.Collections.Immutable.IImmutableQueue`1", ImmutableCollectionKind.Sequence),
        ("System.Collections.Immutable.ImmutableStack`1", ImmutableCollectionKind.Sequence),
        ("System.Collections.Immutable.IImmutableStack`1", ImmutableCollectionKind.Sequence),
        ("System.Collections.Immutable.ImmutableHashSet`1", ImmutableCollectionKind.Set),
        ("System.Collections.Immutable.ImmutableSortedSet`1", ImmutableCollectionKind.Set),
        ("System.Collections.Immutable.IImmutableSet`1", ImmutableCollectionKind.Set),
        ("System.Collections.Immutable.ImmutableDictionary`2", ImmutableCollectionKind.Dictionary),
        ("System.Collections.Immutable.ImmutableSortedDictionary`2", ImmutableCollectionKind.Dictionary),
        ("System.Collections.Immutable.IImmutableDictionary`2", ImmutableCollectionKind.Dictionary),
    ];

    public static ImmutableCollections? TryCreate(Compilation compilation) {
        var types = ImmutableArray.CreateBuilder<(INamedTypeSymbol, ImmutableCollectionKind)>(s_knownTypes.Length);
        INamedTypeSymbol? immutableArray = null;
        foreach (var (metadataName, kind) in s_knownTypes) {
            if (compilation.GetTypeByMetadataName(metadataName) is not { } symbol) {
                continue;
            }

            types.Add((symbol, kind));
            if (kind == ImmutableCollectionKind.ImmutableArray) {
                immutableArray = symbol;
            }
        }

        if (types.Count == 0) {
            return null;
        }

        var enumerableOfT = compilation.GetSpecialType(SpecialType.System_Collections_Generic_IEnumerable_T);
        return new ImmutableCollections(
            immutableArray,
            types.ToImmutable(),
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

    public bool TryClassify(ITypeSymbol? type, out ImmutableCollectionKind kind, out INamedTypeSymbol namedType) =>
        TryClassify(type, depth: 0, out kind, out namedType);

    private bool TryClassify(ITypeSymbol? type, int depth, out ImmutableCollectionKind kind, out INamedTypeSymbol namedType) {
        var unwrapped = UnwrapNullable(type);
        if (unwrapped is INamedTypeSymbol named) {
            var definition = named.OriginalDefinition;
            foreach (var (symbol, candidateKind) in _types) {
                if (SymbolEqualityComparer.Default.Equals(definition, symbol)) {
                    kind = candidateKind;
                    namedType = named;
                    return true;
                }
            }
        } else if (unwrapped is ITypeParameterSymbol typeParameter && depth < 4) {
            foreach (var constraint in typeParameter.ConstraintTypes) {
                if (TryClassify(constraint, depth + 1, out kind, out namedType)) {
                    return true;
                }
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

        return (_immutableArray is not null && SymbolEqualityComparer.Default.Equals(definition, _immutableArray)) ||
               IsEquatableOfImmutableArray(containing);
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

        while (instance is IConversionOperation { Conversion.IsUserDefined: false } conversion) {
            instance = conversion.Operand;
        }

        return instance is IPropertyReferenceOperation { Property.Name: "Default", Property.ContainingType: INamedTypeSymbol comparerType } &&
               SymbolEqualityComparer.Default.Equals(comparerType.OriginalDefinition, _equalityComparerOfT);
    }

    public bool IsCompatibleOther(Compilation compilation, ImmutableCollectionKind kind, INamedTypeSymbol immutableType, ITypeSymbol? otherType) {
        var other = UnwrapNullable(otherType);
        if (other is null) {
            return false;
        }

        if (kind is ImmutableCollectionKind.ImmutableArray or ImmutableCollectionKind.Sequence or ImmutableCollectionKind.Set) {
            // Instance SetEquals(IEnumerable<T>) requires other's element type to convert covariantly to the set's element type;
            // reverse covariance (ImmutableHashSet<string> vs ImmutableList<object>) fails to compile with SetEquals (CS1503).
            return _enumerableOfT is not null &&
                   HasCompatibleEnumerable(compilation, other, immutableType.TypeArguments[0], allowReverse: kind != ImmutableCollectionKind.Set);
        }

        var keyType = immutableType.TypeArguments[0];
        var valueType = immutableType.TypeArguments[1];
        return ImplementsDictionary(other, keyType, valueType);
    }

    public static bool IsNullableValueType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };

    public static ITypeSymbol? UnwrapNullable(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } nullable
            ? nullable.TypeArguments[0]
            : type;

    public static string ComparisonFix(ImmutableCollectionKind kind, bool nullableArray) {
        var prefix = nullableArray ? "unwrap the nullable array and " : "";
        return kind switch {
            ImmutableCollectionKind.ImmutableArray => prefix + "compare elements with SequenceEqual (or AsSpan().SequenceEqual)",
            ImmutableCollectionKind.Sequence => prefix + "compare elements with SequenceEqual",
            ImmutableCollectionKind.Set => prefix + "compare elements with SetEquals",
            ImmutableCollectionKind.Dictionary => "compare Count and each key-value entry",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    private bool HasCompatibleEnumerable(Compilation compilation, ITypeSymbol candidate, ITypeSymbol immutableElement, bool allowReverse) {
        if (MatchesEnumerable(compilation, candidate, immutableElement, allowReverse)) {
            return true;
        }

        foreach (var iface in candidate.AllInterfaces) {
            if (MatchesEnumerable(compilation, iface, immutableElement, allowReverse)) {
                return true;
            }
        }

        if (candidate is ITypeParameterSymbol typeParameter) {
            foreach (var constraint in typeParameter.ConstraintTypes) {
                if (HasCompatibleEnumerable(compilation, constraint, immutableElement, allowReverse)) {
                    return true;
                }
            }
        }

        return false;
    }

    private bool MatchesEnumerable(Compilation compilation, ITypeSymbol type, ITypeSymbol immutableElement, bool allowReverse) {
        if (type is not INamedTypeSymbol named ||
            !SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _enumerableOfT)) {
            return false;
        }

        var otherElement = named.TypeArguments[0];
        if (SymbolEqualityComparer.Default.Equals(otherElement, immutableElement)) {
            return true;
        }

        if (IsReferenceCompatible(compilation, otherElement, immutableElement)) {
            return true;
        }

        return allowReverse && IsReferenceCompatible(compilation, immutableElement, otherElement);
    }

    private static bool IsReferenceCompatible(Compilation compilation, ITypeSymbol source, ITypeSymbol target) {
        var conversion = compilation.ClassifyCommonConversion(source, target);
        return conversion.IsIdentity || (conversion.IsImplicit && conversion.IsReference);
    }

    private bool ImplementsDictionary(ITypeSymbol candidate, ITypeSymbol keyType, ITypeSymbol valueType) {
        if (MatchesDictionary(candidate, keyType, valueType)) {
            return true;
        }

        foreach (var iface in candidate.AllInterfaces) {
            if (MatchesDictionary(iface, keyType, valueType)) {
                return true;
            }
        }

        if (candidate is ITypeParameterSymbol typeParameter) {
            foreach (var constraint in typeParameter.ConstraintTypes) {
                if (ImplementsDictionary(constraint, keyType, valueType)) {
                    return true;
                }
            }
        }

        return false;
    }

    private bool MatchesDictionary(ITypeSymbol type, ITypeSymbol keyType, ITypeSymbol valueType) =>
        type is INamedTypeSymbol { TypeArguments.Length: 2 } named &&
        ((_readOnlyDictionaryOfKV is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _readOnlyDictionaryOfKV)) ||
         (_dictionaryOfKV is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, _dictionaryOfKV))) &&
        SymbolEqualityComparer.Default.Equals(named.TypeArguments[0], keyType) &&
        SymbolEqualityComparer.Default.Equals(named.TypeArguments[1], valueType);
}
