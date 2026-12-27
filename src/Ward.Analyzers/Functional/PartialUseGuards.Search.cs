using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace Ward.Functional;

// The search: formulas in three-valued logic over mixed integer and decimal difference bounds, and the search for a
// bad state. Edges between two integral variables are rounded to whole inclusive bounds (x - y <= c); edges touching a
// decimal variable keep their exact decimal value and strictness (x - y <= c or x - y < c).
internal static partial class PartialUseGuards
{
    // Upper magnitude for intermediate transitive sums, well below decimal.MaxValue so sums never overflow.
    private const decimal MaxBound = 1_000_000_000_000_000_000m;

    // Disjunctions the search may split before it gives up and reports the use.
    private const int SearchLimit = 4096;

    // Past this depth a formula counts as possible. Reading conditions stops at a far smaller depth.
    private const int PossibleDepthLimit = 512;

    /// <summary>
    ///     Adds two <see cref="decimal" /> values only when the result fits within <see cref="MaxBound" /> without
    ///     losing any low-order decimal digits to 96-bit rounding.
    /// </summary>
    private static bool TryAddExact(decimal left, decimal right, out decimal sum)
    {
        if (Math.Abs(left) > MaxBound || Math.Abs(right) > MaxBound)
        {
            sum = 0m;
            return false;
        }

        sum = left + right;
        return Math.Abs(sum) <= MaxBound && sum - left == right && sum - right == left;
    }

    private static Edge Normalize(decimal value, bool strict, bool bothIntegral)
    {
        if (!bothIntegral)
            return new Edge(value, strict, true);

        var whole = strict ? Math.Ceiling(value) - 1m : Math.Floor(value);
        return new Edge(whole, false, true);
    }

    /// <summary>
    ///     The two-valued condition under which a three-valued formula is not false (<paramref name="positive" />)
    ///     or not true. Each unknown can then be true, so it becomes true; negations end at the bounds. A weaker
    ///     result only adds reports, so a formula nested beyond the limit counts as possible.
    /// </summary>
    private static Formula Possible(Formula formula, bool positive, int depth = 0)
    {
        if (depth > PossibleDepthLimit)
            return Formula.True;

        switch (formula)
        {
            case Formula.Truth truth:
                return Formula.Constant(truth.Value == positive);
            case Formula.Negation negation:
                return Possible(negation.Operand, !positive, depth + 1);
            case Formula.Junction junction:
                var parts = new Formula[junction.Operands.Length];
                for (var index = 0; index < parts.Length; index++)
                    parts[index] = Possible(junction.Operands[index], positive, depth + 1);

                return Formula.All(parts, junction.Conjunction == positive);
            case Formula.Bounded bound:
                return positive ? bound : Formula.Bound(bound.Y, bound.X, -bound.C, !bound.Strict, bound.BothIntegral);
            default:
                return Formula.True;
        }
    }

    private static Edge[] NewBounds(int variables)
    {
        var bounds = new Edge[variables * variables];
        for (var index = 0; index < variables; index++)
            bounds[index * variables + index] = Edge.Zero;

        return bounds;
    }

