namespace Ward.Tests;

/// <summary>WD5001: a string hole in value position, but not in a SET statement, which takes no parameter.</summary>
[TestClass]
public sealed class SqlInterpolationTests(TestContext testContext) {
    private static string Command(string sql) => $$"""
        using System.Data.Common;

        public static class Sql {
            public static void Run(DbCommand command, string schema, string name, string ms) {
                command.CommandText = $"{{sql}}";
            }
        }
        """;

    [TestMethod]
    [DataRow("SET search_path = {schema}")]
    [DataRow("set search_path = '{schema}'")]
    [DataRow("SET LOCAL statement_timeout TO '{ms}'")]
    [DataRow("SET SESSION search_path = '{schema}'")]
    public async Task AHoleInASetStatementIsNotReported(string sql) {
        var findings = await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken);

        Assert.IsEmpty(findings.Only("WD5001"));
    }

    [TestMethod]
    [DataRow("SELECT id FROM users WHERE name = '{name}'", "name")]
    [DataRow("UPDATE users SET name = '{name}' WHERE id = 1", "name")]
    [DataRow("SET search_path = {schema}; SELECT id FROM users WHERE name = {name}", "name")]
    [DataRow("SET @name = '{name}'", "name")]
    [DataRow("INSERT INTO users (name) VALUES ({name})", "name")]
    public async Task AHoleInValuePositionIsReported(string sql, string hole) {
        var findings = (await Compiler.FindingsAsync(Command(sql), testContext.CancellationToken)).Only("WD5001");

        Assert.HasCount(1, findings);
        Assert.Contains($"'{hole}'", findings[0].GetMessage(CultureInfo.InvariantCulture));
    }
}
