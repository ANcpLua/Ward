using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>The classes of a member table row (docs/model/purity.md).</summary>
[Flags]
internal enum MemberClasses
{
    None = 0,
    Total = 1,
    Partial = 2,
    Limit = 4,
    Hidden = 8,
    Effect = 16
}

/// <summary>One reviewed row of the member table.</summary>
internal sealed class MemberRow(
    MemberClasses classes,
    ImmutableArray<string> hiddenKinds,
    ImmutableArray<string> effectTargets,
    Precondition? precondition,
    string instead,
    Precondition? hiddenUnless)
{
    /// <summary>What an <c>effect</c> row writes: <c>this</c> for the receiver, a parameter name, or <c>global</c>.</summary>
    public const string Receiver = "this";

    /// <summary>The target of an <c>effect</c> row that changes process-wide state.</summary>
    public const string Global = "global";

    private MemberClasses Classes { get; } = classes;

    /// <summary>The kinds of a <c>hidden</c> row: clock, timezone, culture, platform, hash, random, global.</summary>
    public ImmutableArray<string> HiddenKinds { get; } = hiddenKinds;

    /// <summary>
    ///     The targets of an <c>effect</c> row, in their order: <see cref="Receiver" />, parameter names in signature
    ///     order, <see cref="Global" />.
    /// </summary>
    public ImmutableArray<string> EffectTargets { get; } = effectTargets;

    /// <summary>The condition under which a <c>partial</c> member does not fail, or null when none is written.</summary>
    public Precondition? Precondition { get; } = precondition;

    /// <summary>What the reader writes instead; empty for rows that nothing reports.</summary>
    public string Instead { get; } = instead;

    /// <summary>The condition under which a <c>hidden</c> member reads none of its hidden inputs, or null when none is written.</summary>
    public Precondition? HiddenUnless { get; } = hiddenUnless;

    public bool Is(MemberClasses kind)
    {
        return (Classes & kind) != 0;
    }
}

/// <summary>
///     The classified members of the Pure types, keyed by the documentation-comment id of their original definition.
///     The rows come from <c>Functional/MemberTable.tsv</c>, which the build writes into <see cref="Rows" />. A member
///     without a row is trusted.
/// </summary>
internal static partial class MemberTable
{
    private static readonly Lazy<Dictionary<string, MemberRow>> Table = new(Parse);
    private static readonly ConditionalWeakTable<ISymbol, StrongBox<MemberRow?>> Found = new();

    /// <summary>The row of a method, constructor, operator, field or property (by its P: id).</summary>
    public static MemberRow? Find(ISymbol member)
    {
        var definition = member.OriginalDefinition;
        return Found.GetValue(definition, static symbol => new StrongBox<MemberRow?>(Lookup(symbol))).Value;
    }

    /// <summary>
    ///     The row for one accessor of a property. A property whose getter and setter differ is keyed by accessor
    ///     (<c>M:T.get_X</c>, <c>M:T.set_X</c>); otherwise its P: row covers both. So the accessor's id comes first and
    ///     the property's id second.
    /// </summary>
    public static MemberRow? Find(IPropertySymbol property, bool setter)
    {
        var definition = property.OriginalDefinition;
        var accessor = setter ? definition.SetMethod : definition.GetMethod;
        // An override that declares one accessor inherits the other from the property it overrides.
        for (var overridden = definition.OverriddenProperty; accessor is null && overridden is not null;
             overridden = overridden.OverriddenProperty)
            accessor = setter ? overridden.OriginalDefinition.SetMethod : overridden.OriginalDefinition.GetMethod;

        accessor = accessor?.AssociatedExtensionImplementation ?? accessor;
        return (accessor is null ? null : Find(accessor)) ?? Find(definition);
    }

    private static MemberRow? Lookup(ISymbol definition)
    {
        // Every row belongs to a type of a System namespace; other members need no id.
        return SystemTypes.IsDeclaredInSystem(definition.ContainingType)
               && definition.GetDocumentationCommentId() is { } id
               && Table.Value.TryGetValue(id, out var row)
            ? row
            : null;
    }