    /// <summary>
    ///     Searches for values of <paramref name="isIntegral" /> variables (integers where true, decimals/reals where
    ///     false) that satisfy <paramref name="goal" />, splitting each disjunction and closing the difference bounds
    ///     after each new bound. Past <see cref="SearchLimit" /> splits it answers yes, so the use is reported.
    /// </summary>
    private static bool Satisfiable(Formula goal, bool[] isIntegral)
    {
        var size = isIntegral.Length;
        var budget = SearchLimit;
        var branches = new Stack<(ImmutableStack<Formula> Goals, ImmutableStack<Formula.Junction> Choices, Edge[] Bounds)>();
        branches.Push((ImmutableStack.Create(goal), ImmutableStack<Formula.Junction>.Empty, NewBounds(size)));
        var open = new List<Formula>();
        while (branches.Count > 0)
        {
            var (goals, choices, bounds) = branches.Pop();
            var consistent = true;
            while (consistent)
            {
                if (goals.IsEmpty)
                {
                    // Every bound is in; now the disjunctions, one at a time.
                    if (choices.IsEmpty)
                        return true;

                    choices = choices.Pop(out var choice);
                    open.Clear();
                    var implied = false;
                    foreach (var option in choice.Operands)
                    {
                        var fit = Admits(bounds, size, option);
                        if (fit == Fit.Implied)
                        {
                            implied = true;
                            break;
                        }

                        if (fit == Fit.Open)
                            open.Add(option);
                    }

                    if (implied)
                        continue;

                    switch (open.Count)
                    {
                        case 0:
                            consistent = false;
                            continue;
                        case 1:
                            goals = goals.Push(open[0]);
                            continue;
                    }

                    if (--budget < 0)
                        return true;

                    branches.Push((ImmutableStack.Create(Formula.All(open.Skip(1).ToList(), false)), choices,
                        (Edge[])bounds.Clone()));
                    goals = goals.Push(open[0]);
                    continue;
                }

                goals = goals.Pop(out var next);
                switch (next)
                {
                    case Formula.Truth truth:
                        consistent = truth.Value;
                        break;
                    case Formula.Junction { Conjunction: true } all:
                        foreach (var operand in all.Operands)
                            goals = goals.Push(operand);
                        break;
                    case Formula.Junction either:
                        choices = choices.Push(either);
                        break;
                    case Formula.Bounded bound:
                        consistent = Tighten(bounds, isIntegral, bound.X, bound.Y, new Edge(bound.C, bound.Strict, true));
                        break;
                    default:
                        return true;
                }
            }
        }

        return false;
    }

    private enum Fit
    {
        Open,
        Implied,
        Excluded
    }

    // Whether the closed bounds already imply an option, or leave no room for it. A conjunction is excluded when
    // one of its bounds is, and implied when all are.
    private static Fit Admits(Edge[] bounds, int size, Formula option)
    {
        if (option is not Formula.Junction { Conjunction: true } all)
            return Single(bounds, size, option);

        var result = Fit.Implied;
        foreach (var operand in all.Operands)
        {
            var fit = Single(bounds, size, operand);
            if (fit == Fit.Excluded)
                return Fit.Excluded;

            if (fit == Fit.Open)
                result = Fit.Open;
        }

        return result;
    }

    private static Fit Single(Edge[] bounds, int size, Formula option)
    {
        switch (option)
        {
            case Formula.Truth truth:
                return truth.Value ? Fit.Implied : Fit.Excluded;
            case Formula.Bounded bound:
                var edge = new Edge(bound.C, bound.Strict, true);
                if (bounds[bound.X * size + bound.Y].TighterOrEqual(edge))
                    return Fit.Implied;

                var opposite = bounds[bound.Y * size + bound.X];
                return opposite.Finite && TryAddExact(opposite.Value, edge.Value, out var sum)
                                       && (sum < 0m || sum == 0m && (opposite.Strict || edge.Strict))
                    ? Fit.Excluded
                    : Fit.Open;
            default:
                return Fit.Open;
        }
    }

    // bounds[x * size + y] is the least known upper bound of x - y. Transitive sums that would round or exceed
    // MaxBound are skipped (sound: leaves the upper bound looser). When a path through a decimal variable yields a
    // fractional or strict bound between two integral variables, it is tightened to a whole bound and propagated.
    private static bool Tighten(Edge[] bounds, bool[] isIntegral, int x, int y, Edge added)
    {
        var size = isIntegral.Length;
        if (bounds[x * size + y].TighterOrEqual(added))
            return true;

        Stack<(int X, int Y, Edge Bound)>? extra = null;
        var extraBudget = size * size * 4;
        var currentX = x;
        var currentY = y;
        var currentEdge = added;
        while (true)
        {
            for (var i = 0; i < size; i++)
            {
                var toX = bounds[i * size + currentX];
                if (!toX.Finite)
                    continue;

                for (var j = 0; j < size; j++)
                {
                    var fromY = bounds[currentY * size + j];
                    if (!fromY.Finite)
                        continue;

                    if (!TryAddExact(toX.Value, currentEdge.Value, out var first)
                        || !TryAddExact(first, fromY.Value, out var sum))
                        continue;

                    var raw = new Edge(sum, toX.Strict || currentEdge.Strict || fromY.Strict, true);
                    var bothIntegral = isIntegral[i] && isIntegral[j];
                    var candidate = bothIntegral ? Normalize(raw.Value, raw.Strict, true) : raw;
                    if (i == j && candidate.IsNegative)
                        return false;

                    var slot = i * size + j;
                    if (bounds[slot].TighterOrEqual(candidate))
                        continue;

                    bounds[slot] = candidate;
                    if (bothIntegral && !raw.TighterOrEqual(candidate) && extraBudget > 0)
                    {
                        extraBudget--;
                        extra ??= new Stack<(int X, int Y, Edge Bound)>();
                        extra.Push((i, j, candidate));
                    }
                }
            }

            if (extra is null || extra.Count == 0)
                return true;

            (currentX, currentY, currentEdge) = extra.Pop();
        }
    }

