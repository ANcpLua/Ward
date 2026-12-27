using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ward.Functional;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional.Tests.Shared;

/// <summary>Numeric domain of one precondition variable (a parameter, setter <c>value</c>, or size <c>n</c>).</summary>
internal enum NumericKind
{
    Size,
    SByte,
    Byte,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    IntPtr,
    UIntPtr,
    Char,
    Int128,
    UInt128,
    BigInteger,
    Decimal,
    Single,
    Double,
    Half,
    BFloat16,
    Decimal32,
    Decimal64,
    Decimal128
}

/// <summary>One concrete numeric value used when solving precondition boundaries.</summary>
internal readonly record struct BoundValue(
    NumericKind Kind,
    BigInteger Integer,
    decimal DecimalValue,
    double DoubleValue,
    float FloatValue,
    string? RawLiteral = null,
    Decimal128? Dec128Value = null) : IComparable<BoundValue>
{
    public static BoundValue FromInteger(NumericKind kind, BigInteger value)
    {
        var dec = value >= (BigInteger)decimal.MinValue && value <= (BigInteger)decimal.MaxValue ? (decimal)value : 0m;
        return new BoundValue(kind, value, dec, (double)value, (float)value);
    }

    public static BoundValue FromDecimal(decimal value)
    {
        return new BoundValue(NumericKind.Decimal, (BigInteger)decimal.Truncate(value), value, (double)value, (float)value);
    }

    public static BoundValue FromDouble(double value)
    {
        return new BoundValue(NumericKind.Double, 0, 0m, value, (float)value);
    }

    public static BoundValue FromSingle(float value)
    {
        return new BoundValue(NumericKind.Single, 0, 0m, value, value);
    }

    public static BoundValue FromExtended(NumericKind kind, double approx, string rawLiteral, Decimal128? dec128 = null)
    {
        return new BoundValue(kind, 0, 0m, approx, (float)approx, rawLiteral, dec128);
    }

    public bool IsIntegral => Kind is not (NumericKind.Decimal or NumericKind.Single or NumericKind.Double
        or NumericKind.Half or NumericKind.BFloat16 or NumericKind.Decimal32 or NumericKind.Decimal64 or NumericKind.Decimal128);

    public int CompareTo(BoundValue other)
    {
        if (IsIntegral && other.IsIntegral)
            return Integer.CompareTo(other.Integer);
        if (Kind == NumericKind.Decimal && other.Kind == NumericKind.Decimal)
            return DecimalValue.CompareTo(other.DecimalValue);
        if (Dec128Value is { } d1 && other.Dec128Value is { } d2)
            return d1.CompareTo(d2);
        if (Kind == NumericKind.Single && other.Kind == NumericKind.Single)
            return FloatValue.CompareTo(other.FloatValue);

        return DoubleValue.CompareTo(other.DoubleValue);
    }

    public string ToDisplay()
    {
        if (RawLiteral is not null)
            return RawLiteral;
        if (IsIntegral)
            return Integer.ToString(CultureInfo.InvariantCulture);
        if (Kind == NumericKind.Decimal)
            return DecimalValue.ToString(CultureInfo.InvariantCulture) + "m";
        if (Kind == NumericKind.Single)
            return FloatValue.ToString("G9", CultureInfo.InvariantCulture) + "f";

        return DoubleValue.ToString("G17", CultureInfo.InvariantCulture) + "d";
    }
}

/// <summary>One derived boundary pair for a precondition: an adjacent assignment inside and outside the condition.</summary>
internal sealed record BoundaryPair(
    string Label,
    IReadOnlyDictionary<string, BoundValue> Inside,
    IReadOnlyDictionary<string, BoundValue> Outside,
    bool RequireCovariantNonExact);

/// <summary>
///     Derives tight (just-inside, just-outside) boundary pairs directly from a parsed <see cref="Precondition" /> AST
///     and the parameter types of its member, with no hand-written per-row cases.
/// </summary>
internal static class MemberTableBoundarySolver
{
    public static bool HasComparison(Precondition? precondition)
    {
        return precondition switch
        {
            Precondition.Comparison => true,
            Precondition.Negation neg => HasComparison(neg.Operand),
            Precondition.Junction junc => junc.Operands.Any(HasComparison),
            _ => false
        };
    }

