using Microsoft.CodeAnalysis.CSharp;
using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>
/// Compiles and analyzes every rule's <see cref="Rule.Bad"/> and <see cref="Rule.Good"/> snippet directly from
/// <see cref="Catalog.Rules"/> so documented examples can never drift out of sync with the analyzers.
/// </summary>
[TestClass]
public sealed class CatalogExamplesTests(TestContext testContext) {
    private sealed record Harness(Func<string, string> WrapBad, Func<string, string> WrapGood, LanguageVersion LanguageVersion = LanguageVersion.Default);

    private const string WardCorePreamble = """
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Globalization;
        using System.Threading.Tasks;
        using Ward;
        namespace Ward {
            [System.AttributeUsage(System.AttributeTargets.Assembly | System.AttributeTargets.Class | System.AttributeTargets.Struct | System.AttributeTargets.Interface | System.AttributeTargets.Enum | System.AttributeTargets.Delegate)]
            public sealed class FunctionalCoreAttribute : System.Attribute { }
            [FunctionalCore] public readonly record struct Some<T>(T Value) where T : notnull;
            [FunctionalCore] public readonly record struct None;
            [FunctionalCore] public union Option<T>(Some<T>, None) where T : notnull;
            [FunctionalCore] public readonly record struct Ok<T>(T Value) where T : notnull;
            [FunctionalCore] public readonly record struct Error<TError>(TError Reason) where TError : notnull;
            [FunctionalCore] public union Result<T, TError>(Ok<T>, Error<TError>) where T : notnull where TError : notnull;
        }
        """;

