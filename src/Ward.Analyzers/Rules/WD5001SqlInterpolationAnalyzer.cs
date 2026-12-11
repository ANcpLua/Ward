using System.Text;
using System.Text.RegularExpressions;

namespace Ward.Rules;

/// <summary>An interpolated string with a variable hole assigned to CommandText. Migrated from AL1306.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD5001SqlInterpolationAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD5001];

    protected override void Register(AnalysisContext context) =>
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SimpleAssignmentExpression);

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var assignment = (AssignmentExpressionSyntax)context.Node;
        if (assignment.Right is not InterpolatedStringExpressionSyntax interpolated ||
            assignment.Left is not MemberAccessExpressionSyntax { Name.Identifier.Text: "CommandText" } target ||
            context.SemanticModel.GetSymbolInfo(target, context.CancellationToken).Symbol is not IPropertySymbol property ||
            !IsDbCommand(property.ContainingType)) {
            return;
        }

        var contents = interpolated.Contents;
        for (var i = 0; i < contents.Count; i++) {
            if (contents[i] is InterpolationSyntax hole &&
                IsValuePosition(i > 0 ? contents[i - 1] : null, i + 1 < contents.Count ? contents[i + 1] : null) &&
                !InSetStatement(contents, i) &&
                context.SemanticModel.GetTypeInfo(hole.Expression, context.CancellationToken).Type?.SpecialType is SpecialType.System_String or SpecialType.System_Object or SpecialType.System_Char &&
                !context.SemanticModel.GetConstantValue(hole.Expression, context.CancellationToken).HasValue &&
                !IsStructural(hole.Expression, context.SemanticModel, context.CancellationToken)) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD5001, hole.GetLocation(), hole.Expression.ToString()));
                return;
            }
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

    // `SET search_path = {schema}`, `SET LOCAL statement_timeout TO '{ms}'`: PostgreSQL and DuckDB take no
    // parameter in a SET statement, so the fix's placeholder would not run (the 2026-12-11 debunk). The
    // statement is the text since the last `;`; a T-SQL `SET @name = ...` sets a variable and stays a value.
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

    private static readonly string[] s_valueMarkers = ["=", "<", ">", " LIKE", " IN (", " IN(", "VALUES (", "VALUES("];

    // A static member holds SQL shape decided in code (nami's generated column lists), and a call to a
    // Quote/Escape method is the sanitizer itself; neither is a value from input. nami's six findings on
    // 2026-12-11 were these, and its CA2100 review had traced each to generated or quoted text.
    private static bool IsStructural(ExpressionSyntax expression, SemanticModel model, CancellationToken cancellationToken) {
        var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
        if (symbol is IFieldSymbol { IsStatic: true } or IPropertySymbol { IsStatic: true }) {
            return true;
        }

        return symbol is IMethodSymbol method &&
               (method.Name.IndexOf("Quote", StringComparison.Ordinal) >= 0 || method.Name.IndexOf("Escape", StringComparison.Ordinal) >= 0);
    }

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

        if (type.TypeKind == TypeKind.Interface && type is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } }) {
            return true;
        }

        return false;
    }
}
