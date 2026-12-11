namespace Ward.Tests;

/// <summary>WD1002: a framework exception thrown without a message, unless its type says what happened.</summary>
[TestClass]
public sealed class ExceptionMessageTests(TestContext testContext) {
    private static string Throw(string type) => $$"""
        using System;

        public static class Thrower {
            public static void Fail() => throw new {{type}}();
        }
        """;

    [TestMethod]
    [DataRow("TimeoutException")]
    [DataRow("OperationCanceledException")]
    [DataRow("NotSupportedException")]
    public async Task ATypeThatSaysWhatHappenedIsNotReported(string type) {
        Assert.IsEmpty((await Compiler.FindingsAsync(Throw(type), testContext.CancellationToken)).Only("WD1002"));
    }

    [TestMethod]
    [DataRow("InvalidOperationException")]
    [DataRow("ArgumentException")]
    [DataRow("FormatException")]
    public async Task ATypeWhoseDefaultMessageSaysNothingIsReported(string type) {
        var findings = (await Compiler.FindingsAsync(Throw(type), testContext.CancellationToken)).Only("WD1002");

        Assert.HasCount(1, findings);
        Assert.Contains(type, findings[0].GetMessage(CultureInfo.InvariantCulture));
    }
}