    private static readonly IReadOnlyDictionary<string, Harness> s_harnesses = new Dictionary<string, Harness>(StringComparer.Ordinal) {
        ["WD1001"] = new(
            static bad => $$"""
                using System;
                public static class C {
                    public static DateOnly? Parse(string text) {
                        {{bad}}
                    }
                }
                """,
            static good => $$"""
                using System;
                public sealed record Error {
                    public static Error Validation(string key, string message) => new();
                    public static implicit operator Error(DateOnly value) => new();
                }
                public static class C {
                    public static Error Parse(string text) {
                        {{good}}
                    }
                }
                """),
        ["WD1002"] = Same(static snippet => $$"""
            using System;
            using System.Collections.Generic;
            public sealed record Order(int Id, List<int> Lines);
            public static class C {
                public static void Submit(Order order) {
                    {{snippet}}
                }
            }
            """),
        ["WD1003"] = Same(static snippet => $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            public sealed record OrderLine(decimal Price, int Quantity);
            public sealed class Order {
                public List<OrderLine> Lines { get; } = [];
                {{snippet}}
            }
            """),
        ["WD1004"] = Same(static snippet => $$"""
            using System;
            using System.Data.Common;
            using Microsoft.AspNetCore.Http;

            namespace Microsoft.AspNetCore.Http {
                public static class Results {
                    public static object Problem(string detail) => detail;
                }
            }

            public sealed class FakeLogger {
                public void LogError(Exception ex, string message, int id) { }
            }

            public static class C {
                public static object Save(FakeLogger logger, int id) {
                    try { return id; }
                    {{snippet}}
                }
            }
            """),
        ["WD1101"] = Same(static snippet => $$"""
            using System;
            public readonly struct Success;
            public sealed class ErrorList { public object ToProblem() => this; }
            public readonly struct ErrorOr<T> {
                public TResult Match<TResult>(Func<T, TResult> onValue, Func<ErrorList, TResult> onError) => onValue(default!);
            }
            public sealed class OrderService { public ErrorOr<Success> Cancel(int id) => default; }
            public static class Results { public static object NoContent() => new(); }
            public static class C {
                public static object Handle(OrderService orders, int orderId) {
                    {{snippet}}
                }
            }
            """),
        ["WD2001"] = Same(static snippet => $$"""
            using System.Threading.Tasks;
            public sealed class Store { public Task WriteAsync(string d) => Task.CompletedTask; }
            public sealed class Service(Store store, string data) {
                {{snippet}}
            }
            """),
        ["WD2002"] = Same(static snippet => $$"""
            using System.Threading;
            using System.Threading.Tasks;
            public sealed class UserClient { public Task<string> GetUserAsync(int id) => Task.FromResult(""); }
            public static class C {
                public static async Task<string> RunAsync(UserClient client, int id, CancellationToken cancellationToken) {
                    await Task.Yield();
                    {{snippet}}
                    return user;
                }
            }
            """),
        ["WD2003"] = Same(static snippet => $$"""
            using System;
            using System.Threading.Tasks;
            public sealed class NpgsqlConnection(string cs) : IAsyncDisposable, IDisposable {
                public ValueTask DisposeAsync() => ValueTask.CompletedTask;
                public void Dispose() { }
            }
            public static class C {
                public static async Task QueryAsync(string connectionString) {
                    {{snippet}}
                    await Task.Yield();
                }
            }
            """),
        ["WD2004"] = Same(static snippet => $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;

            namespace Microsoft.AspNetCore.Mvc {
                public interface IActionResult { }
                public sealed class HttpContext { public CancellationToken RequestAborted => default; }
                public abstract class ControllerBase {
                    public HttpContext HttpContext { get; } = new();
                    protected IActionResult Ok(object value) => new OkResult();
                    private sealed class OkResult : IActionResult { }
                }
            }

            public sealed class Repository {
                public string Load() => "";
                public Task<string> LoadAsync(CancellationToken ct) => Task.FromResult("");
            }

            public sealed class OrdersController(Repository repository) : ControllerBase {
                {{snippet}}
            }
            """),
        ["WD2005"] = Same(static snippet => $$"""
            using System;
            using System.Threading.Tasks;
            public interface ICommand { void Execute(object? parameter); }
            public sealed class Store { public Task SaveAsync() => Task.CompletedTask; }
            public sealed class FakeLogger { public void LogError(Exception ex, string msg) { } }
            public sealed class SaveCommand(Store store, FakeLogger logger) : ICommand {
                {{snippet}}
            }
            """),
        ["WD3001"] = Same(static snippet => $$"""
            using System;
            public sealed record Token(DateTimeOffset ExpiresAt);
            public static class C {
                public static bool IsExpired(Token token, TimeProvider timeProvider) {
                    {{snippet}}
                    return expired;
                }
            }
            """),
        ["WD3002"] = Same(static snippet => snippet),
        ["WD4001"] = Same(static snippet => $$"""
            using System.Diagnostics.CodeAnalysis;
            public sealed record Order(decimal Total);
            public static class App {
                private static int Run(string[] args) => args.Length;
                {{snippet}}
            }
            """),
        ["WD4002"] = Same(static snippet => $$"""
            {{snippet}}
            public static class C { }
            """),
        ["WD5001"] = Same(static snippet => $$"""
            using System.Data;
            public sealed class ParamCollection { public void AddWithValue(string name, object value) { } }
            public interface IAppCommand : IDbCommand { new ParamCollection Parameters { get; } }
            public static class C {
                public static void Query(IAppCommand command, string name) {
                    {{snippet}}
                }
            }
            """),
        ["WD5002"] = Same(static snippet => $$"""
            using System.Data;
            public static class C {
                private static string QuoteIdentifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
                public static void SetTenant(IDbCommand command, string tenant) {
                    {{snippet}}
                }
            }
            """),
        ["WD6001"] = Same(static snippet => $$"""
            using System.Collections.Immutable;
            using System.Linq;
            public static class C {
                public static void Compare() {
                    {{snippet}}
                }
            }
            """),
        ["WD6002"] = Same(static snippet => $$"""
            using System;
            using System.Collections.Immutable;
            {{snippet}}
            """),
        ["WD7001"] = new(
            static bad => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public sealed record Fish;
                public static class C {
                    {{bad}}
                }
                """,
            static good => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public sealed record Fish;
                public union Pet(Cat, Dog, Fish);
                public static class C {
                    {{good}}
                }
                """,
            LanguageVersion.Preview),
        ["WD7002"] = new(
            static bad => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public static class C {
                    private static void Fish() { }
                    private static void Meat() { }
                    {{bad}}
                }
                """,
            static good => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public union Pet(Cat, Dog);
                public static class C {
                    private static void Fish() { }
                    private static void Meat() { }
                    {{good}}
                }
                """,
            LanguageVersion.Preview),
        ["WD7003"] = new(
            static bad => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public static class C {
                    {{bad}}
                }
                """,
            static good => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public union Pet(Cat, Dog);
                public static class C {
                    {{good}}
                }
                """,
            LanguageVersion.Preview),
        ["WD7004"] = Same(static snippet => snippet, LanguageVersion.Preview),
        ["WD7005"] = new(
            static bad => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public static class C {
                    {{bad}}
                }
                """,
            static good => $$"""
                public sealed record Cat;
                public sealed record Dog;
                public union Pet(Cat, Dog);
                public static class C {
                    {{good}}
                }
                """,
            LanguageVersion.Preview),
        ["WD8101"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8102"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8103"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8104"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8105"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8106"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8107"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8201"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8202"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8203"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8301"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8302"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8303"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8304"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8401"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8405"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8601"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8701"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8801"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8802"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8803"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
        ["WD8901"] = Same(static snippet => WardCorePreamble + "\n" + snippet, LanguageVersion.Preview),
    };

    private static Harness Same(Func<string, string> wrap, LanguageVersion languageVersion = LanguageVersion.Default) =>
        new(wrap, wrap, languageVersion);

    [TestMethod]
    public void EveryCatalogRuleHasAnExampleHarness() {
        var catalogIds = Catalog.Rules.Select(static r => r.Id).OrderBy(static id => id, StringComparer.Ordinal).ToList();
        var harnessIds = s_harnesses.Keys.OrderBy(static id => id, StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(catalogIds, harnessIds, "CatalogExamplesTests must cover every rule in Catalog.Rules.");
    }

    public static IEnumerable<object[]> AllRuleIds() =>
        Catalog.Rules.Select(static r => new object[] { r.Id });

    [TestMethod]
    [DynamicData(nameof(AllRuleIds))]
    public async Task BadSnippetReportsRule_AndGoodSnippetIsSilent(string ruleId) {
        var rule = Catalog.Rules.Single(r => r.Id == ruleId);
        var harness = s_harnesses[ruleId];

        var badSource = harness.WrapBad(rule.Bad);
        var badFindings = (await Compiler.FindingsAsync(badSource, harness.LanguageVersion, testContext.CancellationToken)).Only(ruleId);
        Assert.IsNotEmpty(badFindings, $"{ruleId} Bad snippet did not trigger {ruleId}:\n{badSource}");

        var goodSource = harness.WrapGood(rule.Good);
        var goodFindings = (await Compiler.FindingsAsync(goodSource, harness.LanguageVersion, testContext.CancellationToken)).Only(ruleId);
        Assert.IsEmpty(goodFindings, $"{ruleId} Good snippet unexpectedly triggered {ruleId}:\n{string.Join('\n', goodFindings)}\nSource:\n{goodSource}");
    }
}