    /// <summary>An upper bound <c>x - y &lt;= Value</c> (or <c>&lt; Value</c> when <see cref="Strict" />), or absent.</summary>
    private readonly struct Edge(decimal value, bool strict, bool finite)
    {
        public static Edge Zero => new(0m, false, true);

        public decimal Value { get; } = value;
        public bool Strict { get; } = strict;
        public bool Finite { get; } = finite;
        public bool IsNegative => Finite && (Value < 0m || Value == 0m && Strict);

        public bool TighterOrEqual(Edge other)
        {
            return !other.Finite || Finite && (Value < other.Value || Value == other.Value && (Strict || !other.Strict));
        }
    }

    /// <summary>
    ///     A condition in three-valued logic over bounds <c>x - y &lt;= c</c> or <c>x - y &lt; c</c>. Variable 0 is
    ///     zero, so <c>x - 0 &lt;= c</c> bounds a single variable. Conjunctions and disjunctions are n-ary, so a long
    ///     path condition stays one level deep.
    /// </summary>
    private abstract class Formula
    {
        public static Formula True { get; } = new Truth(true);
        public static Formula False { get; } = new Truth(false);
        public static Formula Unknown { get; } = new Unknowable();

        public static Formula Constant(bool value)
        {
            return value ? True : False;
        }

        public static Formula Bound(int x, int y, decimal c, bool strict, bool bothIntegral)
        {
            if (x == y)
                return Constant(strict ? c > 0m : c >= 0m);

            var normalized = Normalize(c, strict, bothIntegral);
            return new Bounded(x, y, normalized.Value, normalized.Strict, bothIntegral);
        }

        public static Formula Not(Formula operand)
        {
            return operand switch
            {
                Truth truth => Constant(!truth.Value),
                Unknowable => Unknown,
                Negation negation => negation.Operand,
                _ => new Negation(operand)
            };
        }

        public static Formula And(params Formula[] operands)
        {
            return All(operands, true);
        }

        public static Formula Or(params Formula[] operands)
        {
            return All(operands, false);
        }

        /// <summary>The conjunction or disjunction of <paramref name="operands" />, flattened into one junction.</summary>
        public static Formula All(IEnumerable<Formula> operands, bool conjunction)
        {
            var absorbing = conjunction ? False : True;
            var identity = conjunction ? True : False;
            var flat = ImmutableArray.CreateBuilder<Formula>();
            var unknown = false;
            foreach (var operand in operands)
            {
                if (operand == absorbing)
                    return absorbing;

                if (operand == identity)
                    continue;

                if (operand == Unknown)
                    unknown = true;
                else if (operand is Junction junction && junction.Conjunction == conjunction)
                    flat.AddRange(junction.Operands);
                else
                    flat.Add(operand);
            }

            if (flat.Count == 0)
                return unknown ? Unknown : identity;

            if (unknown)
                flat.Add(Unknown);

            return flat.Count == 1 ? flat[0] : new Junction(flat.ToImmutable(), conjunction);
        }

        public sealed class Truth(bool value) : Formula
        {
            public bool Value { get; } = value;
        }

        public sealed class Unknowable : Formula;

        public sealed class Negation(Formula operand) : Formula
        {
            public Formula Operand { get; } = operand;
        }

        public sealed class Junction(ImmutableArray<Formula> operands, bool conjunction) : Formula
        {
            public ImmutableArray<Formula> Operands { get; } = operands;
            public bool Conjunction { get; } = conjunction;
        }

        public sealed class Bounded(int x, int y, decimal c, bool strict, bool bothIntegral) : Formula
        {
            public int X { get; } = x;
            public int Y { get; } = y;
            public decimal C { get; } = c;
            public bool Strict { get; } = strict;
            public bool BothIntegral { get; } = bothIntegral;
        }
    }
}