    private static Dictionary<string, MemberRow> Parse()
    {
        var table = new Dictionary<string, MemberRow>(StringComparer.Ordinal);
        foreach (var line in Encoding.UTF8.GetString(Rows.ToArray()).Split('\n'))
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var columns = line.TrimEnd('\r').Split('\t');
            var classes = MemberClasses.None;
            var hidden = ImmutableArray.CreateBuilder<string>();
            var effects = ImmutableArray.CreateBuilder<string>();
            foreach (var name in Column(columns, 1).Split(','))
            {
                if (name.StartsWith("effect(", StringComparison.Ordinal) && name.EndsWith(")", StringComparison.Ordinal))
                {
                    classes |= MemberClasses.Effect;
                    effects.Add(name.Substring(7, name.Length - 8));
                    continue;
                }

                if (name.StartsWith("hidden(", StringComparison.Ordinal) && name.EndsWith(")", StringComparison.Ordinal))
                {
                    classes |= MemberClasses.Hidden;
                    hidden.Add(name.Substring(7, name.Length - 8));
                    continue;
                }

                classes |= name switch
                {
                    "total" => MemberClasses.Total,
                    "partial" => MemberClasses.Partial,
                    "limit" => MemberClasses.Limit,
                    // scripts/member_table.py rejects such a row; a member without a known class is trusted.
                    _ => MemberClasses.None
                };
            }

            table[columns[0]] = new MemberRow(classes, hidden.ToImmutable(), effects.ToImmutable(), Precondition.Parse(Column(columns, 2)),
                Column(columns, 3), Precondition.Parse(Column(columns, 4)));
        }

        return table;
    }

    private static string Column(string[] columns, int index)
    {
        return index < columns.Length ? columns[index].Trim() : "";
    }
}

/// <summary>
///     The precondition of a <c>partial</c> row: comparisons of sums of parameters, the size <c>n</c> and literals,
///     and facts that the analyzer decides from the use (<see cref="MemberFacts" />), joined by <c>!</c>,
///     <c>&amp;&amp;</c> and <c>||</c>; or <c>HasValue</c> alone for <c>Nullable&lt;T&gt;.Value</c>. The grammar is the
///     one <c>scripts/member_table.py</c> checks.
/// </summary>
internal abstract class Precondition
{
    /// <summary>The variable that stands for the size of the receiver, or of the first argument of a static member.</summary>
    public const string Size = "n";

    /// <summary>Parses a precondition; null for an empty text or a text outside the grammar.</summary>
    public static Precondition? Parse(string text)
    {
        if (text.Length == 0)
            return null;

        if (text == "HasValue")
            return new NullableHasValue();

        var parser = new Parser(text);
        var result = parser.Disjunction();
        return result is not null && parser.AtEnd ? result : null;
    }

    public abstract bool UsesSize { get; }

    public sealed class NullableHasValue : Precondition
    {
        public override bool UsesSize => false;
    }

    public sealed class Negation(Precondition operand) : Precondition
    {
        public Precondition Operand { get; } = operand;
        public override bool UsesSize => Operand.UsesSize;
    }

    public sealed class Junction(ImmutableArray<Precondition> operands, bool conjunction) : Precondition
    {
        public ImmutableArray<Precondition> Operands { get; } = operands;
        public bool Conjunction { get; } = conjunction;
        public override bool UsesSize => Operands.Any(static operand => operand.UsesSize);
    }

    /// <summary>
    ///     A fact such as <c>comparable(T)</c> or <c>format(format)</c>: its name and the parameter or type parameter
    ///     names it takes.
    /// </summary>
    public sealed class Fact(string name, ImmutableArray<string> arguments) : Precondition
    {
        public string Name { get; } = name;
        public ImmutableArray<string> Arguments { get; } = arguments;
        public override bool UsesSize => false;
    }

    public sealed class Comparison(ImmutableArray<Term> left, BinaryOperatorKind kind, ImmutableArray<Term> right) : Precondition
    {
        public ImmutableArray<Term> Left { get; } = left;
        public BinaryOperatorKind Kind { get; } = kind;
        public ImmutableArray<Term> Right { get; } = right;

        public override bool UsesSize => Left.Any(static term => term.Variable == Size) || Right.Any(static term => term.Variable == Size);
    }

    /// <summary>A signed variable or literal of a sum.</summary>
    public sealed class Term(bool negative, string? variable, decimal? exact, double approximate)
    {
        public bool Negative { get; } = negative;

        /// <summary>A parameter name or <see cref="Size" />; null for a literal.</summary>
        public string? Variable { get; } = variable;

        /// <summary>The literal as a decimal, or null when it lies outside the decimal range.</summary>
        public decimal? Exact { get; } = exact;

        public double Approximate { get; } = approximate;
    }

