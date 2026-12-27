using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

// The path condition: everything that must be true for control to reach the use.
internal static partial class PartialUseGuards
{
    private static readonly ConditionalWeakTable<IOperation, StrongBox<bool>> ReachableEnds = new();

    // Every use in a member shares the answer for each branch.
    private static bool EndIsReachable(IOperation branch)
    {
        return ReachableEnds.GetValue(branch, static operation => new StrongBox<bool>(AnalyzeEnd(operation))).Value;
    }

    private static bool AnalyzeEnd(IOperation branch)
    {
        if (branch.Syntax is not StatementSyntax statement || branch.SemanticModel is not { } model
                                                           || !statement.DescendantNodesAndSelf().Any(static node =>
                                                               node is ReturnStatementSyntax or ThrowStatementSyntax
                                                                   or BreakStatementSyntax or ContinueStatementSyntax
                                                                   or GotoStatementSyntax or YieldStatementSyntax
                                                                   or WhileStatementSyntax or DoStatementSyntax
                                                                   or ForStatementSyntax))
            return true;

        var flow = model.AnalyzeControlFlow(statement);
        return flow is not { Succeeded: true, EndPointIsReachable: false };
    }

    private sealed partial class Guard
    {
        /// <summary>
        ///     The conjunction of the steps from the use out to the member body. Reading stops when the atoms pass
        ///     <see cref="AtomLimit" />; the use is then reported.
        /// </summary>
        private Formula PathCondition()
        {
            var steps = new List<Formula>();
            var skipBlock = false;
            for (var child = _use; child.Parent is { } parent && !_gaveUp; child = parent)
            {
                steps.Add(parent switch
                {
                    IConditionalOperation conditional when child == conditional.WhenTrue => Read(conditional.Condition),
                    IConditionalOperation conditional when child == conditional.WhenFalse => Formula.Not(Read(conditional.Condition)),
                    IWhileLoopOperation { ConditionIsTop: true, ConditionIsUntil: false, Condition: { } test } loop
                        when child == loop.Body => Read(test),
                    IForLoopOperation { Condition: { } test } loop when child == loop.Body || loop.AtLoopBottom.Contains(child)
                        => Read(test),
                    IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd, OperatorMethod: null } binary
                        when child == binary.RightOperand => Read(binary.LeftOperand),
                    IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalOr, OperatorMethod: null } binary
                        when child == binary.RightOperand => Formula.Not(Read(binary.LeftOperand)),
                    ISwitchExpressionArmOperation arm when child == arm.Value || child == arm.Guard
                        => ArmReached(arm, child == arm.Value),
                    IPatternCaseClauseOperation clause when child == clause.Guard => ClauseReached(clause, false),
                    ISwitchCaseOperation section when section.Body.Contains(child) => SectionReached(section),
                    ICatchClauseOperation { Filter: { } filter } handler when child == handler.Handler => Read(filter),
                    _ => Formula.True
                });

                var statements = parent switch
                {
                    IBlockOperation block => block.Operations,
                    ISwitchCaseOperation section => section.Body,
                    _ => default
                };
                if (!statements.IsDefault && !skipBlock)
                    AfterPrecedingIfs(statements, child, steps);

                // A local function can be called before its declaration, so the statements before it in its own
                // block prove nothing about its body.
                skipBlock = parent is ILocalFunctionOperation;
            }

