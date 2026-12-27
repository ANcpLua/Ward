using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

// Positions: the result of IndexOf, LastIndexOf and their Any forms on a string, a span or a one-dimensional array is -1
// or a position in the searched collection (docs/rules/WD8302.md, known fact).
internal static partial class PartialUseGuards
{
    private static readonly ImmutableHashSet<string> SearchNames = ImmutableHashSet.Create(StringComparer.Ordinal,
        "IndexOf", "LastIndexOf", "IndexOfAny", "LastIndexOfAny", "IndexOfAnyExcept", "LastIndexOfAnyExcept",
        "IndexOfAnyInRange", "LastIndexOfAnyInRange", "IndexOfAnyExceptInRange", "LastIndexOfAnyExceptInRange");

    /// <summary>
    ///     The collection a search call searches and how far its last found position lies from the end: 1 for a search
    ///     that finds one element, so a found position is at most <c>n - 1</c>; <c>L</c> for an ordinal sequence search
    ///     whose needle is a constant non-empty text of length <c>L</c>, so a found position is at most <c>n - L</c>; 0
    ///     for any other search (by culture, with an empty or non-constant needle, or with <c>SearchValues&lt;string&gt;</c>),
    ///     since an empty needle, or one the culture ignores, matches at <c>n</c> or above <c>n - L</c> (measured
    ///     2026-12-01 and 2026-12-03: <c>"abc".LastIndexOf("", StringComparison.Ordinal)</c> and
    ///     <c>"abc".LastIndexOf("­", StringComparison.InvariantCulture)</c> are 3, <c>"".IndexOf('­',
    ///     StringComparison.InvariantCulture)</c> is 0, and <c>"ab".IndexOf("a­b", StringComparison.InvariantCulture)</c>
    ///     is 0 although <c>n - L = -1</c>). Null for a call that is no such search, and for the non-generic <c>Array</c>
    ///     search of an array that is not one-dimensional with lower bound 0, whose miss is its lower bound minus 1.
    /// </summary>
    private static (IOperation Searched, int Tail)? SearchOf(IInvocationOperation call)
    {
        var method = call.TargetMethod.ReducedFrom ?? call.TargetMethod;
        if (method.ReturnType.SpecialType != SpecialType.System_Int32 || !SearchNames.Contains(method.Name))
            return null;

        var definition = method.OriginalDefinition;
        var owner = definition.ContainingType;
        if (owner.SpecialType == SpecialType.System_String)
            return !definition.IsStatic && call.Instance is { } text ? (text, TextTail(definition, call)) : null;

        var array = owner.SpecialType == SpecialType.System_Array;
        if (!definition.IsStatic || !array && !Mutators.IsSystemType(owner, "MemoryExtensions"))
            return null;

        var searched = ArgumentOf(call, 0);
        if (searched is null)
            return null;

        if (array)
            return Unwrap(searched)?.Type is IArrayTypeSymbol { IsSZArray: true } ? (searched, 1) : null;

        return (searched, SpanTail(definition, call));
    }

    // string.IndexOf and LastIndexOf for a char or a Rune, ordinal by default or by a constant Ordinal or
    // OrdinalIgnoreCase, and IndexOfAny / LastIndexOfAny for a set of chars, find one element (tail 1).
    // string.IndexOf and LastIndexOf for a constant non-empty string with an explicit constant Ordinal or
    // OrdinalIgnoreCase find a sequence of that length (tail L); overloads without StringComparison compare by culture.
    private static int TextTail(IMethodSymbol definition, IInvocationOperation call)
    {
        if (definition.Parameters.IsEmpty)
            return 0;

        var needle = definition.Parameters[0].Type;
        if (needle.SpecialType == SpecialType.System_Char
            || needle is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Char }
            || SystemTypes.IsNamed(needle, "System.Text", "Rune"))
            return HasNonOrdinalComparison(call) ? 0 : 1;

        if (definition.Name is not ("IndexOf" or "LastIndexOf")
            || needle.SpecialType != SpecialType.System_String
            || !HasOrdinalComparison(call))
            return 0;

