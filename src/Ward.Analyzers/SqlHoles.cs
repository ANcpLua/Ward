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

        while (expression is ParenthesizedExpressionSyntax parenthesized) {
            expression = parenthesized.Expression;
        }

        return model.GetOperation(expression, cancellationToken) is { } operation &&
               IsFixedText(operation, new Scope(model, model.GetEnclosingSymbol(expression.SpanStart, cancellationToken)?.ContainingType, null, cancellationToken), 0);
    }

    /// <summary>Where <see cref="IsFixedText"/> looks: the file's model, the type the hole is in, and the in-file helper being read, if any.</summary>
    private readonly struct Scope(SemanticModel model, INamedTypeSymbol? type, IMethodSymbol? helper, CancellationToken cancellationToken) {
        public SemanticModel Model { get; } = model;
        public INamedTypeSymbol? Type { get; } = type;
        public IMethodSymbol? Helper { get; } = helper;
        public CancellationToken CancellationToken { get; } = cancellationToken;
    }

    private const int MaxDepth = 4;

    /// <summary>
    /// Whether the text comes only from code: constants and `+`, interpolation, `?:` or `switch` over them
    /// (a condition only chooses). Outside a helper also a static member, a Quote/Escape call, a local
    /// never written after its declaration whose initializer qualifies (nami's StoreScan: `var source =
    /// Quote(schema) + "." + Quote(table)`), and a call to an in-file helper with constant arguments (nami's
    /// `{At("metric_points")}`, 2026-12-11). Inside that helper only its parameters, constants and static
    /// readonly fields count, so a helper that reads anything else keeps the hole reported.
    /// </summary>
    private static bool IsFixedText(IOperation operation, Scope scope, int depth) {
        switch (operation) {
            case { ConstantValue.HasValue: true }:
            case IThrowOperation:
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: true } }:
                return true;
            case IConversionOperation conversion:
                return IsFixedText(conversion.Operand, scope, depth);
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } concatenation:
                return IsFixedText(concatenation.LeftOperand, scope, depth) && IsFixedText(concatenation.RightOperand, scope, depth);
            case IInterpolatedStringOperation interpolated:
                foreach (var part in interpolated.Parts) {
                    if (part is IInterpolationOperation hole && !IsFixedText(hole.Expression, scope, depth)) {
                        return false;
                    }
                }

                return true;
            case IConditionalOperation conditional:
                return conditional.WhenFalse is not null && IsFixedText(conditional.WhenTrue, scope, depth) && IsFixedText(conditional.WhenFalse, scope, depth);
            case ISwitchExpressionOperation choice:
                return choice.Arms.All(arm => IsFixedText(arm.Value, scope, depth));
            case IParameterReferenceOperation parameter:
                return scope.Helper is not null && SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, scope.Helper);
        }

        if (scope.Helper is not null || depth >= MaxDepth) {
            return false;
        }

        return operation switch {
            IFieldReferenceOperation { Field.IsStatic: true } or IPropertyReferenceOperation { Property.IsStatic: true } => true,
            IInvocationOperation invocation => IsSanitizer(invocation.TargetMethod) || IsFixedHelperCall(invocation, scope, depth),
            ILocalReferenceOperation local => IsFixedLocal(local.Local, scope, depth),
            _ => false,
        };
    }

    private static bool IsSanitizer(IMethodSymbol method) =>
        method.Name.IndexOf("Quote", StringComparison.Ordinal) >= 0 || method.Name.IndexOf("Escape", StringComparison.Ordinal) >= 0;

    // A local function, or a private or static method of the same type, declared in this file, called with
    // constant arguments only; its returned expression must be fixed text over its parameters.
    private static bool IsFixedHelperCall(IInvocationOperation invocation, Scope scope, int depth) {
        var helper = invocation.TargetMethod;
        if (!invocation.Arguments.All(static argument => argument.Value.ConstantValue.HasValue) ||
            helper.DeclaringSyntaxReferences.Length != 1 ||
            helper.DeclaringSyntaxReferences[0].SyntaxTree != scope.Model.SyntaxTree ||
            !(helper.MethodKind == MethodKind.LocalFunction ||
              (helper.MethodKind == MethodKind.Ordinary && (helper.DeclaredAccessibility == Accessibility.Private || helper.IsStatic) &&
               !helper.IsVirtual && !helper.IsOverride && !helper.IsAbstract &&
               SymbolEqualityComparer.Default.Equals(helper.ContainingType, scope.Type)))) {
            return false;
        }

        var returned = helper.DeclaringSyntaxReferences[0].GetSyntax(scope.CancellationToken) switch {
            LocalFunctionStatementSyntax local => ReturnedExpression(local.ExpressionBody, local.Body),
            MethodDeclarationSyntax method => ReturnedExpression(method.ExpressionBody, method.Body),
            _ => null,
        };
        return returned is not null &&
               scope.Model.GetOperation(returned, scope.CancellationToken) is { } operation &&
               IsFixedText(operation, new Scope(scope.Model, scope.Type, helper, scope.CancellationToken), depth + 1);
    }

    private static ExpressionSyntax? ReturnedExpression(ArrowExpressionClauseSyntax? arrow, BlockSyntax? body) =>
        arrow?.Expression ?? (body is { Statements.Count: 1 } && body.Statements[0] is ReturnStatementSyntax { Expression: { } value } ? value : null);

    // A local whose initializer is fixed text and which nothing writes after its declaration.
    private static bool IsFixedLocal(ILocalSymbol local, Scope scope, int depth) {
        if (local.DeclaringSyntaxReferences.Length != 1 ||
            local.DeclaringSyntaxReferences[0].GetSyntax(scope.CancellationToken) is not VariableDeclaratorSyntax { Initializer.Value: { } initializer } declarator ||
            declarator.SyntaxTree != scope.Model.SyntaxTree ||
            IsWrittenAgain(declarator, local, scope)) {
            return false;
        }

        return scope.Model.GetOperation(initializer, scope.CancellationToken) is { } operation && IsFixedText(operation, scope, depth + 1);
    }

    private static bool IsWrittenAgain(VariableDeclaratorSyntax declarator, ILocalSymbol local, Scope scope) {
        var block = declarator.Ancestors().FirstOrDefault(static node => node is BlockSyntax or SwitchSectionSyntax or CompilationUnitSyntax);
        if (block is null) {
            return true;
        }

        foreach (var name in block.DescendantNodes().OfType<IdentifierNameSyntax>()) {
            if (name.Identifier.ValueText == local.Name &&
                name.Parent switch {
                    AssignmentExpressionSyntax assignment => assignment.Left == name,
                    ArgumentSyntax argument => !argument.RefKindKeyword.IsKind(SyntaxKind.None),
                    PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax or RefExpressionSyntax => true,
                    _ => false,
                } &&
                SymbolEqualityComparer.Default.Equals(scope.Model.GetSymbolInfo(name, scope.CancellationToken).Symbol, local)) {
                return true;
            }
        }

        return false;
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

        return type.TypeKind == TypeKind.Interface && type is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace.Name: "System" } };
    }
}
