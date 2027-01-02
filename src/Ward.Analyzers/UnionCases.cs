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
    private readonly ImmutableArray<ITypeSymbol> _named;
    private readonly bool _canBeEmpty;

    private UnionCases(Compilation compilation, INamedTypeSymbol type, ImmutableArray<ITypeSymbol> leaves,
        ImmutableArray<ITypeSymbol> named, bool canBeEmpty, bool isReadFromValue) {
        _compilation = compilation;
        _type = type;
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
        return new UnionCases(compilation, named, leaves, all, canBeEmpty, holder is not null);
    }

    /// <summary>The same for a union <see cref="UnionModel"/> found, which also looks behind an upcast, `?.` and a type parameter.</summary>
    public static UnionCases Of(UnionModel.Union union, UnionModel.CaseSet cases, bool isReadFromValue, Compilation compilation, CancellationToken cancellationToken) =>
        new(compilation, union.Type, cases.Leaves, [.. CollectCases(cases.Direct, cancellationToken).All, .. cases.Leaves],
            !union.BySubtypes && ComputeCanBeEmpty(union.Type, cancellationToken), isReadFromValue);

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
        // Without a type it asks the union, a struct that is there also when it holds nothing (unless reading .Value).
        IRecursivePatternOperation { Syntax: RecursivePatternSyntax { Type: null } } recursive when subject is Subject.Null && CanBeEmpty && !readingValue
            => Members(recursive, type, subject, readingValue),
        IRecursivePatternOperation { Syntax: RecursivePatternSyntax { Type: null } } recursive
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
            // Only a union's own direct `Value` property (not a closed class's `Value` property, nor a nested
            // `Order { Pet.Value: ... }`) examines the switched case itself.
            var isOwnUnionValue = _type.IsUnion && !readingValue &&
                                  property.Member is IPropertyReferenceOperation { Property: { Name: "Value", ContainingType: var owner }, Instance: IInstanceReferenceOperation } &&
                                  SymbolEqualityComparer.Default.Equals(owner, _type);
            takes = Min(takes, isOwnUnionValue
                ? Ask(property.Pattern, type, subject, readingValue: true)
                : Ask(property.Pattern, property.Pattern.InputType, Subject.Member, readingValue: false));
        }
        return takes;
    }

    private Takes Test(ITypeSymbol tested, ITypeSymbol? type, Subject subject, bool readingValue, bool untypedRecursive) {
        switch (subject) {
            case Subject.Null:
                return Takes.Never;
            case Subject.Member:
                return type is { IsValueType: true } && SymbolEqualityComparer.Default.Equals(type, tested)
                    ? Takes.Always
                    : Takes.Sometimes;
            case Subject.Case when type is not null:
                // `{ }` tests no type, and the union itself holds each of its cases; past that, a conversion that can fail is a maybe.
                if (untypedRecursive || IsUnionItself(tested, readingValue, untypedRecursive: false) || Converts(type, tested)) {
                    return Takes.Always;
                }
                return _compilation.ClassifyConversion(type, tested) is { IsExplicit: true, IsReference: true } or { IsUnboxing: true }
                    ? Takes.Sometimes
                    : Takes.Never;
            default:
                // Naming a case is no catch-all, even when each other case derives from it.
                if (!untypedRecursive && ContainsNamed(tested)) {
                    return Takes.Never;
                }
                return tested.SpecialType is SpecialType.System_Object
                       || IsUnionItself(tested, readingValue, untypedRecursive)
                       || (Leaves.Length > 0 && AllLeavesConvertTo(tested))
                    ? Takes.Always
                    : Takes.Never;
        }
    }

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

    // `pet` is a Pet whatever it holds (unless reading `.Value`, or recursive `union Pet(Cat, Dog, Pet)` where
    // an explicit `Pet` type pattern matches only the nested `Pet` case).
    private bool IsUnionItself(ITypeSymbol tested, bool readingValue, bool untypedRecursive) =>
        !readingValue &&
        SymbolEqualityComparer.Default.Equals(tested, _type) &&
        (untypedRecursive || !_type.IsUnion || !ContainsNamed(_type));

    private Takes Constant(ITypeSymbol? constant, ITypeSymbol? type, Subject subject) => subject switch {
        Subject.Member => Takes.Sometimes,
        Subject.Case when constant is not null && type is not null && Converts(constant, type) => Takes.Sometimes,
        _ => Takes.Never
    };

    private bool Converts(ITypeSymbol source, ITypeSymbol target) =>
        _compilation.ClassifyConversion(ImmutableCollections.UnwrapNullable(source)!, ImmutableCollections.UnwrapNullable(target)!) is
            { IsIdentity: true } or { IsImplicit: true, IsReference: true } or { IsImplicit: true, IsBoxing: true };

    private static Takes Min(Takes left, Takes right) => left < right ? left : right;

    private static Takes Max(Takes left, Takes right) => left > right ? left : right;
}
