using Ward.Functional;

namespace Ward;

/// <summary>Whether a pattern takes the values of a subject: none of them, some, or each one.</summary>
internal enum Takes { Never, Sometimes, Always }

/// <summary>
///     The cases of a union or closed class, and what a pattern over it takes. A pattern is a tree of a few kinds
///     of node, and each kind has one answer below, so how a switch spells a question makes no difference.
/// </summary>
internal sealed class UnionCases {
    private readonly Compilation _compilation;
    private readonly INamedTypeSymbol _type;
    private readonly ITypeParameterSymbol? _typeParameter;
    private readonly bool _bySubtypes;
    private readonly bool _isUpcastWrapper;
    private readonly ImmutableArray<ITypeSymbol> _named;
    private readonly bool _canBeEmpty;

    private UnionCases(Compilation compilation, INamedTypeSymbol type, ITypeParameterSymbol? typeParameter,
        bool bySubtypes, ImmutableArray<ITypeSymbol> leaves, ImmutableArray<ITypeSymbol> named, bool canBeEmpty,
        bool isReadFromValue, bool isUpcastWrapper) {
        _compilation = compilation;
        _type = type;
        _typeParameter = typeParameter;
        _bySubtypes = bySubtypes;
        _isUpcastWrapper = isUpcastWrapper;
        _named = named;
        _canBeEmpty = canBeEmpty;
        Leaves = leaves;
        IsReadFromValue = isReadFromValue;
    }

    /// <summary>What a value can be: each case, with a closed class replaced by its own cases.</summary>
    public ImmutableArray<ITypeSymbol> Leaves { get; }

    public string Name => _type.Name;

    public bool IsValueType => _type.IsValueType;

    /// <summary>True for a union that can hold no case (a `union` declaration, or a custom `[Union]` with `HasValue` or nullable `Value`).</summary>
    public bool CanBeEmpty => _canBeEmpty;

    /// <summary>True when the switch asks `pet.Value`, an object to the compiler, and not `pet`.</summary>
    public bool IsReadFromValue { get; }

