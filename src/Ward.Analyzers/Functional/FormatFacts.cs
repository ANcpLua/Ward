using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     The format facts of the precondition grammar (docs/model/purity.md, "The member table"). The analyzer runs inside the
///     compiler on .NET, so it tries a constant format on a sample value of the formatted type with the invariant
///     culture, and a constant composite format on samples of the formatted arguments. Whether a format is valid does
///     not depend on the value, apart from the edge of a representable range, which is a <c>limit</c>.
/// </summary>
internal static class FormatFacts
{
    // A format is run at analysis time; these bounds keep its output small. Longer formats, precisions above
    // MaxNumber and alignments or indices with more digits are not run, and the fact stays unknown.
    private const int MaxFormatLength = 1024;
    private const int MaxDigits = 3;

    /// <summary>
    ///     The argument is a constant format, or a constant array of formats, that <paramref name="formatted" /> accepts:
    ///     its sample's <c>ToString(format, CultureInfo.InvariantCulture)</c> succeeds. A text converted to a span counts
    ///     as the text.
    /// </summary>
    public static bool Accepts(INamedTypeSymbol? formatted, IOperation argument)
    {
        var value = Text(argument);
        var elements = Elements(value);
        if (elements is null)
            return value.ConstantValue is { HasValue: true, Value: string format } && Accepts(formatted, format);

        if (elements.Count == 0)
            return false;

        foreach (var element in elements)
            if (Text(element).ConstantValue is not { HasValue: true, Value: string format } || !Accepts(formatted, format))
                return false;

        return true;
    }