            return Formula.All(steps, true);
        }

        private void AfterPrecedingIfs(ImmutableArray<IOperation> statements, IOperation child, List<Formula> steps)
        {
            foreach (var statement in statements)
            {
                if (statement == child || _gaveUp)
                    break;

                if (statement is not IConditionalOperation { Syntax: IfStatementSyntax, WhenTrue: var whenTrue } preceding)
                    continue;

                var trueLeaves = !EndIsReachable(whenTrue);
                var falseLeaves = preceding.WhenFalse is { } whenFalse && !EndIsReachable(whenFalse);
                if (!trueLeaves && !falseLeaves)
                    continue;

                var test = Read(preceding.Condition);
                if (trueLeaves)
                    steps.Add(Formula.Not(test));

                if (falseLeaves)
                    steps.Add(test);
            }
        }

        private Formula ArmReached(ISwitchExpressionArmOperation arm, bool includeGuard)
        {
            if (arm.Parent is not ISwitchExpressionOperation switchExpression)
                return Formula.Unknown;

            var input = InputOf(switchExpression.Value);
            var parts = new List<Formula> { Match(input, arm.Pattern) };
            if (includeGuard && arm.Guard is { } guard)
                parts.Add(Read(guard));

            foreach (var earlier in switchExpression.Arms)
            {
                if (earlier == arm || _gaveUp)
                    break;

                var matched = Match(input, earlier.Pattern);
                parts.Add(Formula.Not(earlier.Guard is { } earlierGuard ? Formula.And(matched, Read(earlierGuard)) : matched));
            }

            return Formula.All(parts, true);
        }

        // A section runs when one of its labels matches and no label of an earlier section does, or, with a default
        // label, when no label matches at all.
        private Formula SectionReached(ISwitchCaseOperation section)
        {
            if (section.Parent is not ISwitchOperation switchStatement)
                return Formula.Unknown;

            var fallback = section.Clauses.OfType<IDefaultCaseClauseOperation>().FirstOrDefault();
            if (section.Clauses.All(static clause => clause is IDefaultCaseClauseOperation))
                return fallback is null ? Formula.False : ClauseReached(fallback, true);

            var input = InputOf(switchStatement.Value);
            var own = new List<Formula>();
            foreach (var clause in section.Clauses)
                if (clause is not IDefaultCaseClauseOperation && !_gaveUp)
                    own.Add(ClauseMatches(clause, input, true));

            var parts = new List<Formula> { Formula.All(own, false) };
            foreach (var earlier in switchStatement.Cases)
            {
                if (earlier == section || _gaveUp)
                    break;

                foreach (var clause in earlier.Clauses)
                    if (clause is not IDefaultCaseClauseOperation)
                        parts.Add(Formula.Not(ClauseMatches(clause, input, true)));
            }

            var matched = Formula.All(parts, true);
            return fallback is null ? matched : Formula.Or(matched, ClauseReached(fallback, true));
        }

        // Case labels are tested in their written order; a default label is taken only when none matches.
        private Formula ClauseReached(ICaseClauseOperation clause, bool includeGuard)
        {
            if (clause.Parent?.Parent is not ISwitchOperation switchStatement)
                return Formula.Unknown;

            var input = InputOf(switchStatement.Value);
            var isDefault = clause is IDefaultCaseClauseOperation;
            var parts = new List<Formula>();
            if (!isDefault)
                parts.Add(ClauseMatches(clause, input, includeGuard));

            foreach (var earlier in switchStatement.Cases.SelectMany(static section => section.Clauses))
            {
                if (earlier == clause && !isDefault || _gaveUp)
                    break;

                if (earlier is not IDefaultCaseClauseOperation && earlier != clause)
                    parts.Add(Formula.Not(ClauseMatches(earlier, input, true)));
            }

            return Formula.All(parts, true);
        }

        private Formula ClauseMatches(ICaseClauseOperation clause, Input input, bool includeGuard)
        {
            switch (clause)
            {
                case ISingleValueCaseClauseOperation single:
                    return Atom() ? CompareInputs(input, BinaryOperatorKind.Equals, InputOf(single.Value)) : Formula.Unknown;
                case IPatternCaseClauseOperation pattern:
                    var matched = Match(input, pattern.Pattern);
                    return includeGuard && pattern.Guard is { } guard ? Formula.And(matched, Read(guard)) : matched;
                default:
                    return Formula.Unknown;
            }
        }
    }
}