    public static IReadOnlyList<BoundaryPair> DerivePairs(
        Precondition precondition,
        IReadOnlyDictionary<string, NumericKind> variableKinds,
        string? conditionText = null)
    {
        var comparisons = new List<Precondition.Comparison>();
        var literals = new List<Precondition.Term>();
        var facts = new List<Precondition.Fact>();
        Collect(precondition, comparisons, literals, facts);
        if (comparisons.Count == 0)
            return [];

        var rawLiterals = ExtractRawNumericLiterals(conditionText);
        var dec128Literals = rawLiterals
            .Select(static s => Decimal128.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (Decimal128?)d : null)
            .Where(static d => d.HasValue)
            .Select(static d => d!.Value)
            .ToArray();
        var results = new List<BoundaryPair>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Try default fact assignment first (exact=true), and when an `exact(...)` fact appears in a disjunction
        // (such as Array.Fill's `exact(array) || nullvalue(value) || n == 0`), also try exact=false so the numeric
        // branch becomes active.
        var hasExactFact = facts.Any(static f => f.Name == "exact");
        var exactModes = hasExactFact ? new[] { true, false } : [true];

        foreach (var exactValue in exactModes)
        {
            var candidates = BuildCandidates(variableKinds, literals, comparisons, rawLiterals);
            var vars = variableKinds.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();
            var witness = FindWitness(precondition, vars, candidates, exactValue, dec128Literals);
            if (witness is null)
                continue;

            var firstOutsideByVar = new Dictionary<string, Dictionary<string, BoundValue>>(StringComparer.Ordinal);

            foreach (var comparison in comparisons)
            {
                var compVars = VariablesIn(comparison).Where(variableKinds.ContainsKey).Distinct(StringComparer.Ordinal).ToArray();
                foreach (var vary in compVars)
                {
                    if (!candidates.TryGetValue(vary, out var sortedValues) || sortedValues.Count < 2)
                        continue;

                    var otherVars = vars.Where(v => v != vary).ToArray();
                    var bases = BuildBaseAssignments(witness, otherVars, candidates, precondition, exactValue);
                    var found = FindTightestFlip(precondition, comparison, vary, sortedValues, bases, exactValue, dec128Literals);
                    if (found is null)
                        continue;

                    var (inside, outside) = found.Value;
                    firstOutsideByVar.TryAdd(vary, outside);
                    var key = KeyOf(inside, outside, !exactValue);
                    if (!seen.Add(key))
                        continue;

                    var label = $"{vary}: {inside[vary].ToDisplay()} vs {outside[vary].ToDisplay()}";
                    if (!exactValue)
                        label += " (covariant)";
                    results.Add(new BoundaryPair(label, inside, outside, !exactValue));
                }
            }

            // Probe IEEE 754 NaN semantics on every float/double variable (catches `!= 0` gaps such as TimeSpan.Divide(NaN)).
            foreach (var vary in vars)
            {
                var kind = variableKinds[vary];
                if (kind is not (NumericKind.Single or NumericKind.Double))
                    continue;

                var nanVal = kind == NumericKind.Single ? BoundValue.FromSingle(float.NaN) : BoundValue.FromDouble(double.NaN);
                var withNaN = new Dictionary<string, BoundValue>(witness, StringComparer.Ordinal) { [vary] = nanVal };
                var nanInside = Evaluate(precondition, withNaN, exactValue, dec128Literals);
                if (!nanInside)
                {
                    var key = KeyOf(witness, withNaN, !exactValue);
                    if (seen.Add(key))
                        results.Add(new BoundaryPair($"{vary}: {witness[vary].ToDisplay()} vs NaN", witness, withNaN, !exactValue));
                }
                else if (firstOutsideByVar.TryGetValue(vary, out var knownOutside))
                {
                    var nanInsideMap = new Dictionary<string, BoundValue>(knownOutside, StringComparer.Ordinal) { [vary] = nanVal };
                    if (Evaluate(precondition, nanInsideMap, exactValue, dec128Literals))
                    {
                        var key = KeyOf(nanInsideMap, knownOutside, !exactValue);
                        if (seen.Add(key))
                            results.Add(new BoundaryPair($"{vary}: NaN vs {knownOutside[vary].ToDisplay()}", nanInsideMap, knownOutside, !exactValue));
                    }
                }
            }
        }

        return results;
    }

