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