    private sealed class Parser(string text)
    {
        private int _position;

        public bool AtEnd
        {
            get
            {
                SkipSpaces();
                return _position == text.Length;
            }
        }

        public Precondition? Disjunction()
        {
            return Chain("||", Conjunction, false);
        }

        private Precondition? Conjunction()
        {
            return Chain("&&", Unary, true);
        }

        private Precondition? Chain(string separator, Func<Precondition?> operand, bool conjunction)
        {
            var operands = ImmutableArray.CreateBuilder<Precondition>();
            do
            {
                if (operand() is not { } next)
                    return null;

                operands.Add(next);
            } while (Take(separator));

            return operands.Count == 1 ? operands[0] : new Junction(operands.ToImmutable(), conjunction);
        }

        private Precondition? Unary()
        {
            if (Take("!"))
                return Unary() is { } operand ? new Negation(operand) : null;

            if (Take("("))
                return Disjunction() is { } inner && Take(")") ? inner : null;

            if (ReadFact() is { } fact)
                return fact;

            if (Sum() is not { } left)
                return null;

            var kind = Take("==") ? BinaryOperatorKind.Equals
                : Take("!=") ? BinaryOperatorKind.NotEquals
                : Take("<=") ? BinaryOperatorKind.LessThanOrEqual
                : Take(">=") ? BinaryOperatorKind.GreaterThanOrEqual
                : Take("<") ? BinaryOperatorKind.LessThan
                : Take(">") ? BinaryOperatorKind.GreaterThan
                : BinaryOperatorKind.None;
            return kind != BinaryOperatorKind.None && Sum() is { } right ? new Comparison(left, kind, right) : null;
        }

        /// <summary>A fact <c>name(argument, …)</c>; null, with the position unchanged, when none starts here.</summary>
        private Fact? ReadFact()
        {
            SkipSpaces();
            var start = _position;
            if (Name() is not { } name || !MemberFacts.Names.Contains(name) || !Take("("))
            {
                _position = start;
                return null;
            }

            var arguments = ImmutableArray.CreateBuilder<string>();
            do
            {
                SkipSpaces();
                if (Name() is not { } argument)
                    return null;

                arguments.Add(argument);
            } while (Take(","));

            return Take(")") ? new Fact(name, arguments.ToImmutable()) : null;
        }

        private string? Name()
        {
            var start = _position;
            if (_position >= text.Length || !(char.IsLetter(text[_position]) || text[_position] == '_'))
                return null;

            while (_position < text.Length && (char.IsLetterOrDigit(text[_position]) || text[_position] == '_'))
                _position++;

            return text.Substring(start, _position - start);
        }

        private ImmutableArray<Term>? Sum()
        {
            var terms = ImmutableArray.CreateBuilder<Term>();
            var negative = false;
            while (true)
            {
                if (ReadTerm(negative) is not { } term)
                    return null;

                terms.Add(term);
                if (Take("+"))
                    negative = false;
                else if (Take("-"))
                    negative = true;
                else
                    return terms.ToImmutable();
            }
        }

        private Term? ReadTerm(bool negative)
        {
            if (Take("-"))
                negative = !negative;

            SkipSpaces();
            var start = _position;
            if (_position < text.Length && (char.IsLetter(text[_position]) || text[_position] == '_'))
            {
                while (_position < text.Length && (char.IsLetterOrDigit(text[_position]) || text[_position] == '_'))
                    _position++;

                var name = text.Substring(start, _position - start);
                return name == "HasValue" ? null : new Term(negative, name, null, 0);
            }

            while (_position < text.Length && (char.IsDigit(text[_position]) || text[_position] is '.' or 'e' or 'E'
                       || text[_position] is '+' or '-' && _position > start && text[_position - 1] is 'e' or 'E'))
                _position++;

            var literal = text.Substring(start, _position - start);
            if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var approximate))
                return null;

            decimal? exact = decimal.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
            return new Term(negative, null, exact, approximate);
        }

        private bool Take(string token)
        {
            SkipSpaces();
            if (string.CompareOrdinal(text, _position, token, 0, token.Length) != 0)
                return false;

            // "<" is not the start of "<=", "!" not the start of "!=".
            if (token is "<" or ">" or "!" && _position + 1 < text.Length && text[_position + 1] == '=')
                return false;

            _position += token.Length;
            return true;
        }

        private void SkipSpaces()
        {
            while (_position < text.Length && text[_position] == ' ')
                _position++;
        }
    }
}
