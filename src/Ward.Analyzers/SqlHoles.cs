using System.Text;
using System.Text.RegularExpressions;

namespace Ward;

/// <summary>Where a hole sits in SQL: a value takes a parameter (WD5001), anything else does not (WD5002).</summary>
internal enum SqlPosition { Value, Other }

/// <summary>
/// The string holes of the SQL assigned to a DbCommand's CommandText, interpolated or joined with `+`, that code
/// does not fix, with their position. Shared by WD5001 and WD5002. Until 0.1.1 a hole outside value position went
/// unreported; a review on 2026-12-11 asked for it back with advice that fits a name, since
/// `SET search_path = {tenant}` from input is an injection point a parameter cannot close.
/// </summary>
internal static class SqlHoles {
    public static IEnumerable<(SyntaxNode Hole, ExpressionSyntax Expression, SqlPosition Position)> Find(AssignmentExpressionSyntax assignment, SemanticModel model, CancellationToken cancellationToken) {
        var target = assignment.Left switch {
            MemberAccessExpressionSyntax { Name.Identifier.Text: "CommandText" } member => (SyntaxNode)member,
            IdentifierNameSyntax { Identifier.Text: "CommandText" } name => name,
            MemberBindingExpressionSyntax { Name.Identifier.Text: "CommandText" } binding => binding,
            ConditionalAccessExpressionSyntax { WhenNotNull: MemberBindingExpressionSyntax { Name.Identifier.Text: "CommandText" } binding } => binding,
            _ => null,
        };
        if (target is null ||
            model.GetSymbolInfo(target, cancellationToken).Symbol is not IPropertySymbol property ||
            !IsDbCommand(property.ContainingType)) {
            yield break;
        }

        foreach (var parts in ExpandParts(assignment.Right, model, cancellationToken)) {
            foreach (var hole in Find(parts, model, cancellationToken)) {
                yield return hole;
            }
        }
    }

