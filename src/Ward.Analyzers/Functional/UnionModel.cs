using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>Compiler-native unions, their values and pattern coverage.</summary>
internal sealed class UnionModel(Compilation compilation)
{
    private readonly Dictionary<INamedTypeSymbol, CaseSet> _casesByType = new(SymbolEqualityComparer.Default);
    private readonly Dictionary<INamedTypeSymbol, CaseSet> _casesBySubtype = new(SymbolEqualityComparer.Default);

    public Union? GetUnionType(ITypeSymbol? type, CancellationToken cancellationToken)
    {
        return type switch
        {
            INamedTypeSymbol { IsUnion: true } union => new Union(union, false),
            INamedTypeSymbol { TypeKind: TypeKind.Class, IsClosed: true } closed => AsClosedClass(closed, cancellationToken),
            INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                => GetUnionType(nullable.TypeArguments[0], cancellationToken),
            ITypeParameterSymbol parameter when GetClassConstraint(parameter, null, cancellationToken) is { IsClosed: true } bound
                => AsClosedClass(bound, cancellationToken, parameter),
            _ => null
        };
    }

    private Union? AsClosedClass(INamedTypeSymbol closed, CancellationToken cancellationToken,
        ITypeParameterSymbol? typeParameter = null)
    {
        var union = new Union(closed, true, typeParameter);
        return GetCases(union, cancellationToken).IsComplete ? union : null;
    }

    // All constraints apply at once. Only the most derived class can supply the cases, including when
    // it is a hand-written union: an instance of a type parameter is a subtype of its class constraint.
    private INamedTypeSymbol? GetClassConstraint(
        ITypeParameterSymbol parameter, HashSet<ITypeParameterSymbol>? visited, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        INamedTypeSymbol? best = null;
        foreach (var constraint in parameter.ConstraintTypes)
        {
            var candidate = constraint as INamedTypeSymbol;
            if (constraint is ITypeParameterSymbol other)
            {
                visited ??= new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default) { parameter };
                if (!visited.Add(other))
                    continue;

                candidate = GetClassConstraint(other, visited, cancellationToken);
            }

            if (candidate is { TypeKind: TypeKind.Class } && (best is null || AlwaysConvertsTo(candidate, best)))
                best = candidate;
        }