    // A struct with a [Union] attribute of its own can give its zero value a case; what `union` declares cannot.
    // In metadata, a compiler-generated `union` declaration marks its single-parameter case constructors with
    // [CompilerGeneratedAttribute], whereas a hand-written [Union] struct's constructors are user-written (even
    // if its `Value` auto-property getter carries [CompilerGeneratedAttribute]).
    public static bool IsDeclaredAsUnion(INamedTypeSymbol union, CancellationToken cancellationToken) {
        if (!union.DeclaringSyntaxReferences.IsEmpty) {
            foreach (var reference in union.DeclaringSyntaxReferences) {
                if (reference.GetSyntax(cancellationToken) is UnionDeclarationSyntax) {
                    return true;
                }
            }

            return false;
        }

        foreach (var ctor in union.InstanceConstructors) {
            if (ctor.Parameters.Length == 1 && HasCompilerGeneratedAttribute(ctor)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>The cases a switched value can be, or null when it is no union.</summary>
    public static UnionCases? Of(IOperation value, Compilation compilation, CancellationToken cancellationToken) {
        var holder = value is IPropertyReferenceOperation { Property: { Name: "Value", Type.SpecialType: SpecialType.System_Object, ContainingType.IsUnion: true } } read ? read.Instance : null;
        if (ImmutableCollections.UnwrapNullable((holder ?? value).Type) is not INamedTypeSymbol named ||
            DirectCases(named, cancellationToken) is not { } direct) {
            return null;
        }

        if (holder is not null && IsInside(value, named, cancellationToken)) {
            return null;
        }

        var (leaves, all) = CollectCases(direct, cancellationToken);
        var canBeEmpty = ComputeCanBeEmpty(named, cancellationToken);
        return new UnionCases(compilation, named, null, !named.IsUnion, leaves, all, canBeEmpty, holder is not null, isUpcastWrapper: false);
    }

    /// <summary>The same for a union <see cref="UnionModel"/> found, which also looks behind an upcast, `?.` and a type parameter.</summary>
    public static UnionCases Of(UnionModel.Union union, UnionModel.CaseSet cases, bool isReadFromValue,
        Compilation compilation, CancellationToken cancellationToken, bool isUpcastWrapper = false) =>
        new(compilation, union.Type, union.TypeParameter, union.BySubtypes, cases.Leaves,
            [.. CollectCases(cases.Direct, cancellationToken).All, .. cases.Leaves],
            !union.BySubtypes && ComputeCanBeEmpty(union.Type, cancellationToken), isReadFromValue, isUpcastWrapper);

    private static bool IsInside(IOperation operation, INamedTypeSymbol type, CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var symbol = operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart, cancellationToken);
        for (var containing = symbol?.ContainingType; containing is not null; containing = containing.ContainingType) {
            if (SymbolEqualityComparer.Default.Equals(containing.OriginalDefinition, type.OriginalDefinition)) {
                return true;
            }
        }

        return false;
    }

    private static bool ComputeCanBeEmpty(INamedTypeSymbol type, CancellationToken cancellationToken) {
        if (!type.IsUnion) {
            return false;
        }

        if (IsDeclaredAsUnion(type, cancellationToken)) {
            return true;
        }

        foreach (var member in type.GetMembers("HasValue")) {
            if (member is IPropertySymbol { Type.SpecialType: SpecialType.System_Boolean }) {
                return true;
            }
        }

        foreach (var member in type.GetMembers("Value")) {
            if (member is IPropertySymbol { NullableAnnotation: NullableAnnotation.Annotated }) {
                return true;
            }
        }

        return false;
    }

    internal static bool HasCompilerGeneratedAttribute(ISymbol symbol) {
        foreach (var attribute in symbol.GetAttributes()) {
            if (attribute.AttributeClass is {
                    Name: "CompilerGeneratedAttribute",
                    ContainingNamespace: {
                        Name: "CompilerServices",
                        ContainingNamespace: {
                            Name: "Runtime",
                            ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                        },
                    },
                }) {
                return true;
            }
        }

        return false;
    }

    private static ImmutableArray<ITypeSymbol>? DirectCases(INamedTypeSymbol type, CancellationToken cancellationToken) {
        if (type.IsUnion) {
            return type.UnionCaseTypes;
        }

        if (type is not { TypeKind: TypeKind.Class, IsClosed: true }) {
            return null;
        }

        var derived = type.GetClosedDerivedTypeInfo(cancellationToken);
        return derived.IsComplete ? [.. derived.ClosedDerivedTypes] : null;
    }

    private static (ImmutableArray<ITypeSymbol> Leaves, ImmutableArray<ITypeSymbol> All) CollectCases(
        ImmutableArray<ITypeSymbol> rootCases, CancellationToken cancellationToken) {
        var leaves = ImmutableArray.CreateBuilder<ITypeSymbol>(rootCases.Length);
        var all = ImmutableArray.CreateBuilder<ITypeSymbol>(rootCases.Length);
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var stack = new Stack<ITypeSymbol>(rootCases.Length);
        for (var i = rootCases.Length - 1; i >= 0; i--) {
            stack.Push(rootCases[i]);
        }

        while (stack.Count > 0) {
            var @case = stack.Pop();
            if (!seen.Add(@case)) {
                continue;
            }

            all.Add(@case);
            if (@case is INamedTypeSymbol { IsUnion: false } closed && DirectCases(closed, cancellationToken) is { } nested) {
                for (var i = nested.Length - 1; i >= 0; i--) {
                    stack.Push(nested[i]);
                }
            }
            else {
                leaves.Add(@case);
            }
        }

        return (leaves.ToImmutable(), all.ToImmutable());
    }

    /// <summary>What the pattern does with a case that did not exist when it was written.</summary>
    public Takes TakesNewCase(IPatternOperation pattern) => Ask(pattern, null, Subject.NewCase, IsReadFromValue);

    public Takes TakesCase(IPatternOperation pattern, ITypeSymbol @case) => Ask(pattern, @case, Subject.Case, IsReadFromValue);

    public Takes TakesNull(IPatternOperation pattern) => Ask(pattern, null, Subject.Null, IsReadFromValue);

    /// <summary>
    ///     True when the pattern itself names the case, a base of it or a value of it. Behind an upcast that was meant for
    ///     the case and asks the union; what a property such as `{ Value: Cat }` asks for is no such test.
    /// </summary>
    public bool AsksFor(IPatternOperation pattern, ITypeSymbol @case) => pattern switch {
        INegatedPatternOperation negated => AsksFor(negated.Pattern, @case),
        IBinaryPatternOperation both => AsksFor(both.LeftPattern, @case) || AsksFor(both.RightPattern, @case),
        ITypePatternOperation test => Converts(@case, test.MatchedType),
        IDeclarationPatternOperation { MatchedType: { } tested } => Converts(@case, tested),
        IRecursivePatternOperation { Syntax: RecursivePatternSyntax { Type: not null } } recursive
            => Converts(@case, recursive.MatchedType) && !recursive.PropertySubpatterns.Any(IsOwnValue),
        IConstantPatternOperation { Value.Type: { } constant } => Converts(constant, @case),
        IRelationalPatternOperation { Value.Type: { } constant } => Converts(constant, @case),
        _ => false
    };

    /// <summary>True for `default` and for a label without a guard whose pattern takes a case added later.</summary>
    public bool IsCatchAll(ICaseClauseOperation clause) =>
        clause is IDefaultCaseClauseOperation ||
        clause is IPatternCaseClauseOperation { Guard: null } label && TakesNewCase(label.Pattern) is Takes.Always;

    /// <summary>A case as a valid C# pattern type at an operation: unwraps `Nullable&lt;T&gt;` (CS8116) and writes tuples as `ValueTuple&lt;...&gt;` (since `(T1, T2)` is parsed as a positional pattern, CS8129).</summary>
    public static string Spell(ITypeSymbol type, IOperation at) {
        type = ImmutableCollections.UnwrapNullable(type)!;
        if (type is INamedTypeSymbol { IsTupleType: true } tuple) {
            var underlying = tuple.TupleUnderlyingType ?? tuple; // Null for a tuple without element names.
            var args = new string[underlying.TypeArguments.Length];
            for (var i = 0; i < args.Length; i++) {
                args[i] = underlying.TypeArguments[i].ToMinimalDisplayString(at.SemanticModel!, NullableFlowState.NotNull, at.Syntax.SpanStart);
            }

            var prefix = at.SemanticModel!.LookupNamespacesAndTypes(at.Syntax.SpanStart, name: "ValueTuple")
                .Contains(underlying.OriginalDefinition, SymbolEqualityComparer.Default)
                ? "ValueTuple"
                : "System.ValueTuple";
            return $"{prefix}<{string.Join(", ", args)}>";
        }

        return type.ToMinimalDisplayString(at.SemanticModel!, NullableFlowState.NotNull, at.Syntax.SpanStart);
    }

    private enum Subject {
        NewCase,
        Case,
        Null,

        /// <summary>The value of a property or position, about which only its static type is known.</summary>
        Member
    }

    private Takes Ask(IPatternOperation pattern, ITypeSymbol? type, Subject subject, bool readingValue) => pattern switch {
        IDiscardPatternOperation or IDeclarationPatternOperation { MatchesNull: true } => Takes.Always,
        ITypePatternOperation test => Test(test.MatchedType, type, subject, readingValue, untypedRecursive: false),
        IDeclarationPatternOperation { MatchedType: { } tested } => Test(tested, type, subject, readingValue, untypedRecursive: false),
        IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } } => subject switch {
            Subject.Null => Takes.Always,
            Subject.Member => Takes.Sometimes,
            _ => Takes.Never
        },
        IConstantPatternOperation constant => Constant(constant.Value.Type, type, subject),
        IRelationalPatternOperation relational => Constant(relational.Value.Type, type, subject),
        INegatedPatternOperation negated => (Takes)(Takes.Always - Ask(negated.Pattern, type, subject, readingValue)),
        IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } or
            => Max(Ask(or.LeftPattern, type, subject, readingValue), Ask(or.RightPattern, type, subject, readingValue)),
        IBinaryPatternOperation and => Min(Ask(and.LeftPattern, type, subject, readingValue), Ask(and.RightPattern, type, subject, readingValue)),
        // Without an explicit type (`{ }`, `var (a, b)`, or an extended property pattern `{ Pet.Value: ... }`) it asks
        // the union, a struct that is there also when it holds nothing (unless reading .Value).
        IRecursivePatternOperation { Syntax: not RecursivePatternSyntax { Type: not null } } recursive when subject is Subject.Null && CanBeEmpty && !readingValue
            => Members(recursive, type, subject, readingValue),
        IRecursivePatternOperation { Syntax: not RecursivePatternSyntax { Type: not null } } recursive
            => Min(Test(recursive.MatchedType, type, subject, readingValue, untypedRecursive: true), Members(recursive, type, subject, readingValue)),
        IRecursivePatternOperation recursive
            => Min(Test(recursive.MatchedType, type, subject, readingValue, untypedRecursive: false), Members(recursive, type, subject, readingValue)),
        IListPatternOperation list => ListPattern(list, type, subject, readingValue),
        _ => subject is Subject.Null ? Takes.Never : Takes.Sometimes
    };

    private Takes ListPattern(IListPatternOperation list, ITypeSymbol? type, Subject subject, bool readingValue) {
        if (subject is Subject.Null) {
            return Takes.Never;
        }

        var typeMatch = Test(list.InputType, type, subject, readingValue, untypedRecursive: false);
        if (typeMatch is Takes.Never) {
            return Takes.Never;
        }

        var matchesAnyLength = list.Patterns.Length == 1 &&
                               list.Patterns[0] is ISlicePatternOperation { Pattern: null or IDiscardPatternOperation or IDeclarationPatternOperation { MatchesNull: true } };
        return matchesAnyLength ? typeMatch : Min(typeMatch, Takes.Sometimes);
    }

    private Takes Members(IRecursivePatternOperation pattern, ITypeSymbol? type, Subject subject, bool readingValue) {
        var takes = Takes.Always;
        foreach (var position in pattern.DeconstructionSubpatterns) {
            takes = Min(takes, Ask(position, position.InputType, Subject.Member, readingValue: false));
        }
        foreach (var property in pattern.PropertySubpatterns) {
            takes = Min(takes, !readingValue && IsOwnValue(property)
                ? Ask(property.Pattern, type, subject, readingValue: true)
                : Ask(property.Pattern, property.Pattern.InputType, Subject.Member, readingValue: false));
        }
        return takes;
    }

    // Only a union's own direct `Value` property (behind an upcast also `IUnion.Value`, which without one is the `Value`
    // of a union held as a case) examines the switched case itself; a closed class's `Value` property and a nested
    // `Order { Pet.Value: ... }` do not.
    private bool IsOwnValue(IPropertySubpatternOperation property) =>
        !_bySubtypes && _type.IsUnion &&
        property.Member is IPropertyReferenceOperation { Property: { Name: "Value", ContainingType: var owner }, Instance: IInstanceReferenceOperation } &&
        (SymbolEqualityComparer.Default.Equals(owner, _type) || _isUpcastWrapper && IsIUnionInterface(owner));

    private Takes Test(ITypeSymbol tested, ITypeSymbol? type, Subject subject, bool readingValue, bool untypedRecursive) {
        switch (subject) {
            case Subject.Null:
                return Takes.Never;
            case Subject.Member:
                return type is { IsValueType: true } && SymbolEqualityComparer.Default.Equals(type, tested)
                    ? Takes.Always
                    : Takes.Sometimes;
            case Subject.Case when type is not null:
                if (untypedRecursive) {
                    return Takes.Always;
                }
                if (_isUpcastWrapper && !readingValue) {
                    return Converts(_type, tested) ? Takes.Always : Takes.Never;
                }
                // The union itself holds each of its cases; past that, a conversion that can fail is a maybe.
                if (IsUnionItself(tested, readingValue) || Converts(type, tested)) {
                    return Takes.Always;
                }
                return _compilation.ClassifyConversion(type, tested) is { IsExplicit: true, IsReference: true } or { IsUnboxing: true }
                    ? Takes.Sometimes
                    : Takes.Never;
            default:
                // `{ }` tests no type, only non-null; its property/positional subpatterns decide the rest.
                if (untypedRecursive) {
                    return Takes.Always;
                }
                // Behind an upcast, patterns test the union wrapper itself (e.g. `IUnion`, `ValueType`, `Pet`), never its unwrapped case.
                if (_isUpcastWrapper && !readingValue) {
                    return Converts(_type, tested) ? Takes.Always : Takes.Never;
                }
                // Naming a case is no catch-all, even when each other case derives from it.
                if (ContainsNamed(tested)) {
                    return Takes.Never;
                }
                return tested.SpecialType is SpecialType.System_Object
                       || IsUnionItself(tested, readingValue)
                       || (Leaves.Length > 0 && AllLeavesConvertTo(tested))
                    ? Takes.Always
                    : Takes.Never;
        }
    }

    private static bool IsIUnionInterface(INamedTypeSymbol type) =>
        type is {
            Name: "IUnion",
            ContainingNamespace: {
                Name: "CompilerServices",
                ContainingNamespace: {
                    Name: "Runtime",
                    ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                },
            },
        };

    private bool ContainsNamed(ITypeSymbol tested) {
        foreach (var candidate in _named) {
            if (SymbolEqualityComparer.Default.Equals(candidate, tested)) {
                return true;
            }
        }

        return false;
    }

    private bool AllLeavesConvertTo(ITypeSymbol tested) {
        foreach (var leaf in Leaves) {
            if (!Converts(leaf, tested)) {
                return false;
            }
        }

        return true;
    }

    // A closed class (and any type parameter constrained to it) always converts to itself and its base types/interfaces,
    // even when it has zero subtypes. A direct union struct/class matches itself unless reading `.Value` or recursive.
    private bool IsUnionItself(ITypeSymbol tested, bool readingValue) {
        if (readingValue) {
            return false;
        }

        if (_bySubtypes) {
            return Converts(_type, tested) || (_typeParameter is not null && Converts(_typeParameter, tested));
        }

        return SymbolEqualityComparer.Default.Equals(tested, _type) && !ContainsNamed(_type);
    }

    private Takes Constant(ITypeSymbol? constant, ITypeSymbol? type, Subject subject) => subject switch {
        Subject.Member => Takes.Sometimes,
        Subject.Case when constant is not null && type is not null && Converts(constant, type) => Takes.Sometimes,
        _ => Takes.Never
    };

    private bool Converts(ITypeSymbol source, ITypeSymbol target) =>
        _compilation.ClassifyConversion(ImmutableCollections.UnwrapNullable(source)!, ImmutableCollections.UnwrapNullable(target)!) is
            { IsIdentity: true } or { IsImplicit: true, IsReference: true } or { IsImplicit: true, IsBoxing: true };

    public static Takes Min(Takes left, Takes right) => left < right ? left : right;

    public static Takes Max(Takes left, Takes right) => left > right ? left : right;
}