        return ArgumentOf(call, 0) is { } value ? ConstantTextLength(value) : 0;
    }

    // MemoryExtensions: IndexOf and LastIndexOf for one value of the element type, and the Any forms except
    // SearchValues<string>, find one element (tail 1). IndexOf and LastIndexOf for a ReadOnlySpan sequence whose needle
    // is a constant non-empty text, either via a two-parameter ordinal overload or with constant Ordinal or
    // OrdinalIgnoreCase, find a sequence of that length (tail L).
    private static int SpanTail(IMethodSymbol definition, IInvocationOperation call)
    {
        if (definition.Parameters.Length < 2)
            return 0;

        if (definition.Name.Contains("Any"))
            return definition.Parameters.Any(static parameter => parameter.Type is INamedTypeSymbol { Name: "SearchValues", Arity: 1 } values
                                                                 && values.TypeArguments[0].SpecialType == SpecialType.System_String)
                ? 0
                : 1;

        var needle = definition.Parameters[1].Type;
        if (needle is ITypeParameterSymbol)
            return 1;

        if (definition.Name is not ("IndexOf" or "LastIndexOf")
            || !SystemTypes.IsNamed(needle, "System", "ReadOnlySpan", 1))
            return 0;

        var ordinal = definition.Parameters.Length == 2
                      || definition.Parameters.Length == 3 && HasOrdinalComparison(call);
        if (!ordinal)
            return 0;

        return ArgumentOf(call, 1) is { } value ? ConstantTextLength(value) : 0;
    }

    // The argument at parameter ordinal of the declared method, taking a reduced extension call's receiver as ordinal 0.
    private static IOperation? ArgumentOf(IInvocationOperation call, int ordinal)
    {
        if (call.TargetMethod.ReducedFrom is not null)
        {
            if (ordinal == 0)
                return call.Instance;

            ordinal--;
        }

        return call.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == ordinal)?.Value;
    }

    private static bool IsOrdinalConstant(IOperation comparison)
    {
        return comparison.ConstantValue is { HasValue: true, Value: (int)StringComparison.Ordinal or (int)StringComparison.OrdinalIgnoreCase };
    }

    private static bool HasNonOrdinalComparison(IInvocationOperation call)
    {
        foreach (var argument in call.Arguments)
            if (Mutators.IsSystemType(argument.Parameter?.Type, "StringComparison") && !IsOrdinalConstant(argument.Value))
                return true;

        return false;
    }

    private static bool HasOrdinalComparison(IInvocationOperation call)
    {
        var found = false;
        foreach (var argument in call.Arguments)
        {
            if (!Mutators.IsSystemType(argument.Parameter?.Type, "StringComparison"))
                continue;

            if (!IsOrdinalConstant(argument.Value))
                return false;

            found = true;
        }

        return found;
    }

    // The length of a constant non-empty string, also after an implicit or explicit conversion or AsSpan() to a span.
    private static int ConstantTextLength(IOperation needle)
    {
        var value = FormatFacts.Text(needle);
        while (value is IInvocationOperation asSpan && WholeTextAsSpan(asSpan) is { } text)
            value = FormatFacts.Text(text);

        return value.ConstantValue is { HasValue: true, Value: string { Length: > 0 } constant } ? constant.Length : 0;
    }

    private static IOperation? WholeTextAsSpan(IInvocationOperation call)
    {
        var definition = (call.TargetMethod.ReducedFrom ?? call.TargetMethod).OriginalDefinition;
        return definition is { IsStatic: true, Name: "AsSpan", Parameters.Length: 1 }
               && Mutators.IsSystemType(definition.ContainingType, "MemoryExtensions")
               && definition.Parameters[0].Type.SpecialType == SpecialType.System_String
            ? ArgumentOf(call, 0)
            : null;
    }

    private sealed partial class Guard
    {
        // The variable that stands for the result of each search call the guard reads, and the known facts about them.
        private readonly Dictionary<IOperation, Linear> _positions = new();
        private readonly HashSet<int> _positionVariables = [];
        private readonly List<Formula> _positionFacts = [];

        /// <summary>
        ///     The result <c>r</c> of a search call, a variable with the known facts <c>r &gt;= -1</c> and, when the call
        ///     searches the collection of the use and its size is the same from the call to the use, <c>r &lt;= n - 1</c>
        ///     for a search that finds one element, <c>r == -1 || (r &gt;= 0 &amp;&amp; r &lt;= n - L)</c> for an ordinal
        ///     sequence search with a constant non-empty text of length <c>L</c>, and <c>r &lt;= n</c> for any other.
        ///     Null for any other call.
        /// </summary>
        private Linear? Position(IInvocationOperation call)
        {
            if (_positions.TryGetValue(call, out var known))
                return known;

            if (SearchOf(call) is not { } search)
                return null;

            _variables.Add(new Variable(call, null));
            var index = _variables.Count - 1;
            var result = Linear.Of(index);
            _positions[call] = result;
            _positionVariables.Add(index);
            _positionFacts.Add(Compare(result, BinaryOperatorKind.GreaterThanOrEqual, Linear.Constant(-1)));
            if (SearchesTheCollection(search.Searched) && Linear.Of(SizeVariable).Minus(Linear.Constant(search.Tail)) is { } last)
            {
                var upper = Compare(result, BinaryOperatorKind.LessThanOrEqual, last);
                _positionFacts.Add(search.Tail > 1
                    ? Formula.Or(Compare(result, BinaryOperatorKind.Equals, Linear.Constant(-1)),
                        Formula.And(Compare(result, BinaryOperatorKind.GreaterThanOrEqual, Linear.Zero), upper))
                    : upper);
            }

            return result;
        }

        /// <summary>
        ///     True when the search reads the collection of the use and nothing writes it from that read to the use. The
        ///     search reads its receiver or first argument before its other arguments run, and a span receiver is passed
        ///     by reference, so a write inside the arguments of the search or of the use counts as well, unlike a read of
        ///     a subject there.
        /// </summary>
        private bool SearchesTheCollection(IOperation searched)
        {
            if (!IsCollection(searched) || _collectionPath is not { } path)
                return false;

            var registering = _registering;
            _registering = false;
            try
            {
                if (!SizeStable(searched))
                    return false;
            }
            finally
            {
                _registering = registering;
            }

            var tree = _use.Syntax.SyntaxTree;
            var start = searched.Syntax.Span.End;
            var end = _use.Syntax.Span.End;
            return !WrittenAs(path).Any(symbol => _body.Of(symbol).EndingWithin(start, end)
                .Any(write => write.Operation.Syntax.SyntaxTree == tree));
        }

        // A search result plus or minus a constant, which a local can hold for the guard.
        private bool IsPositionPlusConstant(Linear value)
        {
            return value.VariableCount == 1 && value.Variables.First() is var variable
                                            && _positionVariables.Contains(variable) && value.IsVariablePlusConstant(variable);
        }
    }
}
