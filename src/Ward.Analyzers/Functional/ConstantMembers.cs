using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     The constructors and parsers that the analyzer runs at analysis time (docs/model/purity.md, "The member table"). When every
///     argument of a use is a compile-time constant, or the invariant culture or <c>TimeSpan.Zero</c>, the analyzer calls
///     the member on those values. A use that succeeds is a constant, like a constant operator: no rule reports it. Each
///     entry is a direct call; the analyzer uses no reflection. Each member is pure: it reads no clock, no time zone, no
///     file and no process state, and with the invariant culture no culture either, so the run at analysis time gives
///     the same result as the run in the program. <c>scripts/member_table.py</c> checks that each id has a
///     <c>partial</c> row in <c>Functional/MemberTable.tsv</c>.
/// </summary>
internal static class ConstantMembers
{
    private static readonly Dictionary<string, Func<object[], bool>> Members = new(StringComparer.Ordinal)
    {
        // DateTime: checks the components against the Gregorian calendar; the kind is stored, not applied.
        ["M:System.DateTime.#ctor(System.Int32,System.Int32,System.Int32)"] =
            static a => Succeeds(() => new DateTime(Int(a[0]), Int(a[1]), Int(a[2]))),
        ["M:System.DateTime.#ctor(System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32)"] =
            static a => Succeeds(() => new DateTime(Int(a[0]), Int(a[1]), Int(a[2]), Int(a[3]), Int(a[4]), Int(a[5]))),
        ["M:System.DateTime.#ctor(System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.DateTimeKind)"] =
            static a => Succeeds(() => new DateTime(Int(a[0]), Int(a[1]), Int(a[2]), Int(a[3]), Int(a[4]), Int(a[5]), (DateTimeKind)Int(a[6]))),
        ["M:System.DateTime.#ctor(System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32)"] =
            static a => Succeeds(() => new DateTime(Int(a[0]), Int(a[1]), Int(a[2]), Int(a[3]), Int(a[4]), Int(a[5]), Int(a[6]))),
        ["M:System.DateTime.#ctor(System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.DateTimeKind)"] =
            static a => Succeeds(() => new DateTime(Int(a[0]), Int(a[1]), Int(a[2]), Int(a[3]), Int(a[4]), Int(a[5]), Int(a[6]), (DateTimeKind)Int(a[7]))),

        // DateTimeOffset: the components as above, and an offset of whole minutes within 14 hours.
        ["M:System.DateTimeOffset.#ctor(System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.TimeSpan)"] =
            static a => Succeeds(() => new DateTimeOffset(Int(a[0]), Int(a[1]), Int(a[2]), Int(a[3]), Int(a[4]), Int(a[5]), Span(a[6]))),
        ["M:System.DateTimeOffset.#ctor(System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.Int32,System.TimeSpan)"] =
            static a => Succeeds(() => new DateTimeOffset(Int(a[0]), Int(a[1]), Int(a[2]), Int(a[3]), Int(a[4]), Int(a[5]), Int(a[6]), Span(a[7]))),

        // TimeSpan: the text and the format with the invariant culture.
        ["M:System.TimeSpan.Parse(System.String,System.IFormatProvider)"] =
            static a => Succeeds(() => TimeSpan.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.TimeSpan.ParseExact(System.String,System.String,System.IFormatProvider)"] =
            static a => Succeeds(() => TimeSpan.ParseExact(Text(a[0]), Text(a[1]), Invariant(a[2]))),
        ["M:System.TimeSpan.ParseExact(System.String,System.String,System.IFormatProvider,System.Globalization.TimeSpanStyles)"] =
            static a => Succeeds(() => TimeSpan.ParseExact(Text(a[0]), Text(a[1]), Invariant(a[2]), (TimeSpanStyles)Int(a[3]))),

        // Uri: see IsSafeAddress for what keeps the result free of the platform and of registered schemes.
        ["M:System.Uri.#ctor(System.String)"] = static a => IsSafeAddress(Text(a[0]), UriKind.Absolute),
        ["M:System.Uri.#ctor(System.String,System.UriKind)"] = static a => IsSafeAddress(Text(a[0]), (UriKind)Int(a[1])),

        // Guid and Version: fixed text formats.
        ["M:System.Guid.#ctor(System.String)"] = static a => Succeeds(() => new Guid(Text(a[0]))),
        ["M:System.Guid.Parse(System.String)"] = static a => Succeeds(() => Guid.Parse(Text(a[0]))),
        ["M:System.Guid.ParseExact(System.String,System.String)"] = static a => Succeeds(() => Guid.ParseExact(Text(a[0]), Text(a[1]))),
        ["M:System.Version.#ctor(System.String)"] = static a => Succeeds(() => new Version(Text(a[0]))),
        ["M:System.Version.Parse(System.String)"] = static a => Succeeds(() => Version.Parse(Text(a[0]))),

        // Numbers: the invariant culture fixes the signs, separators and symbols.
        ["M:System.Byte.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => byte.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Byte.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => byte.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.SByte.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => sbyte.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.SByte.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => sbyte.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.Int16.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => short.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Int16.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => short.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.UInt16.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => ushort.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.UInt16.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => ushort.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.Int32.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => int.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Int32.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => int.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.UInt32.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => uint.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.UInt32.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => uint.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.Int64.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => long.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Int64.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => long.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.UInt64.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => ulong.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.UInt64.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => ulong.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.Single.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => float.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Single.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => float.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.Double.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => double.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Double.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => double.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2]))),
        ["M:System.Decimal.Parse(System.String,System.IFormatProvider)"] = static a => Succeeds(() => decimal.Parse(Text(a[0]), Invariant(a[1]))),
        ["M:System.Decimal.Parse(System.String,System.Globalization.NumberStyles,System.IFormatProvider)"] =
            static a => Succeeds(() => decimal.Parse(Text(a[0]), Styles(a[1]), Invariant(a[2])))
    };

    // Schemes that the runtime registers itself; UriParser.Register refuses them, so no program changes their parsing.
    private static readonly ImmutableHashSet<string> BuiltInSchemes =
        ImmutableHashSet.Create(StringComparer.Ordinal, "http", "https", "ws", "wss", "ftp", "mailto");

    /// <summary>True when the member is in the list, every argument is known and the member runs without failing.</summary>
    public static bool Evaluates(IMethodSymbol method, ImmutableArray<IArgumentOperation> arguments)
    {
        if (method.OriginalDefinition.GetDocumentationCommentId() is not { } id || !Members.TryGetValue(id, out var run))
            return false;

        // IOperation lists an argument for each parameter, a default value included.
        var values = new object[method.Parameters.Length];
        var known = 0;
        foreach (var argument in arguments)
        {
            if (argument.Parameter is not { } parameter || parameter.Ordinal >= values.Length || Known(argument.Value) is not { } value)
                return false;

            values[parameter.Ordinal] = value;
            known++;
        }

        return known == values.Length && run(values);
    }

    /// <summary>A constant other than null, an invariant provider, or <c>TimeSpan.Zero</c>.</summary>
    private static object? Known(IOperation value)
    {
        if (value.ConstantValue.HasValue)
            return value.ConstantValue.Value;

        if (MemberFacts.IsInvariantProvider(value))
            return CultureInfo.InvariantCulture;

        return MemberFacts.Strip(value) is IFieldReferenceOperation { Instance: null, Field: { Name: "Zero", ContainingType: var owner } }
               && SystemTypes.IsNamed(owner, "System", "TimeSpan")
            ? TimeSpan.Zero
            : null;
    }

    /// <summary>
    ///     A Uri whose parsing depends on nothing but the text: ASCII, so the host needs no IDN mapping from the platform;
    ///     no leading slash or backslash, also behind leading whitespace, which Uri drops before it parses, since Unix reads
    ///     such a text as a file path and Windows rejects it; and, when absolute, a built-in scheme other than file, so
    ///     neither a registered parser nor the file system's path rules apply.
    /// </summary>
    internal static bool IsSafeAddress(string text, UriKind kind)
    {
        foreach (var character in text)
            if (character > '\u007f')
                return false;

        var start = text.TrimStart();
        if (start.Length == 0 || start[0] is '/' or '\\')
            return false;

        try
        {
            var address = new Uri(text, kind);
            return !address.IsAbsoluteUri || address is { IsFile: false, IsUnc: false } && BuiltInSchemes.Contains(address.Scheme);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool Succeeds(Func<object> run)
    {
        try
        {
            return run() is not null;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (OverflowException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // The table fixes each parameter's type; a value of another type ends the run as a failure.
    private static int Int(object value)
    {
        return value is int number ? number : throw new ArgumentException("not an int constant");
    }

    private static string Text(object value)
    {
        return value as string ?? throw new ArgumentException("not a text constant");
    }

    private static TimeSpan Span(object value)
    {
        return value is TimeSpan span ? span : throw new ArgumentException("not a TimeSpan");
    }

    private static NumberStyles Styles(object value)
    {
        return (NumberStyles)Int(value);
    }

    private static IFormatProvider Invariant(object value)
    {
        return value as CultureInfo ?? throw new ArgumentException("not the invariant culture");
    }
}
