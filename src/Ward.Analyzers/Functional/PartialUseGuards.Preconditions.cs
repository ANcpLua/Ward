using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

// The precondition of a partial member from the member table, instantiated over the arguments of one use.
internal static partial class PartialUseGuards
{
    /// <summary>
    ///     A use of a member whose row is <c>partial</c> with a precondition. The bad states are the values of the
    ///     arguments, and of the size <c>n</c> of <see cref="MemberUse.Sized" />, for which the precondition does not hold.
    ///     A constant argument has its value; an argument the guard does not understand makes its comparisons unknown.
    ///     A fact holds or is unknown (<see cref="MemberFacts" />); a precondition that the facts and constants decide
    ///     needs no search.
    /// </summary>
    public static bool GuardsPrecondition(MemberUse use, Precondition precondition)
    {
        if (precondition is Precondition.NullableHasValue)
            return use.Operation is IPropertyReferenceOperation property && GuardsNullableValue(property);

        if (precondition.UsesSize && use.Sized is null)
            return false;

        var guard = new Guard(use.Operation, precondition.UsesSize ? use.Sized : null);
        var failure = guard.PreconditionFailure(precondition, use);
        return (failure == Formula.False || guard.Excludes(failure)) && (!precondition.UsesSize || guard.StoreKeepsSize());
    }

    private sealed partial class Guard
    {
        public Formula PreconditionFailure(Precondition precondition, MemberUse use)
        {
            _registering = true;
            try
            {
                return Formula.Not(Instantiate(precondition, use));
            }
            finally
            {
                _registering = false;
            }
        }

        private Formula Instantiate(Precondition precondition, MemberUse use)
        {
            switch (precondition)
            {
                case Precondition.Negation negation:
                    return Formula.Not(Instantiate(negation.Operand, use));
                case Precondition.Junction junction:
                    return Formula.All(junction.Operands.Select(operand => Instantiate(operand, use)).ToList(), junction.Conjunction);
                case Precondition.Fact fact:
                    // A fact that the use does not prove is unknown, never false, so a negated fact proves nothing.
                    return MemberFacts.Holds(fact, use) ? Formula.True : Formula.Unknown;
                case Precondition.Comparison comparison:
                    if (ConstantSum(comparison.Left, use) is { } left && ConstantSum(comparison.Right, use) is { } right)
                        return Formula.Constant(left.Holds(comparison.Kind, right));

                    return LinearSum(comparison.Left, use) is { } low && LinearSum(comparison.Right, use) is { } high
                        ? Compare(low, comparison.Kind, high)
                        : Formula.Unknown;
                default:
                    return Formula.Unknown;
            }
        }

        private Linear? LinearSum(ImmutableArray<Precondition.Term> terms, MemberUse use)
        {
            var sum = Linear.Zero;
            foreach (var term in terms)
            {
                Linear? value;
                if (term.Variable is null)
                    value = term.Exact is { } exact && Linear.InRange(exact) ? Linear.Constant(exact) : null;
                else if (term.Variable == Precondition.Size)
                    value = Linear.Of(SizeVariable);
                else if (use.Argument(term.Variable) is { } argument)
                {
                    _subjectOperands.Add(argument);
                    value = Numeric(argument);
                }
                else
                    value = null;

                if (value is null || (term.Negative ? sum.Minus(value) : sum.Plus(value)) is not { } next)
                    return null;

                sum = next;
            }

            return sum;
        }

        private static Number? ConstantSum(ImmutableArray<Precondition.Term> terms, MemberUse use)
        {
            var sum = new Number(0m, 0d);
            foreach (var term in terms)
            {
                Number value;
                if (term.Variable is null)
                    value = new Number(term.Exact, term.Approximate);
                else if (term.Variable != Precondition.Size && use.Argument(term.Variable) is { ConstantValue: { HasValue: true, Value: { } constant } }
                                                            && Number.Of(constant) is { } number)
                    value = number;
                else
                    return null;

                sum = term.Negative ? sum.Minus(value) : sum.Plus(value);
            }

            return sum;
        }
    }

    /// <summary>A constant: exact as a decimal when it fits, and as a double always.</summary>
    private readonly struct Number(decimal? exact, double approximate)
    {
        private decimal? Exact { get; } = exact;
        private double Approximate { get; } = approximate;

        public static Number? Of(object constant)
        {
            return constant switch
            {
                double number => new Number(null, number),
                float number => new Number(null, number),
                _ => Linear.ToDecimal(constant) is { } exact ? new Number(exact, (double)exact) : null
            };
        }

        public Number Plus(Number other)
        {
            return new Number(Add(Exact, other.Exact, 1), Approximate + other.Approximate);
        }

        public Number Minus(Number other)
        {
            return new Number(Add(Exact, other.Exact, -1), Approximate - other.Approximate);
        }

        private static decimal? Add(decimal? left, decimal? right, int sign)
        {
            if (left is not { } a || right is not { } b)
                return null;

            try
            {
                return a + sign * b;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        public bool Holds(BinaryOperatorKind kind, Number other)
        {
            if (Exact is { } a && other.Exact is { } b)
                return Compare(a.CompareTo(b), kind);

            var left = Approximate;
            var right = other.Approximate;
            // A comparison with NaN is false, except !=.
            if (double.IsNaN(left) || double.IsNaN(right))
                return kind == BinaryOperatorKind.NotEquals;

            return Compare(left.CompareTo(right), kind);
        }

        private static bool Compare(int order, BinaryOperatorKind kind)
        {
            return kind switch
            {
                BinaryOperatorKind.Equals => order == 0,
                BinaryOperatorKind.NotEquals => order != 0,
                BinaryOperatorKind.LessThan => order < 0,
                BinaryOperatorKind.LessThanOrEqual => order <= 0,
                BinaryOperatorKind.GreaterThan => order > 0,
                BinaryOperatorKind.GreaterThanOrEqual => order >= 0,
                _ => false
            };
        }
    }
}
