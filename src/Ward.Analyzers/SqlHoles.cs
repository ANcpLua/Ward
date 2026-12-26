using System.Text;
using System.Text.RegularExpressions;

namespace Ward;

/// <summary>Where a hole sits in SQL: a value takes a parameter (WD5001), anything else does not (WD5002).</summary>
internal enum SqlPosition { Value, Other }

/// <summary>
/// The string holes of the SQL assigned to a DbCommand's CommandText, interpolated or joined with `+`, that code
/// does not fix, with their position. Shared by WD5001 and WD5002.
/// </summary>
internal static class SqlHoles {
    private const int MaxTextBranches = 256;
    private const int MaxProductBranches = 16;
    private const int MaxAddDepth = 128;
    private const int MaxDepth = 4;

    private static readonly Regex s_valueKeyword = new(
        @"\b(?:I?LIKE|BETWEEN|SIMILAR\s+TO|GLOB|REGEXP|DISTINCT\s+FROM)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // PostgreSQL / DuckDB / MySQL SET statements take no parameter for unquoted settings (`SET search_path = {s}`,
    // `SET TIME ZONE = {tz}`); T-SQL `SET @name = ...` sets a variable and stays a value.
    private static readonly Regex s_setStatement = new(
        @"^\s*SET\s+(?:(?:LOCAL|SESSION|GLOBAL|PERSIST)\s+)?(?:""(?:[^""]|"""")+""|[A-Za-z_][\w.]*(?:\s+[A-Za-z_]\w*)?)\s*(?:=|\bTO\b)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static DbSymbols? CreateSymbols(Compilation compilation) => DbSymbols.TryCreate(compilation);

    public static (SyntaxNode Hole, ExpressionSyntax Expression)? FindFirst(
        AssignmentExpressionSyntax assignment,
        SemanticModel model,
        DbSymbols symbols,
        SqlPosition desiredPosition,
        CancellationToken cancellationToken) {
        var target = assignment.Left switch {
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "CommandText" } member => (SyntaxNode)member,
            IdentifierNameSyntax { Identifier.ValueText: "CommandText" } name => name,
            MemberBindingExpressionSyntax { Name.Identifier.ValueText: "CommandText" } binding => binding,
            _ => null,
        };
        if (target is null ||
            model.GetSymbolInfo(target, cancellationToken).Symbol is not IPropertySymbol property ||
            !symbols.IsDbCommand(property.ContainingType)) {
            return null;
        }

        foreach (var parts in ExpandParts(assignment.Right, model, 0, cancellationToken)) {
            if (FindInParts(parts, model, symbols, desiredPosition, cancellationToken) is { } found) {
                return found;
            }
        }

        return null;
    }

    private static List<ExpressionSyntax> CollectTexts(ExpressionSyntax assigned) {
        var results = new List<ExpressionSyntax>();
        var stack = new Stack<ExpressionSyntax>();
        stack.Push(assigned);
        while (stack.Count > 0 && results.Count < MaxTextBranches) {
            var current = stack.Pop();
            switch (current) {
                case ParenthesizedExpressionSyntax inner: stack.Push(inner.Expression); break;
                case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } s: stack.Push(s.Operand); break;
                case CastExpressionSyntax cast when CanExpand(cast.Expression): stack.Push(cast.Expression); break;
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AsExpression } asExpr when CanExpand(asExpr.Left): stack.Push(asExpr.Left); break;
                case ConditionalExpressionSyntax c: stack.Push(c.WhenFalse); stack.Push(c.WhenTrue); break;
                case SwitchExpressionSyntax sw:
                    for (var i = sw.Arms.Count - 1; i >= 0; i--) { stack.Push(sw.Arms[i].Expression); }
                    break;
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } co:
                    stack.Push(co.Right); stack.Push(co.Left); break;
                default: results.Add(current); break;
            }
        }

        return results;
    }

    // Only unwrap `(string)x` / `x as string` when `x` expands into SQL structure; otherwise keep the cast
    // so `+`-joined holes like `"SELECT * FROM " + (string)new BadString(1)` retain type `string`.
    private static bool CanExpand(ExpressionSyntax expression) => expression switch {
        InterpolatedStringExpressionSyntax or ConditionalExpressionSyntax or SwitchExpressionSyntax => true,
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression or (int)SyntaxKind.CoalesceExpression } => true,
        ParenthesizedExpressionSyntax inner => CanExpand(inner.Expression),
        PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } s => CanExpand(s.Operand),
        CastExpressionSyntax cast => CanExpand(cast.Expression),
        BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AsExpression } asExpr => CanExpand(asExpr.Left),
        _ => false,
    };

    private readonly struct Part(string? text, SyntaxNode? hole, ExpressionSyntax? expression, bool joined) {
        public string? Text { get; } = text;
        public SyntaxNode? Hole { get; } = hole;
        public ExpressionSyntax? Expression { get; } = expression;
        public bool Joined { get; } = joined;
    }

    private static List<List<Part>> ExpandParts(ExpressionSyntax text, SemanticModel model, int depth, CancellationToken cancellationToken) {
        var candidates = CollectTexts(text);
        var branches = new List<List<Part>>(candidates.Count);
        foreach (var candidate in candidates) {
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
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum when depth < MaxAddDepth: {
                    var leftBranches = ExpandParts(sum.Left, model, depth + 1, cancellationToken);
                    var rightBranches = ExpandParts(sum.Right, model, depth + 1, cancellationToken);
                    if (leftBranches.Count == 0 || rightBranches.Count == 0) {
                        break;
                    }

                    if ((long)leftBranches.Count * rightBranches.Count <= MaxProductBranches) {
                        foreach (var left in leftBranches) {
                            foreach (var right in rightBranches) {
                                branches.Add(CombineParts(left, right));
                            }
                        }
                    } else {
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

    private static (SyntaxNode Hole, ExpressionSyntax Expression)? FindInParts(
        List<Part> parts,
        SemanticModel model,
        DbSymbols symbols,
        SqlPosition desiredPosition,
        CancellationToken cancellationToken) {
        var lexer = new SqlLexer();
        for (var i = 0; i < parts.Count; i++) {
            if (parts[i] is not { Hole: { } hole, Expression: { } expression }) {
                if (parts[i].Text is { } literal) {
                    lexer.Advance(literal);
                }

                continue;
            }

            // Lex constant string holes as their SQL text so quotes/clauses stay accurate for later holes.
            var unwrapped = UnwrapSyntax(expression);
            var constant = model.GetConstantValue(unwrapped, cancellationToken);
            if (constant.HasValue) {
                if (constant.Value is string constantText) {
                    lexer.Advance(constantText);
                } else {
                    lexer.AdvancePlaceholder();
                }

                continue;
            }

            var operation = model.GetOperation(unwrapped, cancellationToken);
            var type = operation?.Type ?? model.GetTypeInfo(unwrapped, cancellationToken).Type;
            var insideString = lexer.IsInsideStringLiteral;
            var isValue = lexer.IsValuePosition(i + 1 < parts.Count ? parts[i + 1].Text ?? "" : "");
            var hasSqlBefore = lexer.HasSqlText;
            lexer.AdvancePlaceholder();

            if (!IsStringLikeType(type, symbols)) {
                continue;
            }

            if (operation is not null &&
                IsFixedText(operation, new Scope(model, symbols, model.GetEnclosingSymbol(unwrapped.SpanStart, cancellationToken)?.ContainingType, null, !insideString, cancellationToken), 0)) {
                continue;
            }

            if (isValue) {
                if (desiredPosition == SqlPosition.Value) {
                    return (hole, expression);
                }
            } else if ((!parts[i].Joined || hasSqlBefore) && desiredPosition == SqlPosition.Other) {
                return (hole, expression);
            }
        }

        return null;
    }

    private static ExpressionSyntax UnwrapSyntax(ExpressionSyntax expression) {
        while (true) {
            if (expression is ParenthesizedExpressionSyntax p) { expression = p.Expression; }
            else if (expression is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } s) { expression = s.Operand; }
            else { return expression; }
        }
    }

    private static bool IsStringLikeType(ITypeSymbol? type, DbSymbols symbols) {
        if (type is null) {
            return false;
        }

        if (type.SpecialType is SpecialType.System_String or SpecialType.System_Object or SpecialType.System_Char ||
            type.TypeKind == TypeKind.Dynamic) {
            return true;
        }

        if (type is INamedTypeSymbol named) {
            if (symbols.StringBuilder is not null && SymbolEqualityComparer.Default.Equals(named, symbols.StringBuilder)) {
                return true;
            }

            if (named.TypeArguments.Length == 1 && named.TypeArguments[0].SpecialType == SpecialType.System_Char) {
                var def = named.OriginalDefinition;
                return def.SpecialType == SpecialType.System_Nullable_T ||
                       (symbols.ReadOnlySpanOfT is not null && SymbolEqualityComparer.Default.Equals(def, symbols.ReadOnlySpanOfT)) ||
                       (symbols.SpanOfT is not null && SymbolEqualityComparer.Default.Equals(def, symbols.SpanOfT));
            }
        }

        return false;
    }

    private enum SqlInside { Sql, Quoted, EscapeSingleQuote, Bracket, DollarQuote, LineComment, BlockComment }
    private enum ParenKind { Other, ValueList, Subquery }

    /// <summary>
    /// Incremental O(L) SQL lexer across parts of a CommandText expression. Strips comments into <c>_clean</c>
    /// (resetting on unquoted/uncommented `;`) and tracks quotes, value lists, subqueries, and `BETWEEN ... AND`
    /// in a single forward pass with zero per-hole re-lexing or substring allocations.
    /// </summary>
    private sealed class SqlLexer {
        private readonly StringBuilder _clean = new();
        private readonly Stack<ParenKind> _parens = new();
        private string _dollarTag = "";
        private char _quoteChar;
        private int _blockCommentDepth;
        private int _betweenDepth = -1;
        private int _wordStart = -1;
        private bool _afterValueList;
        private bool _parenJustOpened;
        private bool _afterBetweenAnd;
        private bool _escapeNext;

        public SqlInside Inside { get; private set; } = SqlInside.Sql;
        public bool IsInsideStringLiteral =>
            Inside is SqlInside.EscapeSingleQuote or SqlInside.DollarQuote ||
            (Inside == SqlInside.Quoted && _quoteChar == '\'');
        public bool HasSqlText { get; private set; }

        public void AdvancePlaceholder() {
            FlushWord();
            _escapeNext = false;
            if (Inside == SqlInside.Sql) {
                _clean.Append('?');
                _afterValueList = false;
                _parenJustOpened = false;
                _afterBetweenAnd = false;
            }
        }

        public void Advance(string sql) {
            for (var i = 0; i < sql.Length; i++) {
                var c = sql[i];
                var next = i + 1 < sql.Length ? sql[i + 1] : '\0';

                if (Inside != SqlInside.Sql) {
                    AdvanceNonSql(sql, ref i, c, next);
                    continue;
                }

                if (c == '-' && next == '-') { FlushWord(); Inside = SqlInside.LineComment; i++; continue; }
                if (c == '/' && next == '*') { FlushWord(); Inside = SqlInside.BlockComment; _blockCommentDepth = 1; i++; continue; }

                if (!char.IsWhiteSpace(c)) {
                    HasSqlText = true;
                }

                if (IsWordChar(c)) {
                    if ((c == 'E' || c == 'e') && next == '\'' && _wordStart < 0) {
                        _clean.Append(c).Append(next);
                        i++;
                        EnterQuote(SqlInside.EscapeSingleQuote);
                        continue;
                    }

                    if (_wordStart < 0) {
                        _wordStart = _clean.Length;
                    }

                    _clean.Append(c);
                    _afterValueList = false;
                    _afterBetweenAnd = false;
                    continue;
                }

                FlushWord();

                if (c == ';') {
                    _clean.Clear();
                    _parens.Clear();
                    _betweenDepth = -1;
                    _afterValueList = false;
                    _parenJustOpened = false;
                    _afterBetweenAnd = false;
                } else if (c is '\'' or '"' or '`') {
                    _clean.Append(c);
                    _quoteChar = c;
                    EnterQuote(SqlInside.Quoted);
                } else if (c == '[') {
                    _clean.Append(c);
                    EnterQuote(SqlInside.Bracket);
                } else if (c == '$' && TryMatchDollarTag(sql, i, out var tag)) {
                    _clean.Append(tag);
                    i += tag.Length - 1;
                    _dollarTag = tag;
                    EnterQuote(SqlInside.DollarQuote);
                } else if (c == '(') {
                    var inList = EndsWithWord(_clean, "VALUES") ||
                                 EndsWithWord(_clean, "IN") ||
                                 (_afterValueList && EndsWithTrimmedChar(_clean, ',')) ||
                                 (_parens.Count > 0 && _parens.Peek() == ParenKind.ValueList);
                    _parens.Push(inList ? ParenKind.ValueList : ParenKind.Other);
                    _afterValueList = false;
                    _parenJustOpened = true;
                    _afterBetweenAnd = false;
                    _clean.Append(c);
                } else if (c == ')') {
                    _afterValueList = _parens.Count > 0 && _parens.Pop() == ParenKind.ValueList;
                    if (_betweenDepth > _parens.Count) {
                        _betweenDepth = -1;
                    }

                    _parenJustOpened = false;
                    _afterBetweenAnd = false;
                    _clean.Append(c);
                } else {
                    _clean.Append(c);
                    if (c == ',' && _parens.Count == _betweenDepth) {
                        _betweenDepth = -1;
                    }

                    if (c != ',' && !char.IsWhiteSpace(c)) {
                        _afterValueList = false;
                        _parenJustOpened = false;
                        _afterBetweenAnd = false;
                    }
                }
            }
        }

        private void AdvanceNonSql(string sql, ref int i, char c, char next) {
            switch (Inside) {
                case SqlInside.Quoted:
                    _clean.Append(c);
                    if (c == _quoteChar) { Inside = SqlInside.Sql; }
                    break;
                case SqlInside.EscapeSingleQuote:
                    _clean.Append(c);
                    if (_escapeNext) { _escapeNext = false; }
                    else if (c == '\\') { _escapeNext = true; }
                    else if (c == '\'') {
                        if (next == '\'') { _clean.Append(next); i++; }
                        else { Inside = SqlInside.Sql; }
                    }
                    break;
                case SqlInside.Bracket:
                    _clean.Append(c);
                    if (c == ']') {
                        if (next == ']') { _clean.Append(next); i++; }
                        else { Inside = SqlInside.Sql; }
                    }
                    break;
                case SqlInside.DollarQuote:
                    if (c == '$' && MatchesAt(sql, i, _dollarTag)) {
                        _clean.Append(_dollarTag);
                        i += _dollarTag.Length - 1;
                        Inside = SqlInside.Sql;
                    } else {
                        _clean.Append(c);
                    }
                    break;
                case SqlInside.LineComment:
                    if (c is '\n' or '\r') { Inside = SqlInside.Sql; _clean.Append(' '); }
                    break;
                case SqlInside.BlockComment:
                    if (c == '/' && next == '*') { _blockCommentDepth++; i++; }
                    else if (c == '*' && next == '/') {
                        i++;
                        if (--_blockCommentDepth == 0) { Inside = SqlInside.Sql; _clean.Append(' '); }
                    }
                    break;
            }
        }

        private void EnterQuote(SqlInside kind) {
            Inside = kind;
            _escapeNext = false;
            _afterValueList = false;
            _parenJustOpened = false;
            _afterBetweenAnd = false;
        }

        private void FlushWord() {
            if (_wordStart < 0) {
                return;
            }

            var start = _wordStart;
            var end = _clean.Length;
            _wordStart = -1;

            if (_parenJustOpened) {
                _parenJustOpened = false;
                if (_parens.Count > 0 && _parens.Peek() == ParenKind.ValueList &&
                    (EqualsWord(_clean, start, end, "SELECT") || EqualsWord(_clean, start, end, "WITH"))) {
                    _parens.Pop();
                    _parens.Push(ParenKind.Subquery);
                }
            }

            if (EqualsWord(_clean, start, end, "BETWEEN")) {
                _betweenDepth = _parens.Count;
                _afterBetweenAnd = false;
            } else if (_parens.Count == _betweenDepth) {
                if (EqualsWord(_clean, start, end, "AND")) {
                    _afterBetweenAnd = true;
                    _betweenDepth = -1;
                } else if (EqualsWord(_clean, start, end, "OR") || EqualsWord(_clean, start, end, "WHERE")) {
                    _betweenDepth = -1;
                }
            }
        }

        public bool IsValuePosition(string after) {
            FlushWord();
            if (IsInsideStringLiteral) {
                return true;
            }

            if (Inside != SqlInside.Sql || after.StartsWith(".", StringComparison.Ordinal)) {
                return false;
            }

            var end = TrimmedEnd(_clean);
            if (end == 0) {
                return false;
            }

            var last = _clean[end - 1];
            if ((last == '=' || EndsWithWord(_clean, end, "TO")) && s_setStatement.IsMatch(_clean.ToString())) {
                return false;
            }

            return last is '=' or '<' or '>' ||
                   _afterBetweenAnd ||
                   (_parens.Count > 0 && _parens.Peek() == ParenKind.ValueList && last is '(' or ',') ||
                   s_valueKeyword.IsMatch(_clean.ToString(0, end));
        }

        private static bool TryMatchDollarTag(string sql, int start, out string tag) {
            var i = start + 1;
            if (i < sql.Length && sql[i] == '$') {
                tag = "$$";
                return true;
            }

            if (i < sql.Length && (char.IsLetter(sql[i]) || sql[i] == '_')) {
                while (i < sql.Length && IsWordChar(sql[i])) {
                    i++;
                }

                if (i < sql.Length && sql[i] == '$') {
                    tag = sql.Substring(start, i - start + 1);
                    return true;
                }
            }

            tag = "";
            return false;
        }

        private static bool MatchesAt(string sql, int index, string value) =>
            index + value.Length <= sql.Length && string.CompareOrdinal(sql, index, value, 0, value.Length) == 0;

        private static int TrimmedEnd(StringBuilder sb) {
            var end = sb.Length;
            while (end > 0 && char.IsWhiteSpace(sb[end - 1])) { end--; }
            return end;
        }

        private static bool EndsWithTrimmedChar(StringBuilder sb, char expected) {
            var end = TrimmedEnd(sb);
            return end > 0 && sb[end - 1] == expected;
        }

        private static bool EndsWithWord(StringBuilder sb, string word) => EndsWithWord(sb, TrimmedEnd(sb), word);

        private static bool EndsWithWord(StringBuilder sb, int end, string word) =>
            end >= word.Length &&
            (end == word.Length || !IsWordChar(sb[end - word.Length - 1])) &&
            EqualsWord(sb, end - word.Length, end, word);

        private static bool EqualsWord(StringBuilder sb, int start, int end, string word) {
            if (end - start != word.Length) { return false; }
            for (var i = 0; i < word.Length; i++) {
                if (char.ToUpperInvariant(sb[start + i]) != word[i]) { return false; }
            }
            return true;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    private readonly struct Scope(
        SemanticModel model,
        DbSymbols symbols,
        INamedTypeSymbol? type,
        IMethodSymbol? helper,
        bool quoting,
        CancellationToken cancellationToken) {
        public SemanticModel Model { get; } = model;
        public DbSymbols Symbols { get; } = symbols;
        public INamedTypeSymbol? Type { get; } = type;
        public IMethodSymbol? Helper { get; } = helper;
        public bool Quoting { get; } = quoting;
        public CancellationToken CancellationToken { get; } = cancellationToken;
    }

    private static bool IsFixedText(IOperation operation, Scope scope, int depth) {
        switch (operation) {
            case { ConstantValue.HasValue: true }:
            case IThrowOperation:
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: true } }:
                return true;
            case IConversionOperation { Conversion.IsUserDefined: false } conversion:
                return IsFixedText(conversion.Operand, scope, depth);
            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } concatenation:
                return IsFixedText(concatenation.LeftOperand, scope, depth) && IsFixedText(concatenation.RightOperand, scope, depth);
            case ICoalesceOperation coalesce:
                return IsFixedText(coalesce.Value, scope, depth) && IsFixedText(coalesce.WhenNull, scope, depth);
            case IInterpolatedStringOperation interpolated:
                foreach (var part in interpolated.Parts) {
                    if (part is IInterpolationOperation hole && !IsFixedText(hole.Expression, scope, depth)) { return false; }
                }
                return true;
            case IConditionalOperation conditional:
                return conditional.WhenFalse is not null && IsFixedText(conditional.WhenTrue, scope, depth) && IsFixedText(conditional.WhenFalse, scope, depth);
            case ISwitchExpressionOperation choice:
                foreach (var arm in choice.Arms) {
                    if (!IsFixedText(arm.Value, scope, depth)) { return false; }
                }
                return true;
            case IParameterReferenceOperation parameter:
                return scope.Helper is not null && SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, scope.Helper);
        }

        if (scope.Helper is not null || depth >= MaxDepth) {
            return false;
        }

        return operation switch {
            IFieldReferenceOperation { Field.IsStatic: true } or IPropertyReferenceOperation { Property.IsStatic: true } => true,
            IInvocationOperation invocation => (scope.Quoting && IsSanitizer(invocation.TargetMethod, scope.Symbols)) ||
                                               IsFixedJoin(invocation, scope, depth) ||
                                               IsFixedHelperCall(invocation, scope, depth),
            ILocalReferenceOperation local => IsFixedLocal(local.Local, scope, depth),
            _ => false,
        };
    }

    private static bool IsSanitizer(IMethodSymbol method, DbSymbols symbols) {
        if (!method.Name.StartsWith("Quote", StringComparison.Ordinal) && !method.Name.StartsWith("Escape", StringComparison.Ordinal)) {
            return false;
        }

        var root = method.ContainingNamespace;
        while (root is { ContainingNamespace.IsGlobalNamespace: false }) {
            root = root.ContainingNamespace;
        }

        return root?.Name != "System" ||
               (symbols.DbCommandBuilder is not null && SyntaxFacts.InheritsFrom(method.ContainingType, symbols.DbCommandBuilder));
    }

    private static bool IsFixedJoin(IInvocationOperation invocation, Scope scope, int depth) {
        if (invocation.TargetMethod is not { Name: "Join" or "Concat", ContainingType.SpecialType: SpecialType.System_String }) {
            return false;
        }

        foreach (var argument in invocation.Arguments) {
            var unwrapped = argument.Value;
            while (unwrapped is IConversionOperation { Conversion.IsUserDefined: false } c) { unwrapped = c.Operand; }
            var fixedArg = unwrapped switch {
                IArrayCreationOperation { Initializer: { } elements } => AllFixed(elements.ElementValues, scope, depth + 1, forbidSpread: false),
                ICollectionExpressionOperation collection => AllFixed(collection.Elements, scope, depth + 1, forbidSpread: true),
                var value => IsFixedText(value, scope, depth + 1),
            };
            if (!fixedArg) { return false; }
        }

        return true;
    }

    private static bool AllFixed(ImmutableArray<IOperation> items, Scope scope, int depth, bool forbidSpread) {
        foreach (var item in items) {
            if ((forbidSpread && item is ISpreadOperation) || !IsFixedText(item, scope, depth)) { return false; }
        }
        return true;
    }

    private static bool IsFixedHelperCall(IInvocationOperation invocation, Scope scope, int depth) {
        var helper = invocation.TargetMethod;
        foreach (var argument in invocation.Arguments) {
            if (!argument.Value.ConstantValue.HasValue) { return false; }
        }

        if (helper.DeclaringSyntaxReferences.Length != 1 ||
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
               IsFixedText(operation, new Scope(scope.Model, scope.Symbols, scope.Type, helper, scope.Quoting, scope.CancellationToken), depth + 1);
    }

    private static ExpressionSyntax? ReturnedExpression(ArrowExpressionClauseSyntax? arrow, BlockSyntax? body) =>
        arrow?.Expression ?? (body is { Statements.Count: 1 } && body.Statements[0] is ReturnStatementSyntax { Expression: { } value } ? value : null);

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
        SyntaxNode? body = null;
        for (var current = declarator.Parent; current is not null; current = current.Parent) {
            if (current is (MemberDeclarationSyntax and not GlobalStatementSyntax) or CompilationUnitSyntax) {
                body = current;
                break;
            }
        }

        if (body is null) { return true; }

        foreach (var node in body.DescendantNodes()) {
            if (node is IdentifierNameSyntax name &&
                name.Identifier.ValueText == local.Name &&
                IsWrite(name) &&
                SymbolEqualityComparer.Default.Equals(scope.Model.GetSymbolInfo(name, scope.CancellationToken).Symbol, local)) {
                return true;
            }
        }

        return false;
    }

    private static bool IsWrite(ExpressionSyntax target) {
        while (true) {
            if (target.Parent is ParenthesizedExpressionSyntax parenthesized) { target = parenthesized; }
            else if (target.Parent is ArgumentSyntax { Parent: TupleExpressionSyntax tuple } element && element.RefKindKeyword.IsKind(SyntaxKind.None)) { target = tuple; }
            else { break; }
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

    internal sealed class DbSymbols(
        INamedTypeSymbol? dbCommand,
        INamedTypeSymbol? iDbCommand,
        INamedTypeSymbol? dbCommandBuilder,
        INamedTypeSymbol? stringBuilder,
        INamedTypeSymbol? readOnlySpanOfT,
        INamedTypeSymbol? spanOfT) {
        public INamedTypeSymbol? DbCommandBuilder { get; } = dbCommandBuilder;
        public INamedTypeSymbol? StringBuilder { get; } = stringBuilder;
        public INamedTypeSymbol? ReadOnlySpanOfT { get; } = readOnlySpanOfT;
        public INamedTypeSymbol? SpanOfT { get; } = spanOfT;

        public static DbSymbols? TryCreate(Compilation compilation) {
            var dbCommand = compilation.GetTypeByMetadataName("System.Data.Common.DbCommand");
            var iDbCommand = compilation.GetTypeByMetadataName("System.Data.IDbCommand");
            if (dbCommand is null && iDbCommand is null) {
                return null;
            }

            return new DbSymbols(
                dbCommand,
                iDbCommand,
                compilation.GetTypeByMetadataName("System.Data.Common.DbCommandBuilder"),
                compilation.GetTypeByMetadataName("System.Text.StringBuilder"),
                compilation.GetTypeByMetadataName("System.ReadOnlySpan`1"),
                compilation.GetTypeByMetadataName("System.Span`1"));
        }

        public bool IsDbCommand(ITypeSymbol type) =>
            (dbCommand is not null && SyntaxFacts.InheritsFrom(type, dbCommand)) ||
            (iDbCommand is not null && SyntaxFacts.Implements(type, iDbCommand));
    }
}
