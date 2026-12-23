namespace Ward.Tests;

/// <summary>
///     WD2002 names what blocks a thread that async code runs on, and what it says to write has to compile there.
///     Until 2026-12-23 one case covered the rule; this list came from articles on thread pool starvation and on the
///     SynchronizationContext deadlock (meziantou.net, 2026-11-18 and 2026-11-19).
/// </summary>
[TestClass]
public sealed class BlockingWaitTests(TestContext testContext) {
    private static string Class(string members) => $$"""
        using System;
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;

        public sealed class C {
            private readonly object _gate = new();
            private static Task<int> LoadAsync(int id) => Task.FromResult(id);
            private static ValueTask<int> PeekAsync() => new(1);
            private static Task SaveAsync() => Task.CompletedTask;
            {{members}}
        }
        """;

    [TestMethod]
    [DataRow("async Task<int> M() { await SaveAsync(); return LoadAsync(1).Result; }", ".Result", "'await LoadAsync(1)'", DisplayName = "Result")]
    [DataRow("async Task M() { await SaveAsync(); SaveAsync().Wait(); }", ".Wait()", "'await SaveAsync()'", DisplayName = "Wait")]
    [DataRow("async Task<int> M() { await SaveAsync(); return LoadAsync(1).GetAwaiter().GetResult(); }", ".GetAwaiter().GetResult()", "'await LoadAsync(1)'", DisplayName = "GetResult")]
    [DataRow("async Task<int> M() { await SaveAsync(); return LoadAsync(1).ConfigureAwait(false).GetAwaiter().GetResult(); }", ".GetAwaiter().GetResult()", "'await LoadAsync(1).ConfigureAwait(false)'", DisplayName = "GetResult after ConfigureAwait")]
    [DataRow("async Task<int> M() { await SaveAsync(); return PeekAsync().ConfigureAwait(false).GetAwaiter().GetResult(); }", ".GetAwaiter().GetResult()", "'await PeekAsync().ConfigureAwait(false)'", DisplayName = "GetResult of a ValueTask after ConfigureAwait")]
    [DataRow("async Task<int> M() { await SaveAsync(); return (LoadAsync(1).GetAwaiter()).GetResult(); }", ".GetAwaiter().GetResult()", "'await LoadAsync(1)'", DisplayName = "GetResult of an awaiter in parentheses")]
    [DataRow("async Task M() { await SaveAsync(); Thread.Sleep(5); }", "Thread.Sleep", "'await Task.Delay(5)'", DisplayName = "Sleep")]
    [DataRow("async Task M(CancellationToken stop) { await SaveAsync(); Thread.Sleep(5); }", "Thread.Sleep", "'await Task.Delay(5, stop)'", DisplayName = "Sleep where a token is at hand")]
    [DataRow("async Task M(CancellationToken stop) { await SaveAsync(); SaveAsync().Wait(stop); }", ".Wait(stop)", "'await SaveAsync().WaitAsync(stop)'", DisplayName = "Wait with a token")]
    [DataRow("async Task M() { await SaveAsync(); SaveAsync().Wait(500, CancellationToken.None); }", ".Wait(500, CancellationToken.None)", "'await SaveAsync().WaitAsync(TimeSpan.FromMilliseconds(500), CancellationToken.None)', which throws a TimeoutException where the wait returned false", DisplayName = "Wait with milliseconds")]
    [DataRow("async Task M() { await SaveAsync(); SaveAsync().Wait(TimeSpan.FromSeconds(1)); }", ".Wait(TimeSpan.FromSeconds(1))", "'await SaveAsync().WaitAsync(TimeSpan.FromSeconds(1))', which throws a TimeoutException where the wait returned false", DisplayName = "Wait with a time")]
    [DataRow("async Task<bool> M() { await SaveAsync(); return SaveAsync().Wait(500); }", ".Wait(500)", "'await SaveAsync().WaitAsync(TimeSpan.FromMilliseconds(500))', and catch the TimeoutException it throws where the wait returned false", DisplayName = "Wait whose answer is used")]
    [DataRow("async Task M() { await SaveAsync(); Task.WaitAll(SaveAsync(), LoadAsync(1)); }", "Task.WaitAll", "'await Task.WhenAll(SaveAsync(), LoadAsync(1))'", DisplayName = "WaitAll")]
    [DataRow("async Task<int> M(Task[] all) { await SaveAsync(); Task.WaitAll(all); return 1; }", "Task.WaitAll", "'await Task.WhenAll(all)'", DisplayName = "WaitAll of an array")]
    [DataRow("async Task M(Task[] all) { await SaveAsync(); Task.WaitAll(all, 500); }", "Task.WaitAll", "'await Task.WhenAll(all).WaitAsync(TimeSpan.FromMilliseconds(500))', which throws a TimeoutException where the wait returned false", DisplayName = "WaitAll with a time")]
    [DataRow("async Task M() { await SaveAsync(); Task.WaitAny(SaveAsync(), LoadAsync(1)); }", "Task.WaitAny", "'await Task.WhenAny(SaveAsync(), LoadAsync(1))'", DisplayName = "WaitAny")]
    [DataRow("async Task<int> M(Task[] all) { await SaveAsync(); return Task.WaitAny(all); }", "Task.WaitAny", "'await Task.WhenAny(all)', which gives the task that came first and not its index", DisplayName = "WaitAny whose answer is used")]
    [DataRow("async Task M() { await SaveAsync(); lock (_gate) { SaveAsync().Wait(); } }", ".Wait()", "'await SaveAsync()' before the lock, since await does not compile in it", DisplayName = "in a lock")]
    [DataRow("async Task M() { try { await SaveAsync(); } catch (Exception) when (LoadAsync(1).Result > 0) { throw; } }", ".Result", "'await LoadAsync(1)' before the exception filter, since await does not compile in it", DisplayName = "in an exception filter")]
    [DataRow("async Task<int> M() { await SaveAsync(); return (from id in new[] { 1 } select LoadAsync(id).Result).Sum(); }", ".Result", "'await LoadAsync(id)' before the query, since await does not compile in it", DisplayName = "in a query")]
    [DataRow("async Task<int> M() { await SaveAsync(); return (from id in LoadAllAsync().Result select id).Sum(); } static Task<int[]> LoadAllAsync() => Task.FromResult(new[] { 1 });", ".Result", "'await LoadAllAsync()'", DisplayName = "what a query reads first")]
    [DataRow("async Task M() { await SaveAsync(); lock (_gate) { _ = new Func<Task<int>>(async () => { await SaveAsync(); return LoadAsync(1).Result; }); } }", ".Result", "'await LoadAsync(1)'", DisplayName = "in an async lambda that a lock holds")]
    [DataRow("Task<int> M() => Task.Run(() => LoadAsync(1).Result);", ".Result", "'await LoadAsync(1)' and make the lambda async", DisplayName = "in Task.Run")]
    [DataRow("Task M() => Task.Run(() => { Thread.Sleep(5); });", "Thread.Sleep", "'await Task.Delay(5)' and make the lambda async", DisplayName = "Sleep in Task.Run")]
    [DataRow("Task M() => Task.Run(() => { foreach (var id in new[] { 1, 2 }) { LoadAsync(id).Wait(); } });", ".Wait()", "'await LoadAsync(id)' and make the lambda async", DisplayName = "in the body of Task.Run")]
    public async Task WhatBlocks_IsReported_WithAdviceThatCompiles(string member, string shown, string advice) {
        var source = Class("public " + member);
        var finding = Assert.ContainsSingle((await Compiler.FindingsAsync(source, testContext.CancellationToken)).Only("WD2002"));
        var message = finding.GetMessage(CultureInfo.InvariantCulture);

        Assert.AreEqual($"'{shown}' blocks a thread inside async code; write {advice} (ward explain WD2002)", message);
        // An advice that asks for more than an edit in place says so with one of these words.
        var repaired = Fixes.Apply(source, finding);
        Assert.AreEqual(advice.Contains("does not compile") || advice.Contains(" catch ") || advice.Contains(" index"), repaired is null, "The advice was not tried.");
        if (repaired is not null) {
            Assert.AreEqual("", string.Join('\n', Compiler.Errors(Compiler.Compile(repaired))), $"{message}\n{repaired}");
            Assert.IsEmpty((await Compiler.FindingsAsync(repaired, testContext.CancellationToken)).Only("WD2002"), repaired);
        }
    }

    [TestMethod]
    [DataRow("int M() => LoadAsync(1).Result;", DisplayName = "a synchronous method")]
    [DataRow("Task M() => Task.Run(() => SaveAsync());", DisplayName = "Task.Run that waits for nothing")]
    [DataRow("Thread M() => new(() => LoadAsync(1).Wait());", DisplayName = "a thread of its own")]
    [DataRow("async Task<int> M(R r) { await SaveAsync(); return r.Result; } public sealed record R(int Result);", DisplayName = "a Result that is no task's")]
    [DataRow("async Task<int> M() { var load = LoadAsync(1); await load; return await load; }", DisplayName = "await")]
    public async Task WhatDoesNotBlockAsyncCode_IsNot(string member) =>
        Assert.IsEmpty((await Compiler.FindingsAsync(Class("public " + member), testContext.CancellationToken)).Only("WD2002"));
}