    // The fuzz test put parentheses around the string on 2026-12-23 and both rules went quiet: they looked at
    // the assigned expression only when it was the interpolated string itself.
    private static IEnumerable<ExpressionSyntax> Texts(ExpressionSyntax assigned) => assigned switch {
        ParenthesizedExpressionSyntax inner => Texts(inner.Expression),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } suppressed => Texts(suppressed.Operand),
        CastExpressionSyntax cast => Texts(cast.Expression),
        ConditionalExpressionSyntax choice => Texts(choice.WhenTrue).Concat(Texts(choice.WhenFalse)),
        SwitchExpressionSyntax choice => choice.Arms.SelectMany(static arm => Texts(arm.Expression)),
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce => Texts(coalesce.Left).Concat(Texts(coalesce.Right)),
        _ => [assigned],
    };

    /// <summary>SQL written in code (<see cref="Text"/>) or a hole in it; <see cref="Joined"/> for one that `+` adds.</summary>
    private readonly struct Part(string? text, SyntaxNode? hole, ExpressionSyntax? expression, bool joined) {
        public string? Text { get; } = text;
        public SyntaxNode? Hole { get; } = hole;
        public ExpressionSyntax? Expression { get; } = expression;
        public bool Joined { get; } = joined;
    }

    private const int MaxProductBranches = 16;

    private static List<List<Part>> ExpandParts(ExpressionSyntax text, SemanticModel model, CancellationToken cancellationToken) {
        var branches = new List<List<Part>>();
        foreach (var candidate in Texts(text)) {
            switch (candidate) {
                case InterpolatedStringExpressionSyntax interpolated: {
                    var parts = new List<Part>(interpolated.Contents.Count);
                    foreach (var content in interpolated.Contents) {
                        parts.Add(content is InterpolationSyntax hole
                            ? new Part(null, hole, hole.Expression, joined: false)
                            : new Part(((InterpolatedStringTextSyntax)content).TextToken.ValueText, null, null, joined: false));
                    }

                    branches.Add(parts);
                    break;
                }
                case var _ when model.GetConstantValue(candidate, cancellationToken) is { HasValue: true, Value: string constant }:
                    branches.Add([new Part(constant, null, null, joined: false)]);
                    break;
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum: {
                    var leftBranches = ExpandParts(sum.Left, model, cancellationToken);
                    var rightBranches = ExpandParts(sum.Right, model, cancellationToken);
                    if (leftBranches.Count == 0 || rightBranches.Count == 0) {
                        break;
                    }

                    if ((long)leftBranches.Count * rightBranches.Count <= MaxProductBranches) {
                        foreach (var left in leftBranches) {
                            foreach (var right in rightBranches) {
                                branches.Add(CombineParts(left, right));
                            }
                        }
                    }
                    else {
                        // Cap only the cartesian product so every left and every right branch still runs at least once.
                        var count = Math.Max(leftBranches.Count, rightBranches.Count);
                        for (var i = 0; i < count; i++) {
                            branches.Add(CombineParts(leftBranches[i % leftBranches.Count], rightBranches[i % rightBranches.Count]));
                        }
                    }

                    break;
                }
                default:
                    branches.Add([new Part(null, candidate, candidate, joined: true)]);
                    break;
            }
        }

        return branches;
    }

    private static List<Part> CombineParts(List<Part> left, List<Part> right) {
        var combined = new List<Part>(left.Count + right.Count);
        combined.AddRange(left);
        combined.AddRange(right);
        return combined;
    }

    private static IEnumerable<(SyntaxNode Hole, ExpressionSyntax Expression, SqlPosition Position)> Find(List<Part> parts, SemanticModel model, CancellationToken cancellationToken) {
        // The SQL before each hole, earlier holes as `?`: a hole's position depends on all of it, since a
        // literal opened before an earlier hole may still be open (`'{lo}-{hi}'`).
        var sql = new StringBuilder();
        for (var i = 0; i < parts.Count; i++) {
            if (parts[i] is not { Hole: { } hole, Expression: { } expression }) {
                sql.Append(parts[i].Text);
                continue;
            }

            var before = sql.ToString();
            sql.Append('?');
            var state = Lex(before);
            if (model.GetTypeInfo(expression, cancellationToken).Type?.SpecialType is not (SpecialType.System_String or SpecialType.System_Object or SpecialType.System_Char) ||
                model.GetConstantValue(expression, cancellationToken).HasValue ||
                IsFixedInCode(expression, model, quoting: state.Inside != Inside.SingleQuote, cancellationToken)) {
                continue;
            }

            if (IsValuePosition(before, i + 1 < parts.Count ? parts[i + 1].Text ?? "" : "", state)) {
                yield return (hole, expression, SqlPosition.Value);
            }
            else if (!parts[i].Joined) {
                // `select + " LIMIT 1"`: what `+` adds outside value position is SQL built elsewhere.
                yield return (hole, expression, SqlPosition.Other);
            }
        }
    }

    // Inside a single-quoted literal a hole is a value, whatever text is next to it (`LIKE '%{term}%'`,
    // `'{file}.json'`), also in a SET statement: up to 0.1.2 the text beside the hole decided, so these were
    // names whose identifier quoting leaves a `'` free to end the literal (issue 1, review of c35dd77).
    // Outside quotes a value sits right after a comparison, LIKE, BETWEEN or BETWEEN … AND, or in an
    // `IN (…)` or `VALUES (…)` list; a table or column name sits after FROM or SELECT, in double quotes, or
    // before a dot. nami's five remaining findings on 2026-12-11 were all names or numbers (`FROM {source}`,
    // `"{column}"`, `{table}.project_id`, `LIMIT {limit}`).
    private static bool IsValuePosition(string before, string after, SqlState state) {
        if (state.Inside == Inside.SingleQuote) {
            return true;
        }

        if (state.Inside != Inside.Sql || after.StartsWith(".", StringComparison.Ordinal) || InSetStatement(before)) {
            return false;
        }

        var text = before.TrimEnd();
        return text.EndsWith("=", StringComparison.Ordinal) || text.EndsWith("<", StringComparison.Ordinal) || text.EndsWith(">", StringComparison.Ordinal) ||
               s_valueKeyword.IsMatch(text) ||
               (state.InValueList && (text.EndsWith("(", StringComparison.Ordinal) || text.EndsWith(",", StringComparison.Ordinal)));
    }

    private static readonly Regex s_valueKeyword = new(
        @"(?:\b(?:I?LIKE|BETWEEN)|\bBETWEEN\s+(?:'(?:[^']|'')*'|[^\s']+)\s+AND)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // `SET search_path = {schema}`: PostgreSQL and DuckDB take no parameter in a SET statement (the
    // 2026-12-11 debunk), so an unquoted hole is not a value position even after `=`. The statement is the
    // text since the last `;`; a T-SQL `SET @name = ...` sets a variable and stays a value.
    private static bool InSetStatement(string before) =>
        s_setStatement.IsMatch(before.Substring(before.LastIndexOf(';') + 1));

    private static readonly Regex s_setStatement = new(
        @"^\s*SET\s+(?:(?:LOCAL|SESSION)\s+)?[A-Za-z_][\w.]*\s*(?:=|\bTO\b)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private enum Inside { Sql, SingleQuote, DoubleQuote, Comment }

    /// <summary>Where the SQL text before a hole ends: inside a quote or comment, and inside a value list.</summary>
    private readonly struct SqlState(Inside inside, bool inValueList) {
        public Inside Inside { get; } = inside;
        public bool InValueList { get; } = inValueList;
    }

    // `''` and `""` close and reopen, which leaves the state as an escaped quote should. A paren holds values
    // when VALUES or IN opens it, or when it follows such a list after a comma (`VALUES (1, 'a'), (2, {x})`).
    private static SqlState Lex(string sql) {
        var inside = Inside.Sql;
        var lists = new Stack<bool>();
        var afterList = false;
        for (var i = 0; i < sql.Length; i++) {
            var c = sql[i];
            if (inside != Inside.Sql) {
                if ((inside == Inside.SingleQuote && c == '\'') || (inside == Inside.DoubleQuote && c == '"')) {
                    inside = Inside.Sql;
                }

                continue;
            }

            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
            switch (c) {
                case '\'':
                    inside = Inside.SingleQuote;
                    break;
                case '"':
                    inside = Inside.DoubleQuote;
                    break;
                case '-' when next == '-':
                    i = sql.IndexOf('\n', i);
                    if (i < 0) {
                        return new SqlState(Inside.Comment, inValueList: false);
                    }

                    break;
                case '/' when next == '*':
                    i = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (i < 0) {
                        return new SqlState(Inside.Comment, inValueList: false);
                    }

                    i++;
                    break;
                case '(':
                    var head = sql.Substring(0, i).TrimEnd();
                    lists.Push(s_listHead.IsMatch(head) || (afterList && head.EndsWith(",", StringComparison.Ordinal)));
                    afterList = false;
                    break;
                case ')':
                    afterList = lists.Count > 0 && lists.Pop();
                    break;
                default:
                    if (c != ',' && !char.IsWhiteSpace(c)) {
                        afterList = false;
                    }

                    break;
            }
        }

        return new SqlState(inside, lists.Count > 0 && lists.Peek());
    }

    private static readonly Regex s_listHead = new(@"\b(?:VALUES|IN)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A static member holds SQL shape decided in code (nami's generated column lists), a call to a
    // Quote/Escape method is the sanitizer itself, and a `switch` or `?:` whose results are all constants is
    // an allow-list in the hole; none is text from input. nami's six findings on 2026-12-11 were the first
    // two kinds, and its CA2100 review had traced each to generated or quoted text.
    // Inside a single-quoted literal identifier quoting fixes nothing (`'{QuoteIdentifier(ms)}'` still ends at
    // a `'` in the input), so `quoting` is false there and a Quote/Escape call does not count (issue 1).
    private static bool IsFixedInCode(ExpressionSyntax expression, SemanticModel model, bool quoting, CancellationToken cancellationToken) {
        var symbol = model.GetSymbolInfo(expression, cancellationToken).Symbol;
        if (symbol is IFieldSymbol { IsStatic: true } or IPropertySymbol { IsStatic: true }) {
            return true;
        }

        while (expression is ParenthesizedExpressionSyntax parenthesized) {
            expression = parenthesized.Expression;
        }

        return model.GetOperation(expression, cancellationToken) is { } operation &&
               IsFixedText(operation, new Scope(model, model.GetEnclosingSymbol(expression.SpanStart, cancellationToken)?.ContainingType, null, quoting, cancellationToken), 0);
    }

    /// <summary>Where <see cref="IsFixedText"/> looks: the file's model, the type the hole is in, the in-file
    /// helper being read, if any, and whether identifier quoting fixes the hole.</summary>
    private readonly struct Scope(SemanticModel model, INamedTypeSymbol? type, IMethodSymbol? helper, bool quoting, CancellationToken cancellationToken) {
        public SemanticModel Model { get; } = model;
        public INamedTypeSymbol? Type { get; } = type;
        public IMethodSymbol? Helper { get; } = helper;
        public bool Quoting { get; } = quoting;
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
            IInvocationOperation invocation => (scope.Quoting && IsSanitizer(invocation.TargetMethod)) || IsFixedJoin(invocation, scope, depth) ||
                                               IsFixedHelperCall(invocation, scope, depth),
            ILocalReferenceOperation local => IsFixedLocal(local.Local, scope, depth),
            _ => false,
        };
    }

    // A method named Quote… or Escape…, and none from the System namespaces but DbCommandBuilder's
    // QuoteIdentifier: up to 0.1.2 any name containing Quote or Escape counted, so `StripQuotes(table)` and
    // `Regex.Escape(table)` passed as quoted (issue 1).
    private static bool IsSanitizer(IMethodSymbol method) {
        if (!method.Name.StartsWith("Quote", StringComparison.Ordinal) && !method.Name.StartsWith("Escape", StringComparison.Ordinal)) {
            return false;
        }

        var root = method.ContainingNamespace;
        while (root is { ContainingNamespace.IsGlobalNamespace: false }) {
            root = root.ContainingNamespace;
        }

        if (root?.Name != "System") {
            return true;
        }

        for (var type = method.ContainingType; type is not null; type = type.BaseType) {
            if (type is { Name: "DbCommandBuilder", ContainingNamespace: { Name: "Common", ContainingNamespace: { Name: "Data", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } } }) {
                return true;
            }
        }

        return false;
    }

    // `string.Join(", ", Columns)` or `string.Concat(...)` over fixed text joins names fixed in code (issue 1).
    private static bool IsFixedJoin(IInvocationOperation invocation, Scope scope, int depth) =>
        invocation.TargetMethod is { Name: "Join" or "Concat", ContainingType.SpecialType: SpecialType.System_String } &&
        invocation.Arguments.All(argument => UnwrapConversions(argument.Value) switch {
            IArrayCreationOperation { Initializer: { } elements } =>
                elements.ElementValues.All(element => IsFixedText(element, scope, depth + 1)),
            ICollectionExpressionOperation collection =>
                collection.Elements.All(element => element is not ISpreadOperation && IsFixedText(element, scope, depth + 1)),
            var value => IsFixedText(value, scope, depth + 1),
        });

    private static IOperation UnwrapConversions(IOperation operation) {
        while (operation is IConversionOperation conversion) {
            operation = conversion.Operand;
        }

        return operation;
    }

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
               IsFixedText(operation, new Scope(scope.Model, scope.Type, helper, scope.Quoting, scope.CancellationToken), depth + 1);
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

    // Looked up in the whole member, not the declaring block: a local declared in one switch section is in
    // scope in the others, and up to 0.1.2 a write there went unseen, as did a deconstruction (issue 1).
    private static bool IsWrittenAgain(VariableDeclaratorSyntax declarator, ILocalSymbol local, Scope scope) {
        var body = declarator.Ancestors().FirstOrDefault(static node => node is MemberDeclarationSyntax and not GlobalStatementSyntax or CompilationUnitSyntax);
        if (body is null) {
            return true;
        }

        foreach (var name in body.DescendantNodes().OfType<IdentifierNameSyntax>()) {
            if (name.Identifier.ValueText == local.Name &&
                IsWrite(name) &&
                SymbolEqualityComparer.Default.Equals(scope.Model.GetSymbolInfo(name, scope.CancellationToken).Symbol, local)) {
                return true;
            }
        }

        return false;
    }

    // `x = …`, `x += …`, `(x) = …`, `(x, _) = …`, `out x`, `ref x`, `x++`.
    private static bool IsWrite(ExpressionSyntax target) {
        while (true) {
            if (target.Parent is ParenthesizedExpressionSyntax parenthesized) {
                target = parenthesized;
            }
            else if (target.Parent is ArgumentSyntax { Parent: TupleExpressionSyntax tuple } element && element.RefKindKeyword.IsKind(SyntaxKind.None)) {
                target = tuple;
            }
            else {
                break;
            }
        }

        return target.Parent switch {
            AssignmentExpressionSyntax assignment => assignment.Left == target,
            ArgumentSyntax argument => argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression } => true,
            PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression } => true,
            RefExpressionSyntax => true,
            _ => false,
        };
    }

    private static bool IsDbCommand(ITypeSymbol type) {
        for (var current = type; current is not null; current = current.BaseType) {
            if (current is { Name: "DbCommand", ContainingNamespace: { Name: "Common", ContainingNamespace: { Name: "Data", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } } }) {
                return true;
            }

            foreach (var candidate in current.AllInterfaces) {
                if (candidate is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } }) {
                    return true;
                }
            }
        }

        return type.TypeKind == TypeKind.Interface && type is { Name: "IDbCommand", ContainingNamespace: { Name: "Data", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } };
    }
}
