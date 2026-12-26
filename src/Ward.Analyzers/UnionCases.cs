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
    public static bool IsDeclaredAsUnion(INamedTypeSymbol union, CancellationToken cancellationToken) =>
        union.DeclaringSyntaxReferences.IsEmpty
            ? union.GetMembers("Value").OfType<IPropertySymbol>().Any(static value =>
                value.GetMethod is { } getter && getter.GetAttributes().Any(static attribute =>
                    attribute.AttributeClass?.Name == "CompilerGeneratedAttribute"))
            : union.DeclaringSyntaxReferences.Any(reference => reference.GetSyntax(cancellationToken) is UnionDeclarationSyntax);

    /// <summary>The cases a switched value can be, or null when it is no union.</summary>
    public static UnionCases? Of(IOperation value, Compilation compilation, CancellationToken cancellationToken) {
        var holder = value is IPropertyReferenceOperation { Property: { Name: "Value", ContainingType.IsUnion: true } } read ? read.Instance : null;
        var type = (holder ?? value).Type;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) {
            type = nullable.TypeArguments[0];
        }

        if (type is not INamedTypeSymbol named || DirectCases(named, cancellationToken) is not { } direct) {
            return null;
        }

        var (leaves, all) = CollectCases(direct, cancellationToken);
        var canBeEmpty = ComputeCanBeEmpty(named, cancellationToken);
        return new UnionCases(compilation, named, leaves, all, canBeEmpty, holder is not null);
    }

    private static bool ComputeCanBeEmpty(INamedTypeSymbol type, CancellationToken cancellationToken) {
        if (!type.IsUnion) {
            return false;
        }

        if (IsDeclaredAsUnion(type, cancellationToken)) {
            return true;
        }

        if (type.GetMembers("HasValue").OfType<IPropertySymbol>().Any(static p => p.Type.SpecialType == SpecialType.System_Boolean)) {
            return true;
        }

        return type.GetMembers("Value").OfType<IPropertySymbol>().Any(static p => p.NullableAnnotation == NullableAnnotation.Annotated);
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
        var leaves = ImmutableArray.CreateBuilder<ITypeSymbol>();
        var all = ImmutableArray.CreateBuilder<ITypeSymbol>();
        var stack = new Stack<ITypeSymbol>(rootCases.Length);
        for (var i = rootCases.Length - 1; i >= 0; i--) {
            stack.Push(rootCases[i]);
        }

        while (stack.Count > 0) {
            var @case = stack.Pop();
            if (all.Contains(@case, SymbolEqualityComparer.Default)) {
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
    public Takes TakesNewCase(IPatternOperation pattern) => Ask(pattern, null, Subject.NewCase);

    public Takes TakesCase(IPatternOperation pattern, ITypeSymbol @case) => Ask(pattern, @case, Subject.Case);

    public Takes TakesNull(IPatternOperation pattern) => Ask(pattern, null, Subject.Null);

    /// <summary>
    ///     True for a label that is about this case: one that would also take a case nobody has thought of yet, such as
    ///     `case { } when stopping`, says nothing about it.
    /// </summary>
    public bool Names(IPatternCaseClauseOperation label, ITypeSymbol @case) =>
        TakesNewCase(label.Pattern) is Takes.Never && TakesCase(label.Pattern, @case) is not Takes.Never;

    /// <summary>True for `default` and for a label without a guard whose pattern takes a case added later.</summary>
    public bool IsCatchAll(ICaseClauseOperation clause) =>
        clause is IDefaultCaseClauseOperation ||
        clause is IPatternCaseClauseOperation { Guard: null } label && TakesNewCase(label.Pattern) is Takes.Always;

    /// <summary>A case as the code at an operation would write it.</summary>
    public static string Spell(ITypeSymbol type, IOperation at) =>
        type.ToMinimalDisplayString(at.SemanticModel!, NullableFlowState.NotNull, at.Syntax.SpanStart);

    private enum Subject {
        NewCase,
        Case,
        Null,

        /// <summary>The value of a property or position, about which only its static type is known.</summary>
        Member
    }

    private Takes Ask(IPatternOperation pattern, ITypeSymbol? type, Subject subject) => pattern switch {
        IDiscardPatternOperation or IDeclarationPatternOperation { MatchesNull: true } => Takes.Always,
        ITypePatternOperation test => Test(test.MatchedType, type, subject),
        IDeclarationPatternOperation { MatchedType: { } tested } => Test(tested, type, subject),
        IConstantPatternOperation { Value.ConstantValue: { HasValue: true, Value: null } } => subject switch {
            Subject.Null => Takes.Always,
            Subject.Member => Takes.Sometimes,
            _ => Takes.Never
        },
        IConstantPatternOperation constant => Constant(constant.Value.Type, type, subject),
        IRelationalPatternOperation relational => Constant(relational.Value.Type, type, subject),
        INegatedPatternOperation negated => (Takes)(Takes.Always - Ask(negated.Pattern, type, subject)),
        IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } or
            => Max(Ask(or.LeftPattern, type, subject), Ask(or.RightPattern, type, subject)),
        IBinaryPatternOperation and => Min(Ask(and.LeftPattern, type, subject), Ask(and.RightPattern, type, subject)),
        // Without a type it asks the union, a struct that is there also when it holds nothing.
        IRecursivePatternOperation { Syntax: RecursivePatternSyntax { Type: null } } recursive when subject is Subject.Null && CanBeEmpty && !IsReadFromValue
            => Members(recursive, type, subject),
        IRecursivePatternOperation recursive
            => Min(Test(recursive.MatchedType, type, subject), Members(recursive, type, subject)),
        _ => subject is Subject.Null ? Takes.Never : Takes.Sometimes
    };

    private Takes Members(IRecursivePatternOperation pattern, ITypeSymbol? type, Subject subject) {
        var takes = Takes.Always;
        foreach (var position in pattern.DeconstructionSubpatterns) {
            takes = Min(takes, Ask(position, position.InputType, Subject.Member));
        }
        foreach (var property in pattern.PropertySubpatterns)
            takes = Min(takes, property.Member is IPropertyReferenceOperation { Property: { Name: "Value", ContainingType.IsUnion: true } }
                ? Ask(property.Pattern, type, subject) // A union's Value is the case itself.
                : Ask(property.Pattern, property.Pattern.InputType, Subject.Member));
        return takes;
    }

    private Takes Test(ITypeSymbol tested, ITypeSymbol? type, Subject subject) {
        switch (subject) {
            case Subject.Null:
                return Takes.Never;
            case Subject.Member:
                return type is { IsValueType: true } && SymbolEqualityComparer.Default.Equals(type, tested)
                    ? Takes.Always
                    : Takes.Sometimes;
            case Subject.Case when type is not null:
                // The union itself holds each of its cases; past that, a conversion that can fail is a maybe.
                if (IsUnionItself(tested) || Converts(type, tested)) {
                    return Takes.Always;
                }
                return _compilation.ClassifyConversion(type, tested) is { IsExplicit: true, IsReference: true } or { IsUnboxing: true }
                    ? Takes.Sometimes
                    : Takes.Never;
            default:
                // Naming a case is no catch-all, even when each other case derives from it.
                if (_named.Contains(tested, SymbolEqualityComparer.Default)) {
                    return Takes.Never;
                }
                return tested.SpecialType is SpecialType.System_Object
                       || IsUnionItself(tested)
                       || Leaves.Length > 0 && Leaves.All(leaf => Converts(leaf, tested))
                    ? Takes.Always
                    : Takes.Never;
        }
    }

    // `pet` is a Pet whatever it holds; what `pet.Value` gives is the case and no Pet.
    private bool IsUnionItself(ITypeSymbol tested) => !IsReadFromValue && SymbolEqualityComparer.Default.Equals(tested, _type);

    private Takes Constant(ITypeSymbol? constant, ITypeSymbol? type, Subject subject) => subject switch {
        Subject.Member => Takes.Sometimes,
        Subject.Case when constant is not null && type is not null && Converts(constant, type) => Takes.Sometimes,
        _ => Takes.Never
    };

    private bool Converts(ITypeSymbol source, ITypeSymbol target) => _compilation.ClassifyConversion(source, target) is
        { IsIdentity: true } or { IsImplicit: true, IsReference: true } or { IsImplicit: true, IsBoxing: true };

    private static Takes Min(Takes left, Takes right) => left < right ? left : right;

    private static Takes Max(Takes left, Takes right) => left > right ? left : right;
}