    private static bool Accepts(ITypeSymbol? formatted, string format)
    {
        if (format.Length > MaxFormatLength || PrecisionTooLarge(format) || Sample(formatted) is not { } sample)
            return false;

        try
        {
            _ = sample.ToString(format, CultureInfo.InvariantCulture);
            return true;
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

    /// <summary>
    ///     The argument for <paramref name="formatParameter" /> is a constant composite format, and
    ///     <c>string.Format</c> with it succeeds on samples of the arguments after it. A value whose type has no sample
    ///     formats only without a format string, since its own <c>ToString</c> decides what a format means. A date
    ///     formatted with a provider other than the invariant culture can lie outside the provider's calendar, so a date,
    ///     or a value whose static type can hold one, needs the invariant culture.
    /// </summary>
    public static bool FormatsArguments(MemberUse use, string formatParameter)
    {
        if (use.Member is not IMethodSymbol method)
            return false;

        var parameters = method.Parameters;
        var formatIndex = -1;
        var invariant = false;
        for (var index = 0; index < parameters.Length; index++)
        {
            if (parameters[index].Name == formatParameter)
            {
                formatIndex = index;
                break;
            }

            if (SystemTypes.IsNamed(parameters[index].Type, "System", "IFormatProvider"))
                invariant = use.Argument(parameters[index].Name) is { } provider && MemberFacts.IsInvariantProvider(provider);
        }

        if (formatIndex < 0 || use.Argument(formatParameter) is not { } formatArgument
                            || Text(formatArgument).ConstantValue is not { HasValue: true, Value: string format }
                            || format.Length > MaxFormatLength || !ItemsAreSmall(format))
            return false;

        var values = new List<object?>();
        for (var index = formatIndex + 1; index < parameters.Length; index++)
        {
            if (use.Argument(parameters[index].Name) is not { } argument)
                return false;

            var stripped = MemberFacts.Strip(argument);
            if (parameters[index].IsParams || parameters[index].Type is IArrayTypeSymbol)
            {
                if (Elements(stripped) is not { } elements)
                    return false;

                foreach (var element in elements)
                    if (!AddSample(values, element, invariant))
                        return false;
            }
            else if (!AddSample(values, argument, invariant))
                return false;
        }

        try
        {
            _ = string.Format(CultureInfo.InvariantCulture, format, values.ToArray());
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool AddSample(List<object?> values, IOperation argument, bool invariant)
    {
        var value = MemberFacts.Strip(argument);
        if (value.ConstantValue is { HasValue: true, Value: null })
        {
            values.Add(null);
            return true;
        }

        var type = value.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : value.Type;
        if (!invariant && MayHoldDate(type))
            return false;

        switch (type?.SpecialType)
        {
            case SpecialType.System_String:
                values.Add("x");
                return true;
            case SpecialType.System_Boolean:
                values.Add(true);
                return true;
            // Measured on .NET 11: char implements IFormattable and ignores the format.
            case SpecialType.System_Char:
                values.Add('x');
                return true;
        }

        values.Add(Sample(type) ?? (object)new FormatProbe());
        return true;
    }

    // A date formats through the provider's calendar. Object, interfaces and type parameters can hold one.
    private static bool MayHoldDate(ITypeSymbol? type)
    {
        return type is null || type.SpecialType is SpecialType.System_DateTime or SpecialType.System_Object
                            || type.TypeKind is TypeKind.Interface or TypeKind.TypeParameter or TypeKind.Dynamic or TypeKind.Error
                            || SystemTypes.IsNamed(type, "System", "DateTimeOffset") || SystemTypes.IsNamed(type, "System", "DateOnly")
                            || SystemTypes.IsNamed(type, "System", "ValueType");
    }

    /// <summary>A value of the type whose <c>ToString(format, provider)</c> shows whether the type accepts a format.</summary>
    private static IFormattable? Sample(ITypeSymbol? type)
    {
        if (type is null)
            return null;

        // Every enum accepts the same formats: G, D, X, F in either case, and the empty format.
        if (type.TypeKind == TypeKind.Enum || type.SpecialType == SpecialType.System_Enum)
            return DayOfWeek.Monday;

        switch (type.SpecialType)
        {
            case SpecialType.System_SByte: return (sbyte)-12;
            case SpecialType.System_Byte: return (byte)12;
            case SpecialType.System_Int16: return (short)-1234;
            case SpecialType.System_UInt16: return (ushort)1234;
            case SpecialType.System_Int32: return -123456;
            case SpecialType.System_UInt32: return 123456u;
            case SpecialType.System_Int64: return -123456789L;
            case SpecialType.System_UInt64: return 123456789UL;
            case SpecialType.System_Single: return -1234.5f;
            case SpecialType.System_Double: return -1234.5;
            case SpecialType.System_Decimal: return -1234.5m;
            case SpecialType.System_DateTime: return new DateTime(2026, 7, 1, 13, 45, 30, 123);
        }

        if (SystemTypes.IsNamed(type, "System", "DateTimeOffset"))
            return new DateTimeOffset(2026, 7, 1, 13, 45, 30, 123, TimeSpan.FromHours(2));
        if (SystemTypes.IsNamed(type, "System", "TimeSpan"))
            return new TimeSpan(1, 2, 3, 4, 567);
        if (SystemTypes.IsNamed(type, "System", "Guid"))
            return new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        if (SystemTypes.IsNamed(type, "System.Numerics", "BigInteger"))
            return new BigInteger(-123456789L);
        if (SystemTypes.IsNamed(type, "System.Numerics", "Complex"))
            return new Complex(1.5, -2.5);

        return null;
    }

    /// <summary>
    ///     A date fact about a constant date and time format, or each format of a constant array (docs/rules/WD8102.md).
    ///     <c>zonefree</c>: the format names no time zone, so neither formatting nor parsing reads the
    ///     local zone or the clock behind it: outside quotes and escapes no <c>z</c> or <c>K</c>, and for parsing no
    ///     <c>Z</c>, which the parser reads as UTC; of the standard formats, those without a zone in the invariant
    ///     culture's patterns, and for parsing without the round-trip and RFC formats that the parser handles itself.
    ///     <c>zoned</c>: a custom format with <c>z</c>, so every text that parses carries its offset. <c>dated</c>: the
    ///     format names the full year (at least three <c>y</c>, or a standard format whose pattern holds it), so parsing
    ///     takes no part of the date from the clock and no century from the calendar's two-digit year setting.
    /// </summary>
    public static bool DescribesDate(IOperation argument, string fact, bool formatting)
    {
        var value = Text(argument);
        var formats = Elements(value) ?? new[] { value };
        if (formats.Count == 0)
            return false;

        foreach (var element in formats)
        {
            if (Text(element).ConstantValue is not { HasValue: true, Value: string format } || format.Length == 0)
                return false;

            var holds = fact switch
            {
                "zonefree" => format.Length == 1
                    ? (formatting ? "dDfFgGmMrRsStTuyY" : "dDfFgGmMsStTyY").IndexOf(format[0]) >= 0
                    : !HasSpecifier(format, formatting ? "zK" : "zKZ"),
                "zoned" => format.Length > 1 && HasSpecifier(format, "z"),
                "dated" => format.Length == 1 ? "dDfFgGsyY".IndexOf(format[0]) >= 0 : LongestRun(format, 'y') >= 3,
                _ => false
            };
            if (!holds)
                return false;
        }

        return true;
    }

    // Whether a custom date and time format uses one of the specifiers outside quoted text and escapes.
    private static bool HasSpecifier(string format, string specifiers)
    {
        return LongestRun(format, specifiers) > 0;
    }

    private static int LongestRun(string format, char specifier)
    {
        return LongestRun(format, specifier.ToString());
    }

    // The longest run of the specifiers outside quoted text and escapes; a quote without its pair ends the scan.
    private static int LongestRun(string format, string specifiers)
    {
        int longest = 0, run = 0;
        for (var index = 0; index < format.Length; index++)
        {
            var character = format[index];
            if (character is '\\' or '\'' or '"')
            {
                run = 0;
                if (character == '\\')
                {
                    index++;
                    continue;
                }

                var end = format.IndexOf(character, index + 1);
                if (end < 0)
                    break;

                index = end;
                continue;
            }

            if (specifiers.IndexOf(character) < 0)
            {
                run = 0;
                continue;
            }

            run = run > 0 && format[index - 1] == character ? run + 1 : 1;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    /// <summary>A standard format such as <c>D999999</c> pads its output to the precision.</summary>
    private static bool PrecisionTooLarge(string format)
    {
        if (format.Length < 2 || !IsAsciiLetter(format[0]))
            return false;

        for (var index = 1; index < format.Length; index++)
            if (format[index] is < '0' or > '9')
                return false;

        return format.Length - 1 > MaxDigits;
    }

    // The index and alignment of each item, and the precision of a standard format in it, have at most MaxDigits digits.
    private static bool ItemsAreSmall(string format)
    {
        for (var index = 0; index < format.Length; index++)
        {
            if (format[index] != '{')
                continue;

            if (index + 1 < format.Length && format[index + 1] == '{')
            {
                index++;
                continue;
            }

            var end = format.IndexOf('}', index + 1);
            if (end < 0)
                return true;

            var item = format.Substring(index + 1, end - index - 1);
            var colon = item.IndexOf(':');
            var head = colon < 0 ? item : item.Substring(0, colon);
            if (LongestDigitRun(head) > MaxDigits || colon >= 0 && PrecisionTooLarge(item.Substring(colon + 1)))
                return false;

            index = end;
        }

        return true;
    }

    private static int LongestDigitRun(string text)
    {
        int longest = 0, run = 0;
        foreach (var character in text)
        {
            run = character is >= '0' and <= '9' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    private static bool IsAsciiLetter(char character)
    {
        return character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    }

    /// <summary>The text behind a conversion to a span, as in the span overloads of <c>TryParseExact</c>.</summary>
    public static IOperation Text(IOperation argument)
    {
        var value = MemberFacts.Strip(argument);
        while (value is IConversionOperation { Operand: { Type.SpecialType: SpecialType.System_String } operand })
            value = MemberFacts.Strip(operand);

        return value;
    }

    /// <summary>The elements of an array creation with an initializer or of a collection expression without spreads.</summary>
    public static IReadOnlyList<IOperation>? Elements(IOperation value)
    {
        switch (MemberFacts.Strip(value))
        {
            case IArrayCreationOperation { Initializer: { } initializer, DimensionSizes.Length: 1 }:
                return initializer.ElementValues;
            case ICollectionExpressionOperation collection:
                foreach (var element in collection.Elements)
                    if (element is ISpreadOperation)
                        return null;

                return collection.Elements;
            default:
                return null;
        }
    }

    /// <summary>Formats without a format string and fails with one, as a type whose own <c>ToString</c> decides it.</summary>
    private sealed class FormatProbe : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider)
        {
            return string.IsNullOrEmpty(format) ? "" : throw new FormatException($"Format string '{format}' is not supported by FormatProbe.");
        }

        public override string ToString()
        {
            return "";
        }
    }
}