        return best;
    }

    /// <summary>The union an expression stands for: itself, upcast, or read through its <c>Value</c>.</summary>
    public Union? GetUnionOfExpression(IOperation value, CancellationToken cancellationToken)
    {
        return GetUnionOfExpression(value, cancellationToken, out _, out _);
    }

    /// <summary>
    ///     The union an expression stands for, whether it was reached by reading <c>Value</c>, and whether it is an
    ///     upcast union wrapper whose patterns test the wrapper rather than its unwrapped case.
    /// </summary>
    public Union? GetUnionOfExpression(
        IOperation value, CancellationToken cancellationToken, out bool isReadFromValue, out bool isUpcastWrapper)
    {
        isReadFromValue = false;
        isUpcastWrapper = false;
        var originalType = value.Type;
        while (GetValueHolder(ValueBeforeUpcast(value), cancellationToken) is { } holder)
        {
            isReadFromValue = true;
            value = holder;
        }

        var union = GetUnionOfUpcast(value, cancellationToken);
        if (union is { BySubtypes: false } && !isReadFromValue)
            isUpcastWrapper = ImmutableCollections.UnwrapNullable(originalType)?.IsUnion != true;

        return union;
    }

    /// <summary>The union an expression keeps its identity as through upcasts; <c>Value</c> is another object.</summary>
    public Union? GetUnionOfUpcast(IOperation value, CancellationToken cancellationToken)
    {
        var union = GetUnionType(value.Type, cancellationToken);
        while (GetUpcastOperand(value) is { } operand)
        {
            value = operand;
            union = GetUnionType(value.Type, cancellationToken) ?? union;
        }

        return union;
    }

    /// <summary>
    ///     The union whose <c>Value</c> an expression reads: a test on what the property holds picks a case of that
    ///     union. A union reading a <c>Value</c> of its own type is implementing itself, so that does not count.
    /// </summary>
    private IOperation? GetValueHolder(IOperation value, CancellationToken cancellationToken)
    {
        var read = value;
        while (read is IConditionalAccessOperation access)
            read = access.WhenNotNull;

        if (read is not IPropertyReferenceOperation
            {
                Property: { Name: "Value", Type.SpecialType: SpecialType.System_Object }, Instance: { } instance
            })
            return null;

        // Behind `?.` on an IUnion the instance stands for the receiver, whose type names the union.
        var holder = ValueBeforeUpcast(instance);
        if (GetUnionType(holder.Type, cancellationToken) is null
            && holder is IConditionalAccessInstanceOperation placeholder && GetReceiver(placeholder) is { } receiver)
            holder = ValueBeforeUpcast(receiver);

        return GetUnionType(holder.Type, cancellationToken) is { BySubtypes: false } union
               && !IsInside(value, union.Type, cancellationToken)
            ? holder
            : null;
    }

    private static IOperation? GetReceiver(IOperation placeholder)
    {
        for (var child = placeholder; child.Parent is { } parent; child = parent)
            if (parent is IConditionalAccessOperation access && access.WhenNotNull == child)
                return access.Operation;

        return null;
    }

    private static bool IsInside(IOperation operation, INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var symbol = operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart, cancellationToken);
        for (var containing = symbol?.ContainingType; containing is not null; containing = containing.ContainingType)
            if (SymbolEqualityComparer.Default.Equals(containing.OriginalDefinition, type.OriginalDefinition))
                return true;

        return false;
    }

    /// <summary>Finds the original value through parentheses, upcasts and boxing.</summary>
    public IOperation ValueBeforeUpcast(IOperation value)
    {
        while (GetUpcastOperand(value) is { } operand)
            value = operand;

        return value;
    }

    private IOperation? GetUpcastOperand(IOperation value)
    {
        return value switch
        {
            IParenthesizedOperation parenthesized => parenthesized.Operand,
            IConversionOperation { Type: { } target, Operand.Type: { } source } conversion
                when AlwaysConvertsTo(source, target) => conversion.Operand,
            _ => null
        };
    }

    /// <summary>The cases of a type as a switch on a value of that type sees them.</summary>
    public CaseSet GetCases(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        return GetCases(new Union(type, !type.IsUnion), cancellationToken);
    }

    public CaseSet GetCases(Union union, CancellationToken cancellationToken)
    {
        var known = union.BySubtypes ? _casesBySubtype : _casesByType;
        lock (_casesByType)
        {
            if (known.TryGetValue(union.Type, out var cases))
                return cases;

            var isComplete = true;
            var direct = union.BySubtypes
                ? ClosedCases(union.Type, cancellationToken, out isComplete)
                : union.Type.UnionCaseTypes;
            cases = new CaseSet(direct, isComplete ? ExpandClosedCases(direct, cancellationToken) : [], isComplete);
            known.Add(union.Type, cases);
            return cases;
        }
    }

    private static ImmutableArray<ITypeSymbol> ClosedCases(
        INamedTypeSymbol closed, CancellationToken cancellationToken, out bool isComplete)
    {
        var derived = closed.GetClosedDerivedTypeInfo(cancellationToken);
        isComplete = derived.IsComplete;
        return [.. derived.ClosedDerivedTypes];
    }

    // A closed case stands for its direct subtypes, also when it is a hand-written union itself: what such a
    // case holds in Value is not a subtype of the type being matched. Each step goes to a derived class, so
    // the expansion ends.
    private static ImmutableArray<ITypeSymbol> ExpandClosedCases(
        ImmutableArray<ITypeSymbol> direct, CancellationToken cancellationToken)
    {
        if (!direct.Any(static @case => @case.IsClosed))
            return direct;

        // A union can name a closed class and one of its subtypes; each leaf counts once.
        var leaves = ImmutableArray.CreateBuilder<ITypeSymbol>();
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var @case in direct)
        {
            if (@case is INamedTypeSymbol { TypeKind: TypeKind.Class, IsClosed: true } closed
                && ClosedCases(closed, cancellationToken, out var isComplete) is var nested && isComplete)
            {
                foreach (var leaf in ExpandClosedCases(nested, cancellationToken))
                    if (seen.Add(leaf))
                        leaves.Add(leaf);
            }
            else if (seen.Add(@case))
            {
                leaves.Add(@case);
            }
        }

        return leaves.ToImmutable();
    }

    public bool AlwaysConvertsTo(ITypeSymbol source, ITypeSymbol? target)
    {
        return target is not null && compilation.ClassifyConversion(source, target) is
            { IsIdentity: true } or { IsImplicit: true, IsReference: true } or { IsImplicit: true, IsBoxing: true };
    }

    public INamedTypeSymbol? GetTupleWithUnionElement(IOperation value, CancellationToken cancellationToken)
    {
        var original = ValueBeforeUpcast(value);
        if (original.Type is not INamedTypeSymbol { IsTupleType: true } tuple)
            return null;

        return tuple.TupleElements.Any(element => GetUnionType(element.Type, cancellationToken) is not null)
               || original is ITupleOperation tupleValue
               && tupleValue.Elements.Any(element => GetUnionOfExpression(element, cancellationToken) is not null)
            ? tuple
            : null;
    }

    /// <summary>
    ///     True when the pattern takes each case that the switched union gets later, or the switched tuple as a whole.
    ///     A catch-all on one of its properties or positions says nothing about the cases of the value.
    /// </summary>
    public bool CatchesSwitchedValue(IOperation value, IPatternOperation pattern, CancellationToken cancellationToken)
    {
        return CasesAt(pattern, value, cancellationToken) is { } cases
            ? cases.TakesNewCase(pattern) is Takes.Always
            : GetTupleWithUnionElement(value, cancellationToken) is { } tuple && TakesEveryTuple(pattern, tuple);
    }

    /// <summary>
    ///     The patterns on members, positions and elements with which the arm takes each case that a union there gets
    ///     later, and the name of that union. The arm decides and not the pattern alone: `not { Pet: _ }` takes no new
    ///     pet, `not { Pet: Cat }` takes each one.
    /// </summary>
    public IEnumerable<(SyntaxNode Pattern, string Union)> GetCatchAllsBelow(
        IOperation value, IPatternOperation arm, CancellationToken cancellationToken)
    {
        return CatchAllsBelow(new Arm(arm, value), arm, value, [], null, false, cancellationToken).Distinct();
    }

    // `negation` is the `not` that turns what is below it around. Beside an `and` it says nothing certain, because the
    // other side can leave only values without that place: `not { Pet: Cat } and null`.
    private IEnumerable<(SyntaxNode Pattern, string Union)> CatchAllsBelow(Arm arm, IPatternOperation pattern, IOperation? input,
        ImmutableArray<object> place, IPatternOperation? negation, bool isBesideAnd, CancellationToken cancellationToken)
    {
        IEnumerable<IPatternOperation> sameValue = pattern switch
        {
            INegatedPatternOperation negated => [negated.Pattern],
            IBinaryPatternOperation both => [both.LeftPattern, both.RightPattern],
            _ => []
        };
        if (pattern is INegatedPatternOperation)
            negation = negation is null ? pattern : null;
        else if (pattern is IBinaryPatternOperation { OperatorKind: not BinaryOperatorKind.Or } && negation is null)
            isBesideAnd = true;

        foreach (var part in sameValue)
            foreach (var found in CatchAllsBelow(arm, part, input, place, negation, isBesideAnd, cancellationToken))
                yield return found;

        foreach (var (step, below, belowInput) in Below(pattern, input))
        {
            var here = place.Add(step);
            if (CasesAt(below, belowInput, cancellationToken) is { } cases
                && (negation is null ? cases.TakesNewCase(below) is Takes.Always : !isBesideAnd && cases.TakesNewCase(below) is Takes.Never)
                && TakesNewCaseAt(here, 0, arm.Pattern, arm.Value, cancellationToken) is Takes.Always)
            {
                yield return (GetPatternSyntax(negation ?? below), cases.Name);
                continue;
            }

            foreach (var found in CatchAllsBelow(arm, below, belowInput, here, negation, isBesideAnd, cancellationToken))
                yield return found;
        }
    }

    /// <summary>What a pattern does with a new case at a place below it, or null when it does not look there.</summary>
    private Takes? TakesNewCaseAt(ImmutableArray<object> place, int depth, IPatternOperation pattern, IOperation? input,
        CancellationToken cancellationToken)
    {
        Takes? Ask(IPatternOperation part) => TakesNewCaseAt(place, depth, part, input, cancellationToken);

        switch (pattern)
        {
            case INegatedPatternOperation negated:
                return Ask(negated.Pattern) is { } inside ? Takes.Always - (int)inside : null;
            case IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } either:
                // A side that does not look there can take the value or not, whatever case it is.
                return (Ask(either.LeftPattern), Ask(either.RightPattern)) switch
                {
                    (Takes.Always, _) or (_, Takes.Always) => Takes.Always,
                    ({ } left, { } right) => UnionCases.Max(left, right),
                    _ => null
                };
            case IBinaryPatternOperation both:
                return Both(Ask(both.LeftPattern), Ask(both.RightPattern));
        }

        Takes? takes = null;
        foreach (var (step, below, belowInput) in Below(pattern, input))
            if (IsSameStep(step, place[depth]))
                takes = Both(takes, depth + 1 < place.Length
                    ? TakesNewCaseAt(place, depth + 1, below, belowInput, cancellationToken)
                    : CasesAt(below, belowInput, cancellationToken)?.TakesNewCase(below));

        return takes;
    }

    private static Takes? Both(Takes? left, Takes? right)
    {
        return left is { } one && right is { } other ? UnionCases.Min(one, other) : left ?? right;
    }

    private static bool IsSameStep(object left, object right)
    {
        return left is ISymbol member ? SymbolEqualityComparer.Default.Equals(member, right as ISymbol) : left.Equals(right);
    }

    /// <summary>
    ///     What a pattern looks at below its value: the step there, the pattern it holds against it and, for an element of
    ///     a tuple that the switch writes out, the expression. An element of a list pattern is a step of its own, because
    ///     `[_, Cat]` and `[.., Cat]` need not mean the same element.
    /// </summary>
    private IEnumerable<(object Step, IPatternOperation Pattern, IOperation? Input)> Below(IPatternOperation pattern, IOperation? input)
    {
        switch (pattern)
        {
            case IRecursivePatternOperation recursive:
                var written = input is null ? null : ValueBeforeUpcast(input) as ITupleOperation;
                for (var i = 0; i < recursive.DeconstructionSubpatterns.Length; i++)
                    yield return (i, recursive.DeconstructionSubpatterns[i], i < written?.Elements.Length ? written.Elements[i] : null);

                foreach (var property in recursive.PropertySubpatterns)
                    yield return ((object?)(property.Member as IMemberReferenceOperation)?.Member ?? property, property.Pattern, null);

                break;
            case IListPatternOperation list:
                foreach (var element in list.Patterns)
                    yield return (element, element, null);

                break;
            case ISlicePatternOperation { Pattern: { } rest }:
                yield return (rest, rest, null);
                break;
        }
    }

    /// <summary>The cases of the union that a pattern is held against, or null when that is no union.</summary>
    private UnionCases? CasesAt(IPatternOperation pattern, IOperation? input, CancellationToken cancellationToken)
    {
        var (isReadFromValue, isUpcastWrapper) = (false, false);
        var union = (input is null ? null : GetUnionOfExpression(input, cancellationToken, out isReadFromValue, out isUpcastWrapper))
                    ?? GetUnionType(pattern.InputType, cancellationToken);
        return union is { } found
            ? UnionCases.Of(found, GetCases(found, cancellationToken), isReadFromValue, compilation, cancellationToken, isUpcastWrapper)
            : null;
    }

    /// <summary>True for a pattern that takes the tuple as a whole; what stands at its positions is judged on its own.</summary>
    private bool TakesEveryTuple(IPatternOperation pattern, ITypeSymbol tuple)
    {
        if (GetPatternSyntax(pattern) is VarPatternSyntax)
            return true;

        return pattern switch
        {
            IDiscardPatternOperation or IDeclarationPatternOperation { MatchesNull: true } => true,
            INegatedPatternOperation negated => !TakesEveryTuple(negated.Pattern, tuple),
            IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.Or } either
                => TakesEveryTuple(either.LeftPattern, tuple) || TakesEveryTuple(either.RightPattern, tuple),
            IBinaryPatternOperation both => TakesEveryTuple(both.LeftPattern, tuple) && TakesEveryTuple(both.RightPattern, tuple),
            ITypePatternOperation type => AlwaysConvertsTo(tuple, type.MatchedType),
            IDeclarationPatternOperation declaration => AlwaysConvertsTo(tuple, declaration.MatchedType),
            IRecursivePatternOperation
                { Syntax: RecursivePatternSyntax { PositionalPatternClause: null, PropertyPatternClause.Subpatterns.Count: 0 } } recursive
                => AlwaysConvertsTo(tuple, recursive.MatchedType),
            _ => false
        };
    }

    /// <summary>The pattern as it is written, without the parentheses around it.</summary>
    public static SyntaxNode GetPatternSyntax(IPatternOperation pattern)
    {
        var syntax = pattern.Syntax;
        while (UnwrapPattern(syntax) is { } inner)
            syntax = inner;

        return syntax is VariableDesignationSyntax { Parent: VarPatternSyntax variable } ? variable : syntax;
    }

    private static SyntaxNode? UnwrapPattern(SyntaxNode syntax)
    {
        return syntax switch
        {
            ParenthesizedPatternSyntax parenthesized => parenthesized.Pattern,
            ParenthesizedExpressionSyntax parenthesized => parenthesized.Expression,
            ConstantPatternSyntax constant => constant.Expression,
            _ => null
        };
    }

    /// <summary>The pattern of an arm or label and the value it is held against.</summary>
    private readonly struct Arm(IPatternOperation pattern, IOperation value)
    {
        public IPatternOperation Pattern { get; } = pattern;

        public IOperation Value { get; } = value;
    }

    /// <summary>A union as a switch sees it: the type, and which of its case lists applies.</summary>
    public readonly struct Union(INamedTypeSymbol type, bool bySubtypes, ITypeParameterSymbol? typeParameter = null)
    {
        public INamedTypeSymbol Type { get; } = type;

        /// <summary>
        ///     True when the cases are the direct subtypes of a closed class. False when they are the case
        ///     types of a <c>union</c> declaration or a hand-written union.
        /// </summary>
        public bool BySubtypes { get; } = bySubtypes;

        /// <summary>The constrained type parameter when the switched type is generic (e.g. <c>T where T : Shape</c>).</summary>
        public ITypeParameterSymbol? TypeParameter { get; } = typeParameter;
    }

    public sealed class CaseSet(ImmutableArray<ITypeSymbol> direct, ImmutableArray<ITypeSymbol> leaves, bool isComplete)
    {
        public ImmutableArray<ITypeSymbol> Direct { get; } = direct;
        public ImmutableArray<ITypeSymbol> Leaves { get; } = leaves;
        public bool IsComplete { get; } = isComplete;
    }
}
