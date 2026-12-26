namespace Ward.Tests;

/// <summary>
/// WD5001 reports a string hole in value position (a parameter goes there); WD5002 a hole anywhere else
/// (a name, a SET statement), where a parameter cannot stand. A hole fixed in code is neither's.
/// </summary>
[TestClass]
public sealed class SqlInterpolationTests(TestContext testContext) {
    private static string Command(string sql) => $$"""
        using System.Data.Common;
        using System.Text.RegularExpressions;

        public static class Sql {
            private static readonly string Table = "users";
            private static readonly string[] Columns = ["id", "name"];
            private const string Schema = "app";

            public static void Run(DbCommand command, string schema, string name, string ms, string table, string column, string sort, bool descending,
                                   string term, string file, string dir, string email, string lo, string hi) {
                command.CommandText = $"{{sql}}";
            }

            private static string QuoteIdentifier(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
            private static string StripQuotes(string name) => name.Trim('"');
        }
        """;

    // The debunk's case and its relatives: no parameter can stand there, and a tenant from input is still
    // an injection point (the review of 2026-12-11).
    [TestMethod]
    [DataRow("SET search_path = {schema}", "schema")]
    [DataRow("SELECT id FROM {table}", "table")]
    [DataRow("SELECT \\\"{column}\\\" FROM users", "column")]
    [DataRow("SELECT {table}.id FROM users", "table")]
    // A literal that closed before the hole, with an escaped quote inside, and an apostrophe in a comment.
    [DataRow("SELECT id FROM users WHERE note = 'it''s' ORDER BY {column}", "column")]
    [DataRow("-- the user's table\\nSELECT id FROM {table}", "table")]
    [DataRow("/* don't */ SELECT id FROM {table}", "table")]
    public async Task AHoleWhereAParameterCannotStandIsReportedAsAName(string sql, string hole) {
        var findings = await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD5001"));
        var finding = Assert.ContainsSingle(findings.Only("WD5002"));
        Assert.Contains($"'{hole}'", finding.GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    [DataRow("SELECT id FROM users WHERE name = '{name}'", "name")]
    [DataRow("UPDATE users SET name = '{name}' WHERE id = 1", "name")]
    [DataRow("SET @name = '{name}'", "name")]
    [DataRow("INSERT INTO users (name) VALUES ({name})", "name")]
    // Issue 1 (review of c35dd77, 2026-12-11): a hole inside an open single-quoted literal is a value
    // whatever text is next to it, and so is a hole later in a VALUES list or after BETWEEN … AND. Up
    // to 0.1.2 these were WD5002's, whose identifier quoting does not stop a `'` in the input.
    [DataRow("SELECT id FROM users WHERE name LIKE '%{term}%'", "term")]
    [DataRow("SELECT * FROM read_json('{file}.json')", "file")]
    [DataRow("SELECT * FROM read_csv('/data/{dir}')", "dir")]
    [DataRow("INSERT INTO users (name, email) VALUES ('{name}', {email})", "name")]
    [DataRow("INSERT INTO users (email) VALUES (1, {email})", "email")]
    [DataRow("INSERT INTO users (email) VALUES (1, 'a'), (2, {email})", "email")]
    [DataRow("SELECT id FROM users WHERE id IN ('a', {email})", "email")]
    [DataRow("SELECT id FROM users WHERE id BETWEEN '{lo}' AND {hi}", "lo")]
    [DataRow("SELECT id FROM users WHERE id BETWEEN 1 AND {hi}", "hi")]
    [DataRow("SELECT id FROM users WHERE name ILIKE {term}", "term")]
    // PostgreSQL's SET takes no parameter, but the literal is still a value: WD5001 says to pass it through
    // set_config, and the identifier quoting WD5002 suggests leaves a `'` free to end the literal.
    [DataRow("set search_path = '{schema}'", "schema")]
    [DataRow("SET LOCAL statement_timeout TO '{ms}'", "ms")]
    [DataRow("SET SESSION search_path = '{schema}'", "schema")]
    [DataRow("SET LOCAL statement_timeout TO '{QuoteIdentifier(ms)}'", "QuoteIdentifier(ms)")]
    [DataRow("SELECT id FROM users WHERE name = '{QuoteIdentifier(name)}'", "QuoteIdentifier(name)")]
    public async Task AHoleInValuePositionIsReportedAsAValue(string sql, string hole) {
        var findings = await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD5002"));
        var finding = Assert.ContainsSingle(findings.Only("WD5001"));
        Assert.Contains($"'{hole}'", finding.GetMessage(CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public async Task EachKindOfHoleInOneStatementIsReportedByItsRule() {
        var findings = await Compiler.FindingsAsync(Command("SET search_path = {schema}; SELECT id FROM users WHERE name = {name}"), testContext.CancellationToken);

        Assert.Contains("'schema'", Assert.ContainsSingle(findings.Only("WD5002")).GetMessage(CultureInfo.InvariantCulture));
        Assert.Contains("'name'", Assert.ContainsSingle(findings.Only("WD5001")).GetMessage(CultureInfo.InvariantCulture));
    }

    // The fuzz test of 2026-12-23: with parentheses around the string neither rule looked at it, and so with every
    // other way to put SQL together in the assignment itself.
    [TestMethod]
    [DataRow("($\"SELECT id FROM users WHERE name = '{name}'\")", "WD5001 name", DisplayName = "in parentheses")]
    [DataRow("$\"SELECT id FROM users \" + $\"WHERE name = '{name}'\"", "WD5001 name", DisplayName = "two strings, the hole in the second")]
    [DataRow("\"SELECT id FROM users WHERE name = '\" + name + \"'\"", "WD5001 name", DisplayName = "a value joined with +")]
    [DataRow("\"SELECT id FROM \" + $\"{table}\"", "WD5002 table", DisplayName = "a name after a joined string")]
    [DataRow("descending ? \"SELECT 1\" : $\"SELECT id FROM users WHERE name = '{name}'\"", "WD5001 name", DisplayName = "one of two results")]
    [DataRow("sort switch { \"a\" => \"SELECT 1\", _ => $\"SELECT id FROM {table}\" }", "WD5002 table", DisplayName = "one result of a switch")]
    [DataRow("table + \" LIMIT 1\"", "", DisplayName = "SQL built elsewhere with an end added")]
    [DataRow("\"SELECT id \" + \"FROM \" + Schema + \".users\"", "", DisplayName = "constants joined with +")]
    [DataRow("$\"SELECT id FROM users WHERE name = '{name\n    .Trim()}'\"", "WD5001 name .Trim()", DisplayName = "a hole of two lines is quoted in one")]
    public async Task SqlIsReadHoweverItIsPutTogether(string assigned, string expected) {
        var findings = await Compiler.FindingsAsync(Command("SQL").Replace("$\"SQL\"", assigned), testContext.CancellationToken);

        Assert.AreEqual(expected, string.Join('\n', findings.Where(static finding => finding.Id is "WD5001" or "WD5002")
            .Select(static finding => $"{finding.Id} {finding.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1]}")));
    }

    private static readonly Dictionary<string, string> s_inCode = new(StringComparer.Ordinal) {
        // nami's DuckDbStore.MetricObservations.cs:94 on 2026-12-11: a local function over a constant and
        // its parameter, called with literals only.
        ["NamiAt"] = """
            using System.Data.Common;

            public static class Store {
                private const string ProjectionKeys = "temp.main.metric_projection_keys";

                public static void Prune(DbCommand command, bool batch) {
                    string At(string table) => batch
                        ? $"EXISTS (SELECT 1 FROM {ProjectionKeys} k WHERE k.project_id = {table}.project_id " +
                          $"AND k.series_id = {table}.series_id AND k.time_unix_nano = {table}.time_unix_nano)"
                        : $"{table}.project_id = $1 AND {table}.series_id = $2 AND {table}.time_unix_nano = $3";

                    command.CommandText = $"SELECT * FROM metric_points WHERE {At("metric_points")}";
                    command.CommandText = $"DELETE FROM metric_observations o WHERE {At("o")} AND o.id = $4";
                }
            }
            """,
        ["PrivateStaticHelper"] = """
            using System.Data.Common;

            public static class Store {
                private static readonly string Schema = "app";
                private static string Present(string column) => $"{Schema}.{column} IS NOT NULL";

                public static void Run(DbCommand command) => command.CommandText = $"SELECT id FROM users WHERE {Present("name")}";
            }
            """,
        // nami's StoreScan.cs:46-51: quoted names held in a local first.
        ["NamiStoreScan"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string schema, string table, string column) {
                    var source = Quote(schema) + "." + Quote(table);
                    command.CommandText = $"SELECT {Quote(column)} FROM {source} WHERE {Quote(column)} IS NOT NULL";
                }

                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
    };

    private static readonly Dictionary<string, string> s_fromInput = new(StringComparer.Ordinal) {
        ["HelperWithInputArgument"] = """
            using System.Data.Common;

            public static class Store {
                private const string ProjectionKeys = "temp.main.metric_projection_keys";

                public static void Prune(DbCommand command, string table) {
                    string At(string name) => $"EXISTS (SELECT 1 FROM {ProjectionKeys} k WHERE k.project_id = {name}.project_id)";

                    command.CommandText = $"SELECT * FROM metric_points WHERE {At(table)}";
                }
            }
            """,
        ["HelperReadingAField"] = """
            using System.Data.Common;

            public sealed class Store(string filter) {
                private readonly string _filter = filter;
                private string Where(string column) => $"{column} = {_filter}";

                public void Run(DbCommand command) => command.CommandText = $"SELECT id FROM users WHERE {Where("name")}";
            }
            """,
        ["HelperReadingAMutableStatic"] = """
            using System.Data.Common;

            public static class Store {
                public static string Filter = "";
                private static string Where(string column) => $"{column} = {Filter}";

                public static void Run(DbCommand command) => command.CommandText = $"SELECT id FROM users WHERE {Where("name")}";
            }
            """,
        ["LocalWrittenAgain"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string table) {
                    var source = Quote(table);
                    source = table;
                    command.CommandText = $"SELECT id FROM {source}";
                }

                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
        ["LocalFromInput"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string schema, string table) {
                    var source = schema + "." + table;
                    command.CommandText = $"SELECT id FROM {source}";
                }
            }
            """,
        ["LocalAppendedTo"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string table) {
                    var source = Quote(table);
                    source += table;
                    command.CommandText = $"SELECT id FROM {source}";
                }

                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
        // Issue 1: a deconstruction and a write in another switch section went unseen up to 0.1.2.
        ["LocalDeconstructedInto"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string table) {
                    var source = Quote(table);
                    (source, _) = (table, 0);
                    command.CommandText = $"SELECT id FROM {source}";
                }

                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
        ["LocalWrittenInAnotherSwitchSection"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string table, int kind) {
                    switch (kind) {
                        case 0:
                            var source = Quote(table);
                            break;
                        default:
                            source = table;
                            command.CommandText = $"SELECT id FROM {source}";
                            break;
                    }
                }

                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
        ["LocalPassedAsOut"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string table) {
                    var source = Quote(table);
                    Read(table, out source);
                    command.CommandText = $"SELECT id FROM {source}";
                }

                private static void Read(string input, out string read) => read = input;
                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
        ["LocalPassedAsRef"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string table) {
                    var source = Quote(table);
                    Swap(ref source, ref table);
                    command.CommandText = $"SELECT id FROM {source}";
                }

                private static void Swap(ref string left, ref string right) => (left, right) = (right, left);
                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
        ["LocalIncremented"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command) {
                    var mark = 'a';
                    mark++;
                    command.CommandText = $"SELECT id FROM t{mark}";
                }
            }
            """,
        // Issue 1: identifier quoting held in a local is still no fix inside a single-quoted literal.
        ["QuotedLocalInALiteral"] = """
            using System.Data.Common;

            public static class Scan {
                public static void Run(DbCommand command, string name) {
                    var quoted = Quote(name);
                    command.CommandText = $"SELECT id FROM users WHERE name = '{quoted}'";
                }

                private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
            }
            """,
    };

    [TestMethod]
    [DataRow("NamiAt")]
    [DataRow("PrivateStaticHelper")]
    [DataRow("NamiStoreScan")]
    public async Task TextAHelperOrLocalFixesInCodeIsNotReported(string name) {
        var findings = await Compiler.FindingsAsync(s_inCode[name], testContext.CancellationToken);

        Assert.IsEmpty(findings.Where(static finding => finding.Id is "WD5001" or "WD5002"), string.Join('\n', findings));
    }

    [TestMethod]
    [DataRow("HelperWithInputArgument")]
    [DataRow("HelperReadingAField")]
    [DataRow("HelperReadingAMutableStatic")]
    [DataRow("LocalWrittenAgain")]
    [DataRow("LocalAppendedTo")]
    [DataRow("LocalDeconstructedInto")]
    [DataRow("LocalWrittenInAnotherSwitchSection")]
    [DataRow("LocalPassedAsOut")]
    [DataRow("LocalPassedAsRef")]
    [DataRow("LocalIncremented")]
    [DataRow("LocalFromInput")]
    [DataRow("QuotedLocalInALiteral")]
    public async Task TextAHelperOrLocalTakesFromInputIsReported(string name) {
        var findings = await Compiler.FindingsAsync(s_fromInput[name], testContext.CancellationToken);

        Assert.ContainsSingle(findings.Where(static finding => finding.Id is "WD5001" or "WD5002"), string.Join('\n', findings));
    }

    // Issue 1: only a method whose name starts with Quote or Escape quotes, and none from the System
    // namespaces except DbCommandBuilder's: StripQuotes and Regex.Escape leave a name from input as it was.
    [TestMethod]
    [DataRow("SELECT id FROM {StripQuotes(table)}", "StripQuotes(table)")]
    [DataRow("SELECT id FROM {Regex.Escape(table)}", "Regex.Escape(table)")]
    public async Task AMethodThatOnlyLooksLikeQuotingIsNoFix(string sql, string hole) {
        var findings = await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD5001"));
        Assert.Contains($"'{hole}'", Assert.ContainsSingle(findings.Only("WD5002")).GetMessage(CultureInfo.InvariantCulture));
    }

    // WD5002's fix steps produce these; each must leave the rules silent.
    [TestMethod]
    [DataRow("SET search_path = {Schema}")]
    [DataRow("SELECT id FROM {Table}")]
    [DataRow("SET search_path = {QuoteIdentifier(schema)}")]
    [DataRow("SELECT id FROM users ORDER BY {sort switch { \"date\" => \"created_at\", _ => \"name\" }}")]
    [DataRow("SELECT id FROM users ORDER BY name {(descending ? \"DESC\" : \"ASC\")}")]
    [DataRow("SELECT set_config('search_path', @schema, false)")]
    // Issue 1: a join over names fixed in code is fixed text, as each name is.
    [DataRow("SELECT {string.Join(\", \", Columns)} FROM users")]
    public async Task AHoleFixedInCodeIsNotReported(string sql) {
        var findings = await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken);

        Assert.IsEmpty(findings.Where(static finding => finding.Id is "WD5001" or "WD5002"));
    }

    [TestMethod]
    public async Task LexerEdgeCases_ConcatNames_ConstantOpenQuote_Comments_Functions_Subquery_AndModernCSharp() {
        const string source = """
            using System;
            using System.Data.Common;
            using System.Text;

            public readonly struct BadString(int n) {
                public static implicit operator string(BadString _) => Console.ReadLine() ?? "";
            }

            public static class SqlDeepAudit {
                private static readonly string? NullableTable = "users";
                private const string OpenWhere = "WHERE name = '";
                private static string QuoteIdentifier(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

                public static void ValueCases(DbCommand cmd, string name, string hi, ReadOnlySpan<char> span, StringBuilder sb, char? ch) {
                    // Constant hole opens a single-quoted literal before QuoteIdentifier -> must still report WD5001.
                    cmd.CommandText = $"SELECT * FROM t {OpenWhere}{QuoteIdentifier(name)}'";
                    // Quote-parity escapes/quotes/nested comments before single-quoted QuoteIdentifier -> WD5001.
                    cmd.CommandText = $"SELECT * FROM users WHERE note = E'it\\'s' AND name = '{QuoteIdentifier(name)}'";
                    cmd.CommandText = $"SELECT * FROM users WHERE note = E'it''s \\'x\\'' AND name = '{QuoteIdentifier(name)}'";
                    cmd.CommandText = $"SELECT $$it's$$ FROM users WHERE name = '{QuoteIdentifier(name)}'";
                    cmd.CommandText = $"SELECT $tag$don't$tag$ FROM users WHERE name = '{QuoteIdentifier(name)}'";
                    cmd.CommandText = $"SELECT * FROM `don't` WHERE name = '{QuoteIdentifier(name)}'";
                    cmd.CommandText = $"SELECT * FROM [don't] WHERE name = '{QuoteIdentifier(name)}'";
                    cmd.CommandText = $"/* /* nested */ don't */ SELECT * FROM users WHERE name = '{QuoteIdentifier(name)}'";
                    // Semicolon inside a comment must not turn UPDATE ... SET into a SET statement.
                    cmd.CommandText = $"UPDATE users -- reset;\nSET name = {name}";
                    // Nested function calls inside VALUES / IN and comments before `(` keep ValueList active.
                    cmd.CommandText = $"INSERT INTO t (a) VALUES (COALESCE(a, {name}))";
                    cmd.CommandText = $"SELECT * FROM t WHERE id IN (LOWER({name}))";
                    cmd.CommandText = $"SELECT * FROM t WHERE id IN /* c */ ({name})";
                    cmd.CommandText = $"INSERT INTO t (a, b) VALUES (1, 'a'), /* c */ (2, {name})";
                    // Multi-token and quoted BETWEEN bounds.
                    cmd.CommandText = $"SELECT * FROM t WHERE d BETWEEN DATE '2020-01-01' AND {hi}";
                    cmd.CommandText = $"SELECT * FROM t WHERE x BETWEEN (1 + 2) AND {hi}";
                    cmd.CommandText = $"SELECT * FROM t WHERE x BETWEEN E'it\\'s' AND {hi}";
                    cmd.CommandText = $"SELECT * FROM t WHERE x BETWEEN $$a, b$$ AND {hi}";
                    cmd.CommandText = $"SELECT * FROM t WHERE x BETWEEN \"AND\" AND {hi}";
                    // ??=, @CommandText, as string, ReadOnlySpan<char>, StringBuilder, char?, user-defined conversion.
                    cmd.CommandText ??= $"SELECT * FROM t WHERE name = '{name}'";
                    cmd.@CommandText = $"SELECT * FROM t WHERE name = '{name}'";
                    cmd.CommandText = $"SELECT * FROM t WHERE name = '{name}'" as string;
                    cmd.CommandText = $"SELECT * FROM t WHERE name = '{span}'";
                    cmd.CommandText = $"SELECT * FROM t WHERE name = '{sb}'";
                    cmd.CommandText = $"SELECT * FROM t WHERE c = '{ch}'";
                    cmd.CommandText = $"SELECT * FROM t WHERE name = '{(string)new BadString(1)}'";
                }

                public static void NameCases(DbCommand cmd, string table, string schema, string col) {
                    // `+` after SQL text reports WD5002 (unlike `table + " LIMIT 1"` which has no SQL before `table`).
                    cmd.CommandText = "SELECT * FROM " + table;
                    cmd.CommandText = "SELECT * FROM " + (string)new BadString(1);
                    cmd.CommandText = "SET search_path = " + schema;
                    cmd.CommandText = "SELECT " + col + " FROM users";
                    // Comments before SET, quoted SET identifiers, and multi-word PG SET stay WD5002.
                    cmd.CommandText = $"/* tenant */ SET search_path = {schema}";
                    cmd.CommandText = $"-- tenant\nSET search_path = {schema}";
                    cmd.CommandText = $"SET \"search_path\" = {schema}";
                    cmd.CommandText = $"SET TIME ZONE = {schema}";
                    // Subquery inside IN (...) is NOT a value list -> column name is WD5002.
                    cmd.CommandText = $"SELECT * FROM u WHERE id IN (SELECT a, {col} FROM t)";
                    // Boolean AND after a completed BETWEEN ... AND is not a BETWEEN upper bound.
                    cmd.CommandText = $"SELECT * FROM t WHERE a BETWEEN 1 AND 2 AND {col}";
                }

                public static void FixedCoalesce(DbCommand cmd) {
                    cmd.CommandText = $"SELECT id FROM {NullableTable ?? "users"}";
                }
            }
            """;

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        Assert.HasCount(25, findings.Only("WD5001"), string.Join('\n', findings.Only("WD5001")));
        Assert.HasCount(10, findings.Only("WD5002"), string.Join('\n', findings.Only("WD5002")));
    }
}
