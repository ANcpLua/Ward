using System.Text;
using System.Text.RegularExpressions;

namespace Ward;

/// <summary>Where a hole sits in SQL: a value takes a parameter (WD5001), anything else does not (WD5002).</summary>
internal enum SqlPosition { Value, Other }

/// <summary>
/// The string holes of an interpolated string assigned to a DbCommand's CommandText that SQL code does not
/// fix, with their position. Shared by WD5001 and WD5002. Until 0.1.1 a hole outside value position went
/// unreported; a review on 2026-12-11 asked for it back with advice that fits a name, since
/// `SET search_path = {tenant}` from input is an injection point a parameter cannot close.
/// </summary>
internal static class SqlHoles {
    public static IEnumerable<(InterpolationSyntax Hole, SqlPosition Position)> Find(AssignmentExpressionSyntax assignment, SemanticModel model, CancellationToken cancellationToken) {
        if (assignment.Right is not InterpolatedStringExpressionSyntax interpolated ||
            assignment.Left is not MemberAccessExpressionSyntax { Name.Identifier.Text: "CommandText" } target ||
            model.GetSymbolInfo(target, cancellationToken).Symbol is not IPropertySymbol property ||
            !IsDbCommand(property.ContainingType)) {
            yield break;
        }

        var contents = interpolated.Contents;
        for (var i = 0; i < contents.Count; i++) {
            if (contents[i] is not InterpolationSyntax hole ||
                model.GetTypeInfo(hole.Expression, cancellationToken).Type?.SpecialType is not (SpecialType.System_String or SpecialType.System_Object or SpecialType.System_Char) ||
                model.GetConstantValue(hole.Expression, cancellationToken).HasValue ||
                IsFixedInCode(hole.Expression, model, cancellationToken)) {
                continue;
            }

            var value = !InSetStatement(contents, i) &&
                        IsValuePosition(i > 0 ? contents[i - 1] : null, i + 1 < contents.Count ? contents[i + 1] : null);
            yield return (hole, value ? SqlPosition.Value : SqlPosition.Other);
        }
    }

    // A value sits inside single quotes or right after a comparison; a table or column name sits after
    // FROM or SELECT, in double quotes, or before a dot. nami's five remaining findings on 2026-12-11 were
    // all names or numbers (`FROM {source}`, `"{column}"`, `{table}.project_id`, `LIMIT {limit}`).
    private static bool IsValuePosition(InterpolatedStringContentSyntax? before, InterpolatedStringContentSyntax? after) {
        var next = after is InterpolatedStringTextSyntax following ? following.TextToken.ValueText : "";
        if (next.StartsWith(".", StringComparison.Ordinal) || next.StartsWith("\"", StringComparison.Ordinal)) {
            return false;
        }

        var text = before is InterpolatedStringTextSyntax preceding ? preceding.TextToken.ValueText.TrimEnd() : "";
        if (text.EndsWith("'", StringComparison.Ordinal)) {
            return true;
        }

        foreach (var marker in s_valueMarkers) {
            if (text.EndsWith(marker, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] s_valueMarkers = ["=", "<", ">", " LIKE", " IN (", " IN(", "VALUES (", "VALUES("];

    // `SET search_path = {schema}`, `SET LOCAL statement_timeout TO '{ms}'`: PostgreSQL and DuckDB take no
    // parameter in a SET statement (the 2026-12-11 debunk), so the hole is not a value position even after
    // `=`. The statement is the text since the last `;`; a T-SQL `SET @name = ...` sets a variable and
    // stays a value.
    private static bool InSetStatement(SyntaxList<InterpolatedStringContentSyntax> contents, int hole) {
        var before = new StringBuilder();
        for (var i = 0; i < hole; i++) {
            before.Append(contents[i] is InterpolatedStringTextSyntax text ? text.TextToken.ValueText : "?");
        }

        var statement = before.ToString();
        return s_setStatement.IsMatch(statement.Substring(statement.LastIndexOf(';') + 1));
    }

    private static readonly Regex s_setStatement = new(
        @"^\s*SET\s+(?:(?:LOCAL|SESSION)\s+)?[A-Za-z_][\w.]*\s*(?:=|\bTO\b)\s*'?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A static member holds SQL shape decided in code (nami's generated column lists), a call to a
    // Quote/Escape method is the sanitizer itself, and a `switch` or `?:` whose results are all constants is
    // an allow-list in the hole; none is text from input. nami's six findings on 2026-12-11 were the first
    // two kinds, and its CA2100 review had traced each to generated or quoted text.
    private static bool IsFixedInCode(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) {
        var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
        if (symbol is IFieldSymbol { IsStatic: true } or IPropertySymbol { IsStatic: true }) {
            return true;
        }

        if (symbol is IMethodSymbol method &&
            (method.Name.IndexOf("Quote", StringComparison.Ordinal) >= 0 || method.Name.IndexOf("Escape", StringComparison.Ordinal) >= 0)) {
            return true;
        }

        while (expression is ParenthesizedExpressionSyntax parenthesized) {
            expression = parenthesized.Expression;
        }

        return model.GetOperation(expression, cancellationToken) is (IConditionalOperation or ISwitchExpressionOperation) and var choice &&
               IsConstantChoice(choice);
    }

    private static bool IsConstantChoice(IOperation? operation) => operation switch {
        null => false,
        { ConstantValue.HasValue: true } => true,
        IConversionOperation conversion => IsConstantChoice(conversion.Operand),
        IThrowOperation => true,
        IConditionalOperation conditional => IsConstantChoice(conditional.WhenTrue) && IsConstantChoice(conditional.WhenFalse),
        ISwitchExpressionOperation choice => choice.Arms.All(static arm => IsConstantChoice(arm.Value)),
        _ => false,
    };

    private static bool IsDbCommand(ITypeSymbol type) {
        for (var current = type; current is not null; current = current.BaseType) {
            if (current is { Name: "DbCommand", ContainingNamespace: { Name: "Common", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } } }) {
                return true;
            }

            foreach (var candidate in current.AllInterfaces) {
                if (candidate is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } }) {
                    return true;
                }
            }
        }

        return type.TypeKind == TypeKind.Interface && type is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } };
    }
}