    private static List<string> ExtractRawNumericLiterals(string? conditionText)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(conditionText))
            return list;

        var i = 0;
        while (i < conditionText.Length)
        {
            var isSign = conditionText[i] == '-' && i + 1 < conditionText.Length && char.IsDigit(conditionText[i + 1]);
            if (!isSign && !char.IsDigit(conditionText[i]))
            {
                i++;
                continue;
            }

            if (i > 0 && (char.IsLetterOrDigit(conditionText[i - 1]) || conditionText[i - 1] == '_'))
            {
                i++;
                continue;
            }

            var start = i;
            if (conditionText[i] == '-')
                i++;
            while (i < conditionText.Length && char.IsDigit(conditionText[i]))
                i++;
            if (i < conditionText.Length && conditionText[i] == '.')
            {
                i++;
                while (i < conditionText.Length && char.IsDigit(conditionText[i]))
                    i++;
            }

            if (i < conditionText.Length && conditionText[i] is 'e' or 'E')
            {
                i++;
                if (i < conditionText.Length && conditionText[i] is '+' or '-')
                    i++;
                while (i < conditionText.Length && char.IsDigit(conditionText[i]))
                    i++;
            }

            list.Add(conditionText.Substring(start, i - start));
        }

        return list;
    }

    private static (Dictionary<string, BoundValue> Inside, Dictionary<string, BoundValue> Outside)? FindTightestFlip(
        Precondition root,
        Precondition.Comparison target,
        string vary,
        IReadOnlyList<BoundValue> sortedValues,
        IReadOnlyList<Dictionary<string, BoundValue>> bases,
        bool exactValue,
        Decimal128[] dec128Literals)
    {
        (Dictionary<string, BoundValue> Inside, Dictionary<string, BoundValue> Outside, double Score)? best = null;

        foreach (var baseMap in bases)
        {
            var probe = new Dictionary<string, BoundValue>(baseMap, StringComparer.Ordinal);
            var rootVal = new bool[sortedValues.Count];
            var targetVal = new bool[sortedValues.Count];
            for (var i = 0; i < sortedValues.Count; i++)
            {
                probe[vary] = sortedValues[i];
                rootVal[i] = Evaluate(root, probe, exactValue, dec128Literals);
                targetVal[i] = EvaluateComparison(target, probe, dec128Literals);
            }

            for (var i = 0; i + 1 < sortedValues.Count; i++)
            {
                if (rootVal[i] == rootVal[i + 1] || targetVal[i] == targetVal[i + 1])
                    continue;

                var a = sortedValues[i];
                var b = sortedValues[i + 1];
                if (!AreAdjacent(a, b))
                    continue;

                var insideVal = rootVal[i] ? a : b;
                var outsideVal = rootVal[i] ? b : a;
                var inside = new Dictionary<string, BoundValue>(baseMap, StringComparer.Ordinal) { [vary] = insideVal };
                var outside = new Dictionary<string, BoundValue>(baseMap, StringComparer.Ordinal) { [vary] = outsideVal };

                var score = ScorePair(inside, outside, vary);
                if (best is null || score < best.Value.Score)
                    best = (inside, outside, score);
            }
        }

        return best is { } chosen ? (chosen.Inside, chosen.Outside) : null;
    }

    private static bool AreAdjacent(BoundValue low, BoundValue high)
    {
        if (low.Kind != high.Kind)
            return false;

        if (low.IsIntegral)
            return high.Integer - low.Integer == BigInteger.One;

        return low.Kind switch
        {
            NumericKind.Decimal => high.DecimalValue > low.DecimalValue
                                   && high.DecimalValue - low.DecimalValue <= (Math.Abs(low.DecimalValue) > 1e20m ? 1m : 0.5m),
            NumericKind.Single => high.FloatValue > low.FloatValue
                                  && (float.BitIncrement(low.FloatValue).Equals(high.FloatValue)
                                      || high.FloatValue - low.FloatValue <= 0.1f),
            NumericKind.Double => high.DoubleValue > low.DoubleValue
                                  && (double.BitIncrement(low.DoubleValue).Equals(high.DoubleValue)
                                      || high.DoubleValue - low.DoubleValue <= 0.1d),
            _ => low.Dec128Value is { } d1 && high.Dec128Value is { } d2
                ? d2 > d1
                : high.DoubleValue > low.DoubleValue
        };
    }

    private static double ScorePair(
        IReadOnlyDictionary<string, BoundValue> inside,
        IReadOnlyDictionary<string, BoundValue> outside,
        string vary)
    {
        // Prefer minimal gap, small non-negative n (2 is ideal for index/slice), and simple interior values for other vars.
        var a = inside[vary];
        var b = outside[vary];
        double score = 0;
        if (a.Kind == NumericKind.Single)
            score += a.FloatValue.Equals(b.FloatValue) ? 10 : (float.BitIncrement(Math.Min(a.FloatValue, b.FloatValue)).Equals(Math.Max(a.FloatValue, b.FloatValue)) ? 0 : 1);
        else if (a.Kind == NumericKind.Double)
            score += double.BitIncrement(Math.Min(a.DoubleValue, b.DoubleValue)).Equals(Math.Max(a.DoubleValue, b.DoubleValue)) ? 0 : 1;
        else if (a.Kind == NumericKind.Decimal)
            score += (double)Math.Abs(a.DecimalValue - b.DecimalValue);

        if (inside.TryGetValue(Precondition.Size, out var size))
        {
            // Prefer small concrete sizes (1..16) and avoid n == 0 unless varying n itself or required.
            score += size.Integer == 0 && vary != Precondition.Size ? 50 : (double)size.Integer * 0.1;
        }

        foreach (var (name, val) in inside)
        {
            if (name == vary || name == Precondition.Size)
                continue;
            score += Math.Min(10.0, Math.Abs(val.DoubleValue) * 0.01);
        }

        return score;
    }

    private static List<Dictionary<string, BoundValue>> BuildBaseAssignments(
        Dictionary<string, BoundValue> witness,
        string[] otherVars,
        IReadOnlyDictionary<string, List<BoundValue>> candidates,
        Precondition root,
        bool exactValue)
    {
        var bases = new List<Dictionary<string, BoundValue>> { new(witness, StringComparer.Ordinal) };
        if (otherVars.Length == 0)
            return bases;

        // Add single-variable perturbations of witness and small Cartesian combinations when otherVars <= 3.
        if (otherVars.Length <= 3)
        {
            IReadOnlyList<BoundValue>[] shrunk = otherVars.Select(v => (IReadOnlyList<BoundValue>)ShrinkCandidates(v, candidates[v], 8)).ToArray();
            var current = new Dictionary<string, BoundValue>(witness, StringComparer.Ordinal);
            EnumerateBases(0, otherVars, shrunk, current, bases, maxBases: 128);
        }
        else
        {
            foreach (var other in otherVars)
            {
                foreach (var val in ShrinkCandidates(other, candidates[other], 6))
                {
                    var copy = new Dictionary<string, BoundValue>(witness, StringComparer.Ordinal) { [other] = val };
                    bases.Add(copy);
                }
            }
        }

        _ = root;
        _ = exactValue;
        return bases;
    }

    private static void EnumerateBases(
        int index,
        string[] vars,
        IReadOnlyList<BoundValue>[] shrunk,
        Dictionary<string, BoundValue> current,
        List<Dictionary<string, BoundValue>> output,
        int maxBases)
    {
        if (output.Count >= maxBases)
            return;

        if (index == vars.Length)
        {
            output.Add(new Dictionary<string, BoundValue>(current, StringComparer.Ordinal));
            return;
        }

        foreach (var value in shrunk[index])
        {
            current[vars[index]] = value;
            EnumerateBases(index + 1, vars, shrunk, current, output, maxBases);
            if (output.Count >= maxBases)
                return;
        }
    }

    private static List<BoundValue> ShrinkCandidates(string name, List<BoundValue> all, int limit)
    {
        if (all.Count <= limit)
            return all;

        var picked = new List<BoundValue>();
        // Keep small representative values plus extremes and transitions.
        if (name == Precondition.Size)
        {
            foreach (var v in all)
                if (v.Integer == 0 || v.Integer == 1 || v.Integer == 2 || v.Integer == 3 || v.Integer == 4 || v.Integer == 8 || v.Integer == 16)
                    picked.Add(v);
        }

        picked.Add(all[0]);
        picked.Add(all[all.Count / 2]);
        picked.Add(all[^1]);
        var step = Math.Max(1, all.Count / limit);
        for (var i = 0; i < all.Count && picked.Count < limit; i += step)
            picked.Add(all[i]);

        return picked.Distinct().OrderBy(static x => x).ToList();
    }

    private static Dictionary<string, BoundValue>? FindWitness(
        Precondition root,
        string[] vars,
        IReadOnlyDictionary<string, List<BoundValue>> candidates,
        bool exactValue,
        Decimal128[] dec128Literals)
    {
        var current = new Dictionary<string, BoundValue>(StringComparer.Ordinal);
        return Backtrack(0) ? current : null;

        bool Backtrack(int idx)
        {
            if (idx == vars.Length)
                return Evaluate(root, current, exactValue, dec128Literals);

            var name = vars[idx];
            // Order candidates to try small positive / valid interior values first.
            var ordered = candidates[name]
                .OrderBy(v => v.IsIntegral && v.Integer >= 0 && v.Integer <= 16 ? 0 : 1)
                .ThenBy(v => Math.Abs(v.DoubleValue));
            foreach (var val in ordered)
            {
                current[name] = val;
                if (Backtrack(idx + 1))
                    return true;
            }

            return false;
        }
    }

    private static Dictionary<string, List<BoundValue>> BuildCandidates(
        IReadOnlyDictionary<string, NumericKind> variableKinds,
        IReadOnlyList<Precondition.Term> literals,
        IReadOnlyList<Precondition.Comparison> comparisons,
        IReadOnlyList<string> rawLiterals)
    {
        var result = new Dictionary<string, List<BoundValue>>(StringComparer.Ordinal);
        var hasSize = variableKinds.ContainsKey(Precondition.Size);

        // Extract literals scoped to each comparison variable (plus global literals for coupled bounds).
        var varLiterals = new Dictionary<string, List<Precondition.Term>>(StringComparer.Ordinal);
        foreach (var comp in comparisons)
        {
            var cVars = VariablesIn(comp).ToArray();
            var cLits = LiteralsIn(comp).ToArray();
            foreach (var v in cVars)
            {
                if (!varLiterals.TryGetValue(v, out var list))
                    varLiterals[v] = list = [];
                list.AddRange(cLits);
            }
        }

        foreach (var (name, kind) in variableKinds)
        {
            var set = new HashSet<BoundValue>();
            var lits = varLiterals.TryGetValue(name, out var own) && own.Count > 0 ? own : literals;

            if (kind == NumericKind.Size)
            {
                foreach (var n in new[] { 0, 1, 2, 3, 4, 5, 7, 8, 9, 15, 16, 17, 18 })
                    set.Add(BoundValue.FromInteger(NumericKind.Size, n));
                foreach (var lit in lits)
                {
                    var v = LiteralToBigInt(lit);
                    if (v is { } iv && iv >= 0 && iv <= 64)
                    {
                        foreach (var delta in new[] { -1, 0, 1, 2 })
                            if (iv + delta >= 0)
                                set.Add(BoundValue.FromInteger(NumericKind.Size, iv + delta));
                    }
                }
            }
            else if (IsIntegralKind(kind))
            {
                var (min, max) = IntegralBounds(kind);
                void AddInt(BigInteger v)
                {
                    if ((min is null || v >= min.Value) && (max is null || v <= max.Value))
                        set.Add(BoundValue.FromInteger(kind, v));
                }

                foreach (var seed in new[] { -2, -1, 0, 1, 2, 3, 4 })
                    AddInt(seed);
                if (hasSize)
                    for (var i = -1; i <= 18; i++)
                        AddInt(i);

                foreach (var lit in lits)
                {
                    var signed = SignedDecimalOrDouble(lit);
                    var floor = (BigInteger)Math.Floor(signed.approx);
                    var exactInt = lit.Exact is { } dec ? (BigInteger)decimal.Truncate(lit.Negative ? -dec : dec) : floor;
                    foreach (var baseVal in new[] { exactInt, floor })
                        foreach (var d in new[] { -2, -1, 0, 1, 2 })
                            AddInt(baseVal + d);
                }
            }
            else if (kind == NumericKind.Decimal)
            {
                void AddDec(decimal v) => set.Add(BoundValue.FromDecimal(v));
                foreach (var seed in new[] { -1m, 0m, 0.5m, 1m, 2m })
                    AddDec(seed);
                foreach (var lit in lits)
                {
                    if (lit.Exact is { } exact)
                    {
                        var val = lit.Negative ? -exact : exact;
                        AddDec(val);
                        var isLarge = Math.Abs(val) > 1e20m;
                        decimal[] deltas = isLarge ? [-1m, 1m] : [-1m, -0.5m, -0.1m, 0.1m, 0.5m, 1m];
                        foreach (var d in deltas)
                        {
                            try
                            {
                                AddDec(val + d);
                            }
                            catch (OverflowException)
                            {
                                // Outside decimal range; skip.
                            }
                        }
                    }
                    else
                    {
                        // Literal outside decimal range (e.g. 79228162514264337593543950336): clamp to decimal extremes.
                        AddDec(decimal.MinValue);
                        AddDec(decimal.MaxValue);
                    }
                }
            }
            else if (kind == NumericKind.Single)
            {
                void AddFloat(float v)
                {
                    if (float.IsFinite(v))
                        set.Add(BoundValue.FromSingle(v));
                }

                foreach (var seed in new[] { -1f, 0f, 0.5f, 1f, 2f })
                {
                    AddFloat(seed);
                    AddFloat(float.BitDecrement(seed));
                    AddFloat(float.BitIncrement(seed));
                }
                foreach (var lit in lits)
                {
                    var dVal = lit.Negative ? -lit.Approximate : lit.Approximate;
                    var fVal = (float)dVal;
                    if (float.IsFinite(fVal))
                    {
                        AddFloat(fVal);
                        AddFloat(float.BitDecrement(fVal));
                        AddFloat(float.BitIncrement(fVal));
                        AddFloat(float.BitDecrement(float.BitDecrement(fVal)));
                        AddFloat(float.BitIncrement(float.BitIncrement(fVal)));
                    }
                }
            }
            else if (kind == NumericKind.Double)
            {
                void AddDouble(double v)
                {
                    if (double.IsFinite(v))
                        set.Add(BoundValue.FromDouble(v));
                }

                foreach (var seed in new[] { -1d, 0d, 0.5d, 1d, 2d })
                {
                    AddDouble(seed);
                    AddDouble(double.BitDecrement(seed));
                    AddDouble(double.BitIncrement(seed));
                }
                foreach (var lit in lits)
                {
                    var dVal = lit.Negative ? -lit.Approximate : lit.Approximate;
                    if (double.IsFinite(dVal))
                    {
                        AddDouble(dVal);
                        AddDouble(double.BitDecrement(dVal));
                        AddDouble(double.BitIncrement(dVal));
                        AddDouble(double.BitDecrement(double.BitDecrement(dVal)));
                        AddDouble(double.BitIncrement(double.BitIncrement(dVal)));
                    }
                }
            }
            else
            {
                // Extended numeric types (Half, BFloat16, Decimal32, Decimal64, Decimal128):
                // derive exact 1-ULP neighbors using the .NET 11 numeric types themselves.
                SeedExtended(kind, set, rawLiterals);
            }

            result[name] = set.OrderBy(static v => v).ToList();
        }

        return result;
    }

    private static void SeedExtended(NumericKind kind, HashSet<BoundValue> set, IReadOnlyList<string> rawLiterals)
    {
        var seeds = new List<string> { "-1", "0", "1" };
        seeds.AddRange(rawLiterals);

        switch (kind)
        {
            case NumericKind.Half:
                foreach (var s in seeds)
                {
                    if (!Half.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !Half.IsFinite(v))
                        continue;
                    foreach (var n in new[] { Half.BitDecrement(v), v, Half.BitIncrement(v) })
                        if (Half.IsFinite(n))
                            set.Add(BoundValue.FromExtended(kind, (double)n, n.ToString("G5", CultureInfo.InvariantCulture)));
                }
                break;

            case NumericKind.BFloat16:
                foreach (var s in seeds)
                {
                    if (!BFloat16.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !BFloat16.IsFinite(v))
                        continue;
                    foreach (var n in new[] { BFloat16.BitDecrement(v), v, BFloat16.BitIncrement(v) })
                        if (BFloat16.IsFinite(n))
                            set.Add(BoundValue.FromExtended(kind, (double)n, n.ToString("G5", CultureInfo.InvariantCulture)));
                }
                break;

            case NumericKind.Decimal32:
                foreach (var s in seeds)
                {
                    if (!Decimal32.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !Decimal32.IsFinite(v))
                        continue;
                    foreach (var n in new[] { Decimal32.BitDecrement(v), v, Decimal32.BitIncrement(v) })
                        if (Decimal32.IsFinite(n))
                            set.Add(BoundValue.FromExtended(kind, (double)n, n.ToString(CultureInfo.InvariantCulture), (Decimal128)n));
                }
                break;

            case NumericKind.Decimal64:
                foreach (var s in seeds)
                {
                    if (!Decimal64.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !Decimal64.IsFinite(v))
                        continue;
                    foreach (var n in new[] { Decimal64.BitDecrement(v), v, Decimal64.BitIncrement(v) })
                        if (Decimal64.IsFinite(n))
                            set.Add(BoundValue.FromExtended(kind, (double)n, n.ToString(CultureInfo.InvariantCulture), (Decimal128)n));
                }
                break;

            case NumericKind.Decimal128:
                foreach (var s in seeds)
                {
                    if (!Decimal128.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !Decimal128.IsFinite(v))
                        continue;
                    foreach (var n in new[] { Decimal128.BitDecrement(v), v, Decimal128.BitIncrement(v) })
                        if (Decimal128.IsFinite(n))
                            set.Add(BoundValue.FromExtended(kind, (double)n, n.ToString(CultureInfo.InvariantCulture), n));
                }
                break;
        }
    }

    public static bool Evaluate(
        Precondition precondition,
        IReadOnlyDictionary<string, BoundValue> values,
        bool exactValue,
        Decimal128[]? dec128Literals = null)
    {
        return precondition switch
        {
            Precondition.Negation neg => !Evaluate(neg.Operand, values, exactValue, dec128Literals),
            Precondition.Junction junc => junc.Conjunction
                ? junc.Operands.All(op => Evaluate(op, values, exactValue, dec128Literals))
                : junc.Operands.Any(op => Evaluate(op, values, exactValue, dec128Literals)),
            Precondition.Fact fact => EvaluateFact(fact, exactValue),
            Precondition.Comparison comp => EvaluateComparison(comp, values, dec128Literals),
            _ => false
        };
    }

    private static bool EvaluateFact(Precondition.Fact fact, bool exactValue)
    {
        return fact.Name switch
        {
            "exact" => exactValue,
            "nullable" or "floating" or "nullvalue" or "zoned" => false,
            _ => true
        };
    }

    private static bool EvaluateComparison(
        Precondition.Comparison comp,
        IReadOnlyDictionary<string, BoundValue> values,
        Decimal128[]? dec128Literals = null)
    {
        var left = EvalSum(comp.Left, values, dec128Literals);
        var right = EvalSum(comp.Right, values, dec128Literals);
        if (double.IsNaN(left.Approx) || double.IsNaN(right.Approx))
            return comp.Kind == BinaryOperatorKind.NotEquals;

        int order;
        if (left.ExactInt is { } li && right.ExactInt is { } ri)
            order = li.CompareTo(ri);
        else if (left.ExactDec is { } ld && right.ExactDec is { } rd)
            order = ld.CompareTo(rd);
        else if (left.ExactDec128 is { } l128 && right.ExactDec128 is { } r128)
            order = l128.CompareTo(r128);
        else
            order = left.Approx.CompareTo(right.Approx);

        return comp.Kind switch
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

    private static (BigInteger? ExactInt, decimal? ExactDec, Decimal128? ExactDec128, double Approx) EvalSum(
        IReadOnlyList<Precondition.Term> terms,
        IReadOnlyDictionary<string, BoundValue> values,
        Decimal128[]? dec128Literals)
    {
        BigInteger? intSum = BigInteger.Zero;
        decimal? decSum = 0m;
        Decimal128? dec128Sum = Decimal128.Zero;
        var dblSum = 0d;

        foreach (var term in terms)
        {
            var sign = term.Negative ? -1 : 1;
            if (term.Variable is null)
            {
                dblSum += sign * term.Approximate;
                if (term.Exact is { } exact)
                {
                    if (exact == decimal.Truncate(exact))
                        intSum = intSum is { } i ? i + sign * (BigInteger)exact : null;
                    else
                        intSum = null;

                    decSum = TryAddDec(decSum, sign * exact);
                    dec128Sum = dec128Sum is { } d128 ? d128 + sign * exact : null;
                }
                else
                {
                    intSum = null;
                    decSum = null;
                    var matched = FindDec128Literal(term, dec128Literals);
                    dec128Sum = dec128Sum is { } d128 && matched is { } m ? d128 + m : null;
                }
            }
            else if (values.TryGetValue(term.Variable, out var val))
            {
                if (val.IsIntegral)
                {
                    intSum = intSum is { } i ? i + sign * val.Integer : null;
                    if (val.Integer >= (BigInteger)decimal.MinValue && val.Integer <= (BigInteger)decimal.MaxValue)
                        decSum = TryAddDec(decSum, sign * (decimal)val.Integer);
                    else
                        decSum = null;
                    dec128Sum = null;
                    dblSum += sign * (double)val.Integer;
                }
                else if (val.Kind == NumericKind.Decimal)
                {
                    intSum = null;
                    decSum = TryAddDec(decSum, sign * val.DecimalValue);
                    dec128Sum = dec128Sum is { } d128 ? d128 + sign * val.DecimalValue : null;
                    dblSum += sign * (double)val.DecimalValue;
                }
                else if (val.Dec128Value is { } v128)
                {
                    intSum = null;
                    decSum = null;
                    dec128Sum = dec128Sum is { } d128 ? d128 + (term.Negative ? -v128 : v128) : null;
                    dblSum += sign * val.DoubleValue;
                }
                else if (val.Kind == NumericKind.Single)
                {
                    intSum = null;
                    decSum = null;
                    dec128Sum = null;
                    dblSum += sign * val.FloatValue;
                }
                else
                {
                    intSum = null;
                    decSum = null;
                    dec128Sum = null;
                    dblSum += sign * val.DoubleValue;
                }
            }
            else
            {
                return (null, null, null, double.NaN);
            }
        }

        return (intSum, decSum, dec128Sum, dblSum);
    }

    private static Decimal128? FindDec128Literal(Precondition.Term term, Decimal128[]? dec128Literals)
    {
        if (dec128Literals is null || dec128Literals.Length == 0)
            return null;

        var target = term.Negative ? -term.Approximate : term.Approximate;
        var tol = Math.Max(1.0, Math.Abs(target) * 1e-12);
        foreach (var cand in dec128Literals)
        {
            if (Math.Abs((double)cand - target) <= tol)
                return cand;
            if (Math.Abs((double)(-cand) - target) <= tol)
                return -cand;
        }

        return null;
    }

    private static decimal? TryAddDec(decimal? left, decimal right)
    {
        if (left is not { } a)
            return null;
        try
        {
            return a + right;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private static bool IsIntegralKind(NumericKind kind)
    {
        return kind is NumericKind.Size or NumericKind.SByte or NumericKind.Byte or NumericKind.Int16 or NumericKind.UInt16
            or NumericKind.Int32 or NumericKind.UInt32 or NumericKind.Int64 or NumericKind.UInt64 or NumericKind.IntPtr
            or NumericKind.UIntPtr or NumericKind.Char or NumericKind.Int128 or NumericKind.UInt128 or NumericKind.BigInteger;
    }

    private static (BigInteger? Min, BigInteger? Max) IntegralBounds(NumericKind kind)
    {
        return kind switch
        {
            NumericKind.Size => (0, 64),
            NumericKind.SByte => (sbyte.MinValue, sbyte.MaxValue),
            NumericKind.Byte => (byte.MinValue, byte.MaxValue),
            NumericKind.Int16 => (short.MinValue, short.MaxValue),
            NumericKind.UInt16 => (ushort.MinValue, ushort.MaxValue),
            NumericKind.Int32 => (int.MinValue, int.MaxValue),
            NumericKind.UInt32 => (uint.MinValue, uint.MaxValue),
            NumericKind.Int64 => (long.MinValue, long.MaxValue),
            NumericKind.UInt64 => (ulong.MinValue, ulong.MaxValue),
            NumericKind.IntPtr => (long.MinValue, long.MaxValue),
            NumericKind.UIntPtr => (0, ulong.MaxValue),
            NumericKind.Char => (char.MinValue, char.MaxValue),
            NumericKind.Int128 => (BigInteger.Parse("-170141183460469231731687303715884105728", CultureInfo.InvariantCulture),
                BigInteger.Parse("170141183460469231731687303715884105727", CultureInfo.InvariantCulture)),
            NumericKind.UInt128 => (BigInteger.Zero,
                BigInteger.Parse("340282366920938463463374607431768211455", CultureInfo.InvariantCulture)),
            _ => (null, null)
        };
    }

    private static BigInteger LiteralToBigInt(Precondition.Term lit)
    {
        if (lit.Exact is { } exact)
            return (BigInteger)decimal.Truncate(lit.Negative ? -exact : exact);

        var d = lit.Negative ? -lit.Approximate : lit.Approximate;
        return double.IsFinite(d) ? (BigInteger)d : BigInteger.Zero;
    }

    private static (decimal? exact, double approx) SignedDecimalOrDouble(Precondition.Term lit)
    {
        return (lit.Exact is { } e ? (lit.Negative ? -e : e) : null, lit.Negative ? -lit.Approximate : lit.Approximate);
    }

    private static void Collect(
        Precondition precondition,
        List<Precondition.Comparison> comparisons,
        List<Precondition.Term> literals,
        List<Precondition.Fact> facts)
    {
        switch (precondition)
        {
            case Precondition.Negation neg:
                Collect(neg.Operand, comparisons, literals, facts);
                break;
            case Precondition.Junction junc:
                foreach (var op in junc.Operands)
                    Collect(op, comparisons, literals, facts);
                break;
            case Precondition.Fact fact:
                facts.Add(fact);
                break;
            case Precondition.Comparison comp:
                comparisons.Add(comp);
                literals.AddRange(LiteralsIn(comp));
                break;
        }
    }

    private static IEnumerable<string> VariablesIn(Precondition.Comparison comp)
    {
        foreach (var t in comp.Left)
            if (t.Variable is not null)
                yield return t.Variable;
        foreach (var t in comp.Right)
            if (t.Variable is not null)
                yield return t.Variable;
    }

    private static IEnumerable<Precondition.Term> LiteralsIn(Precondition.Comparison comp)
    {
        foreach (var t in comp.Left)
            if (t.Variable is null)
                yield return t;
        foreach (var t in comp.Right)
            if (t.Variable is null)
                yield return t;
    }

    private static string KeyOf(
        IReadOnlyDictionary<string, BoundValue> inside,
        IReadOnlyDictionary<string, BoundValue> outside,
        bool covariant)
    {
        var iPart = string.Join(",", inside.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => $"{kv.Key}={kv.Value.ToDisplay()}"));
        var oPart = string.Join(",", outside.OrderBy(static kv => kv.Key, StringComparer.Ordinal).Select(static kv => $"{kv.Key}={kv.Value.ToDisplay()}"));
        return $"{covariant}|{iPart}||{oPart}";
    }
}
