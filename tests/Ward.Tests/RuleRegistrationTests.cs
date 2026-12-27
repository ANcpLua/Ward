using Fprog;
using Ward.Cli.Core;

namespace Ward.Tests;

/// <summary>
/// The analyzer DLL holds exactly the catalog's rules, and each rule reports its plainest case. A rule
/// whose body was removed, or an analyzer added past the catalog, passed the build and `ward gen --check`
/// until 0.1.0 (the 2026-12-11 debunk).
/// </summary>
[TestClass]
public sealed class RuleRegistrationTests(TestContext testContext) {
    private const string AspNetCoreStubs = """
        namespace Microsoft.AspNetCore.Http { public static class Results { public static object BadRequest(object? error) => error!; } }
        namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { } }
        """;

    private static readonly Dictionary<string, string> s_truePositives = new(StringComparer.Ordinal) {
        ["WD1001"] = """
            using System;
            public static class Parser {
                public static int Parse(string text) { try { return int.Parse(text); } catch (Exception) { return 0; } }
            }
            """,
        ["WD1002"] = """
            using System;
            public static class Orders { public static void Submit(int lines) { if (lines == 0) throw new InvalidOperationException(); } }
            """,
        ["WD1003"] = """
            using System;
            public static class Orders { public static void Submit() => throw new NotImplementedException(); }
            """,
        ["WD1004"] = AspNetCoreStubs + """
            namespace App {
                using System;
                using Microsoft.AspNetCore.Http;
                public static class Endpoints {
                    public static object Create(string body) { try { return int.Parse(body); } catch (FormatException ex) { return Results.BadRequest(ex.Message); } }
                }
            }
            """,
        ["WD1101"] = """
            public readonly struct Result { public bool IsError => false; }
            public static class Store {
                public static Result Save() => default;
                public static void Run() { Save(); }
            }
            """,
        ["WD2001"] = """
            using System.Threading.Tasks;
            public sealed class Store { public async void Save() => await Task.Delay(1); }
            """,
        ["WD2002"] = """
            using System.Threading.Tasks;
            public static class Users { public static async Task<int> Count(Task<int> query) { await Task.Yield(); return query.Result; } }
            """,
        ["WD2003"] = """
            using System.IO;
            using System.Threading.Tasks;
            public static class Writer { public static async Task Write(string path) { using var stream = new FileStream(path, FileMode.Create); await stream.FlushAsync(); } }
            """,
        ["WD2004"] = AspNetCoreStubs + """
            namespace App {
                using System.Threading.Tasks;
                using Microsoft.AspNetCore.Mvc;
                public sealed class ReportsController : ControllerBase { public Task<int> Get() => Task.Run(() => 1); }
            }
            """,
        ["WD2005"] = """
            using System.Threading.Tasks;
            public abstract class Page { public abstract void OnAppearing(); }
            public sealed class HomePage : Page { public override async void OnAppearing() => await Task.Delay(1); }
            """,
        ["WD3001"] = """
            using System;
            public static class Clock { public static DateTime Stamp() => DateTime.UtcNow; }
            """,
        ["WD3002"] = """
            public sealed class Counter(int start) { public int Next() => ++start; }
            """,
        ["WD4001"] = """
            using System.Diagnostics.CodeAnalysis;
            public static class Signs { [ExcludeFromCodeCoverage] public static int Sign(int value) { if (value > 0) { return 1; } return 0; } }
            """,
        ["WD4002"] = """
            public static class Streams {
            #pragma warning disable CA2000
                public static System.IO.Stream Open() => new System.IO.MemoryStream();
            #pragma warning restore CA2000
            }
            """,
        ["WD5001"] = """
            using System.Data.Common;
            public static class Sql { public static void Find(DbCommand command, string name) { command.CommandText = $"SELECT id FROM users WHERE name = '{name}'"; } }
            """,
        ["WD5002"] = """
            using System.Data.Common;
            public static class Sql { public static void Use(DbCommand command, string tenant) { command.CommandText = $"SET search_path = {tenant}"; } }
            """,
        ["WD6001"] = """
            using System.Collections.Immutable;
            public static class Lists { public static bool Same(ImmutableList<int> left, ImmutableList<int> right) => left == right; }
            """,
        ["WD6002"] = """
            using System.Collections.Immutable;
            public sealed record Order(string Id, ImmutableArray<string> Tags);
            """,
        ["WD7001"] = """
            public closed record Pet; public sealed record Cat : Pet; public sealed record Dog : Pet;
            public static class Pets { public static int Legs(Pet pet) => pet switch { Cat => 4, _ => 0 }; }
            """,
        ["WD7002"] = """
            public closed record Pet; public sealed record Cat : Pet; public sealed record Dog : Pet;
            public static class Pets { public static void Feed(Pet pet) { switch (pet) { case Cat: break; } } }
            """,
        ["WD7003"] = """
            public sealed record Cat; public sealed record Dog; public union Pet(Cat, Dog);
            public static class Pets { public static Pet None() => default; }
            """,
    };

