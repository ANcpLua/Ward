using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Ward.Rules;
using Basic.Reference.Assemblies;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Shared;

/// <summary>
///     Boundary tests generated directly from <c>Shared/MemberTable.tsv</c> for every row whose precondition (or
///     hidden-unless condition) compares a number: checks derivation coverage, analyzer verdicts (<c>WD8302</c> /
///     <c>WD8102</c>), and .NET 11.0.100 runtime behaviour (inside returns, outside throws).
/// </summary>
[TestClass]
public sealed class MemberTableBoundaryTests(TestContext testContext)
{
    private static readonly CSharpParseOptions CSharp15 = new(LanguageVersion.CSharp15);

    [TestMethod]
    public void MemberTable_EveryNumericPreconditionRowDerivesPairs()
    {
        var gen = MemberTableBoundaryGenerator.Result;
        var allIds = gen.AllNumericEntries.Select(static e => e.Id).ToHashSet(StringComparer.Ordinal);
        var staleExclusions = MemberTableBoundaryGenerator.RuntimeSkippedOn64Bit
            .Concat(MemberTableBoundaryGenerator.AnalyzerPredefinedConversions)
            .Concat(MemberTableBoundaryGenerator.AnalyzerInsideOutsideFragment)
            .Where(id => !allIds.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        testContext.WriteLine($"Numeric entries: {gen.AllNumericEntries.Count}, generated pairs: {gen.Cases.Count}, unresolved/skipped: {gen.UnresolvedOrSkippedEntries.Count}");
        foreach (var (entry, reason) in gen.UnresolvedOrSkippedEntries)
            testContext.WriteLine($"  SKIP {entry.RuleId} {entry.Id} ({entry.ConditionText}): {reason}");

        Assert.IsEmpty(gen.UnresolvedOrSkippedEntries,
            string.Join(Environment.NewLine, gen.UnresolvedOrSkippedEntries.Select(static s => $"{s.Entry.Id}: {s.Reason}")));
        Assert.IsEmpty(staleExclusions, $"Stale boundary exclusion ids: {string.Join(", ", staleExclusions)}");
    }

    [TestMethod]
    public async Task MemberTable_AnalyzerVerdictsMatchNumericPreconditions()
    {
        var gen = MemberTableBoundaryGenerator.Result;
        var ct = testContext.CancellationToken;
        var tree = CSharpSyntaxTree.ParseText(gen.AnalyzerSource, CSharp15, "AnalyzerProbes.cs", cancellationToken: ct);
        var annotations = CSharpSyntaxTree.ParseText(WardFunctionalTestHost.AnnotationsSource, CSharp15, "Ward.Annotations.cs", cancellationToken: ct);
        var compilation = CSharpCompilation.Create(
            "MemberTableBoundaryAnalyzer",
            [tree, annotations],
            Net110.References.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));

        var compileErrors = compilation.GetDiagnostics(ct).Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (compileErrors.Length > 0)
        {
            testContext.WriteLine($"Analyzer compilation errors ({compileErrors.Length}):");
            foreach (var err in compileErrors.Take(40))
            {
                var line = err.Location.GetLineSpan().StartLinePosition.Line + 1;
                var text = tree.GetText(ct).Lines[line - 1].ToString().Trim();
                testContext.WriteLine($"  L{line}: {err.Id} {err.GetMessage(CultureInfo.InvariantCulture)}  |  {text}");
            }
        }

        Assert.IsEmpty(compileErrors, $"{compileErrors.Length} compile errors in generated AnalyzerProbes.cs");

        ImmutableArray<DiagnosticAnalyzer> analyzers = [new WD8302PartialMemberAnalyzer(), new WD8102HiddenInputAnalyzer()];
        var withAnalyzers = new CompilationWithAnalyzers(
            compilation,
            analyzers,
            new CompilationWithAnalyzersOptions(options: new AnalyzerOptions([]), onAnalyzerException: null, concurrentAnalysis: true, logAnalyzerExecutionTime: false));
        var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync(ct);

        // Map each probe member/type span to its diagnostics by rule id.
        var root = await tree.GetRootAsync(testContext.CancellationToken);
        var methods = new Dictionary<string, Microsoft.CodeAnalysis.Text.TextSpan>(StringComparer.Ordinal);
        foreach (var m in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            methods[m.Identifier.Text] = m.Span;
        foreach (var c in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            if (c.Identifier.Text.StartsWith("In_", StringComparison.Ordinal) || c.Identifier.Text.StartsWith("Out_", StringComparison.Ordinal))
                methods[c.Identifier.Text] = c.Span;
        var byMethod = new Dictionary<string, List<Diagnostic>>(StringComparer.Ordinal);
        foreach (var diag in diagnostics)
        {
            if (diag.Location.SourceTree != tree)
                continue;
            var pos = diag.Location.SourceSpan.Start;
            foreach (var (name, span) in methods)
            {
                if (span.Contains(pos))
                {
                    if (!byMethod.TryGetValue(name, out var list))
                        byMethod[name] = list = [];
                    list.Add(diag);
                    break;
                }
            }
        }

        var insideFailures = new List<string>();
        var outsideFailures = new List<string>();
        var checkedBoth = 0;
        var checkedOutsideOnly = 0;
        var skippedAnalyzer = 0;
        foreach (var c in gen.Cases)
        {
            if (c.AnalyzerSkipped)
            {
                skippedAnalyzer++;
                continue;
            }

            var inDiags = (byMethod.TryGetValue(c.InsideMethodName, out var il) ? il : [])
                .Where(d => d.Id == c.Entry.RuleId).ToArray();
            var outDiags = (byMethod.TryGetValue(c.OutsideMethodName, out var ol) ? ol : [])
                .Where(d => d.Id == c.Entry.RuleId).ToArray();

            var insideOutsideFragment = MemberTableBoundaryGenerator.AnalyzerInsideOutsideFragment.Contains(c.Entry.Id);
            if (insideOutsideFragment)
            {
                checkedOutsideOnly++;
                if (inDiags.Length == 0)
                    insideFailures.Add($"{c.Entry.RuleId} STALE EXCLUSION (inside now silent): {c.Entry.Id} | {c.Pair.Label}");
            }
            else
            {
                checkedBoth++;
                if (inDiags.Length > 0)
                    insideFailures.Add($"{c.Entry.RuleId} INSIDE REPORTED: {c.Entry.Id} | {c.Pair.Label} | pre={c.Entry.ConditionText} | msg={inDiags[0].GetMessage(CultureInfo.InvariantCulture)}");
            }

            if (outDiags.Length == 0)
                outsideFailures.Add($"{c.Entry.RuleId} OUTSIDE SILENT: {c.Entry.Id} | {c.Pair.Label} | pre={c.Entry.ConditionText}");
        }

        testContext.WriteLine(
            $"Analyzer checked {checkedBoth} full pairs + {checkedOutsideOnly} outside-only pairs ({skippedAnalyzer} predefined-conversion pairs skipped): " +
            $"{insideFailures.Count} inside-reported, {outsideFailures.Count} outside-silent");
        foreach (var f in insideFailures)
            testContext.WriteLine("  " + f);
        foreach (var f in outsideFailures)
            testContext.WriteLine("  " + f);

        Assert.IsEmpty(insideFailures, $"{insideFailures.Count} inside calls reported");
        Assert.IsEmpty(outsideFailures, $"{outsideFailures.Count} outside calls stayed silent");
    }

    [TestMethod]
    public void MemberTable_RuntimeMatchesNumericPreconditions()
    {
        var gen = MemberTableBoundaryGenerator.Result;
        var ct = testContext.CancellationToken;
        var tree = CSharpSyntaxTree.ParseText(gen.RuntimeSource, CSharp15, "RuntimeProbes.cs", cancellationToken: ct);
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var tpa = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => string.Equals(Path.GetDirectoryName(p), runtimeDir, StringComparison.OrdinalIgnoreCase))
            .Select(static p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();

        var compilation = CSharpCompilation.Create(
            "MemberTableBoundaryRuntime",
            [tree],
            tpa,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));

        using var peStream = new MemoryStream();
        var emit = compilation.Emit(peStream, cancellationToken: ct);
        if (!emit.Success)
        {
            var errs = emit.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error).ToArray();
            testContext.WriteLine($"Runtime compilation errors ({errs.Length}):");
            foreach (var err in errs.Take(40))
            {
                var line = err.Location.GetLineSpan().StartLinePosition.Line + 1;
                var text = tree.GetText(ct).Lines[line - 1].ToString().Trim();
                testContext.WriteLine($"  L{line}: {err.Id} {err.GetMessage(CultureInfo.InvariantCulture)}  |  {text}");
            }

            Assert.Fail($"{errs.Length} compile errors in generated RuntimeProbes.cs");
        }

        peStream.Position = 0;
        var alc = new AssemblyLoadContext("BoundaryRuntimeCheck", isCollectible: true);
        try
        {
            var asm = alc.LoadFromStream(peStream);
            var runner = asm.GetType("GeneratedBoundaryRuntime.RuntimeProbes")!.GetMethod("RunAll")!;
            var outcomes = ((int CaseIndex, string Side, bool Threw, string? ExceptionType, string? Message)[])runner.Invoke(null, null)!;

            var byIndex = gen.Cases.ToDictionary(static c => c.Index);
            var insideThrew = new List<string>();
            var outsideReturned = new List<string>();

            foreach (var (idx, side, threw, exType, msg) in outcomes)
            {
                var c = byIndex[idx];
                if (side == "inside" && threw)
                    insideThrew.Add($"INSIDE THREW ({exType}): {c.Entry.Id} | {c.Pair.Label} | pre={c.Entry.ConditionText} | {msg}");
                else if (side == "outside" && !threw)
                    outsideReturned.Add($"OUTSIDE RETURNED: {c.Entry.Id} | {c.Pair.Label} | pre={c.Entry.ConditionText}");
            }

            testContext.WriteLine($"Runtime checked {outcomes.Length / 2} pairs: {insideThrew.Count} inside-threw, {outsideReturned.Count} outside-returned");
            foreach (var f in insideThrew.Take(100))
                testContext.WriteLine("  " + f);
            foreach (var f in outsideReturned.Take(100))
                testContext.WriteLine("  " + f);

            Assert.IsEmpty(insideThrew, $"{insideThrew.Count} inside calls threw at runtime");
            Assert.IsEmpty(outsideReturned, $"{outsideReturned.Count} outside calls returned without throwing at runtime");
        }
        finally
        {
            alc.Unload();
        }
    }
}
