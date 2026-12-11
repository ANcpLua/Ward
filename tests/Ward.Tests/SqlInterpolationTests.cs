namespace Ward.Tests;

/// <summary>
/// WD5001 reports a string hole in value position (a parameter goes there); WD5002 a hole anywhere else
/// (a name, a SET statement), where a parameter cannot stand. A hole fixed in code is neither's.
/// </summary>
[TestClass]
public sealed class SqlInterpolationTests(TestContext testContext) {
    private static string Command(string sql) => $$"""
        using System.Data.Common;

        public static class Sql {
            private static readonly string Table = "users";
            private const string Schema = "app";

            public static void Run(DbCommand command, string schema, string name, string ms, string table, string column, string sort, bool descending) {
                command.CommandText = $"{{sql}}";
            }

            private static string QuoteIdentifier(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";
        }
        """;

    // The debunk's case and its relatives: no parameter can stand there, and a tenant from input is still
    // an injection point (the review of 2026-12-11).
    [TestMethod]
    [DataRow("SET search_path = {schema}", "schema")]
    [DataRow("set search_path = '{schema}'", "schema")]
    [DataRow("SET LOCAL statement_timeout TO '{ms}'", "ms")]
    [DataRow("SET SESSION search_path = '{schema}'", "schema")]
    [DataRow("SELECT id FROM {table}", "table")]
    [DataRow("SELECT \\\"{column}\\\" FROM users", "column")]
    [DataRow("SELECT {table}.id FROM users", "table")]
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
    [DataRow("LocalFromInput")]
    public async Task TextAHelperOrLocalTakesFromInputIsReported(string name) {
        var findings = await Compiler.FindingsAsync(s_fromInput[name], testContext.CancellationToken);

        Assert.ContainsSingle(findings.Only("WD5002"));
    }

    // WD5002's fix steps produce these; each must leave the rules silent.
    [TestMethod]
    [DataRow("SET search_path = {Schema}")]
    [DataRow("SELECT id FROM {Table}")]
    [DataRow("SET search_path = {QuoteIdentifier(schema)}")]
    [DataRow("SELECT id FROM users ORDER BY {sort switch { \"date\" => \"created_at\", _ => \"name\" }}")]
    [DataRow("SELECT id FROM users ORDER BY name {(descending ? \"DESC\" : \"ASC\")}")]
    [DataRow("SELECT set_config('search_path', @schema, false)")]
    public async Task AHoleFixedInCodeIsNotReported(string sql) {
        var findings = await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken);

        Assert.IsEmpty(findings.Where(static finding => finding.Id is "WD5001" or "WD5002"));
    }
}