    internal static IReadOnlyDictionary<string, string> TruePositives => s_truePositives;

    public static IEnumerable<object[]> RuleIds => Catalog.Rules.Select(static rule => new object[] { rule.Id });

    [TestMethod]
    public void TheAnalyzersSupportExactlyTheCatalogRulesAndTheProbe() {
        var supported = Compiler.Analyzers.SelectMany(static analyzer => analyzer.SupportedDiagnostics).Select(static descriptor => descriptor.Id).Order(StringComparer.Ordinal);
        var catalog = Catalog.Rules.Select(static rule => rule.Id).Append("WD0000").Order(StringComparer.Ordinal);

        Assert.AreEqual(string.Join(", ", catalog), string.Join(", ", supported));
    }

    [TestMethod]
    public void CatalogEntriesAreCompleteUniqueAndFollowDiagnosticConventions() {
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenOldIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rule in Catalog.Rules) {
            Assert.IsTrue(seenIds.Add(rule.Id), $"Duplicate rule ID '{rule.Id}'.");
            Assert.IsTrue(seenNames.Add(rule.Name), $"Duplicate rule Name '{rule.Name}'.");
            if (rule.OldId.Length > 0) {
                Assert.IsTrue(seenOldIds.Add(rule.OldId), $"Duplicate OldId '{rule.OldId}'.");
            }

            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Category), $"{rule.Id}: empty Category");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Title), $"{rule.Id}: empty Title");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Message), $"{rule.Id}: empty Message");
            Assert.IsFalse(rule.Message.EndsWith('.'), $"{rule.Id}: Message ends with period (RS1032)");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Catches), $"{rule.Id}: empty Catches");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Why), $"{rule.Id}: empty Why");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Bad), $"{rule.Id}: empty Bad");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Good), $"{rule.Id}: empty Good");
            var fixes = rule.Fix.AsImmutableArray();
            Assert.IsFalse(fixes.IsEmpty, $"{rule.Id}: empty Fix");
            Assert.IsFalse(string.IsNullOrWhiteSpace(rule.Silent), $"{rule.Id}: empty Silent");
            string[] fields = [rule.Category, rule.Title, rule.Message, rule.Catches, rule.Why, rule.Bad, rule.Good, rule.Silent];
            foreach (var field in fields) {
                Assert.DoesNotContain("TODO", field, $"{rule.Id}: unfinished TODO in catalog");
            }

            foreach (var step in fixes) {
                Assert.IsFalse(string.IsNullOrWhiteSpace(step), $"{rule.Id}: empty Fix step");
                Assert.DoesNotContain("TODO", step, $"{rule.Id}: unfinished TODO in Fix step");
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(RuleIds))]
    public void EachRuleHasOneAnalyzerNamedAfterIt(string id) {
        if (Catalog.Find(id) is not Some<Rule> found) {
            Assert.Fail($"{id} is missing from the catalog.");
            return;
        }

        var rule = found.Value;
        var analyzer = Assert.ContainsSingle(candidate => candidate.GetType().Name == $"{rule.Id}{rule.Name}Analyzer", Compiler.Analyzers);

        Assert.AreEqual(rule.Id, string.Join(", ", analyzer.SupportedDiagnostics.Select(static descriptor => descriptor.Id)));
    }

    [TestMethod]
    [DynamicData(nameof(RuleIds))]
    public async Task EachRuleReportsItsTruePositive(string id) {
        if (!s_truePositives.TryGetValue(id, out var source)) {
            Assert.Fail($"{id} has no true-positive case here; add one.");
            return;
        }

        var findings = await Compiler.FindingsAsync(source, testContext.CancellationToken);

        Assert.HasCount(1, findings.Only(id), string.Join('\n', findings));
    }
}
