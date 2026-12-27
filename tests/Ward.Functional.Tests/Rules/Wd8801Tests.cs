using System.Linq;
using System.Threading.Tasks;
using Ward.Rules;
using Ward.Functional.Tests.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8801Tests(TestContext testContext)
{
    private const string Config = """
                                  is_global = true
                                  ward_pure_apis = Trusted
                                  """;

    private const string AcquiredValues = """

                                          namespace Effects
                                          {
                                              public delegate int Read();

                                              public sealed class Cursor : System.IDisposable
                                              {
                                                  public int Slot;
                                                  public int Value { get; }
                                                  public event System.Action Changed = () => 0.ToString();
                                                  public void Dispose() => Changed();
                                                  public int Next() => 1;
                                                  public int this[int index] => index;
                                                  public System.Collections.Generic.List<int>.Enumerator GetEnumerator()
                                                      => new System.Collections.Generic.List<int> { 1 }.GetEnumerator();

                                                  public static int operator +(Cursor value, int offset) => offset;
                                                  public static implicit operator int(Cursor value) => value.Next();
                                                  public static explicit operator string(Cursor value) => "cursor";
                                              }
                                          }

                                          namespace Trusted
                                          {
                                              public static class Source
                                              {
                                                  public static Effects.Cursor Open() => new();
                                                  public static Effects.Read Reader() => () => 1;
                                                  public static Effects.Cursor Current { get; } = new();
                                                  public static int Make(Effects.Cursor cursor) => cursor.Next();
                                                  public static int Count(Effects.Cursor[] cursors) => cursors.Length;
                                                  public static T Infer<T>(T value) => value;
                                                  public static (Effects.Cursor, int) Row => (new(), 1);
                                                  public static View? State => new();
                                              }

                                              public sealed class View { public Effects.Cursor? Current => new(); }
                                          }
                                          """;

    [TestMethod]
    public Task WD8801_WrittenTypeNamesInSignaturesCreationTypeOfAndStaticAccess_Reports()
    {
        return VerifyAsync("""
                           using Reader = System.IO.StreamReader;

                           [Ward.FunctionalCore]
                           public sealed class Report() : System.IO.{|WD8801:StringReader|}("data")
                           {
                               private readonly {|WD8801:Reader|} _reader = new("file");
                               public {|WD8801:Reader|} Current => _reader;
                               public (int Length, System.IO.{|WD8801:FileInfo|} File) Entry
                                   => (1, new System.IO.{|WD8801:FileInfo|}("file"));
                               public System.Type Type => typeof(System.IO.{|WD8801:StreamReader|});
                               public string Read(object other) => (({|WD8801:Reader|})other).ReadToEnd();
                               public static string Load(string path) => System.IO.{|WD8801:File|}.ReadAllText(path);
                               public static string Tag => System.Environment.{|WD8801:SpecialFolder|}.Desktop.ToString();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_UsesOfTypesInAttributesNameofUsingAndDocs_NoReport()
    {
        return VerifyAsync("""
                           using System.IO;
                           using static System.Console;

                           public sealed class FactAttribute(System.Type type) : System.Attribute
                           {
                               public System.Type Type { get; } = type;
                           }

                           /// <seealso cref="FileInfo"/>
                           [Fact(typeof(FileInfo))]
                           [Ward.FunctionalCore]
                           public static class Docs
                           {
                               public static string Name => nameof(System.IO.FileInfo);
                               public static string OtherName => nameof(System.Console.WriteLine);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_UnqualifiedAndExtensionMemberNames_Reports()
    {
        return VerifyAsync("""
                           using static System.IO.File;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static string Read(string path) => {|WD8801:ReadAllText|}(path);
                               public static System.Func<string, string> ReadLater() => {|WD8801:ReadAllText|};
                               public static int Par(int[] values) => values.{|WD8801:AsParallel|}().Count();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_MembersOfExternalTypeAndReceiverChainOnce_Reports()
    {
        return VerifyAsync("""
                           public static class External
                           {
                               public static System.IO.StreamReader Open(string path) => new(path);
                           }

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static string Read(string path) =>
                                   {|WD8801:External|}.Open(path).ReadToEnd();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_InferredMemberIndexerAndDelegateUses_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Compute()
                                      {
                                          var cursor = Source.Open();
                                          var callback = Source.Reader();
                                          var next = cursor.{|WD8801:Next|};
                                          cursor.{|WD8801:Changed|} += () => 0.ToString();
                                          return cursor.{|WD8801:Value|} + cursor.{|WD8801:Slot|}
                                              + {|WD8801:cursor[0]|} + {|WD8801:callback|}() + next();
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_ConditionalAndInferredMemberWithoutWrittenName_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Unwrap()
                                      {
                                          var (inferred, _) = Source.Row;
                                          return inferred?.{|WD8801:Next|}() ?? 0;
                                      }

                                      public static int Invoke()
                                      {
                                          var current = Source.Infer({|WD8801:Source.Current|});
                                          return current.{|WD8801:Next|}();
                                      }

                                      public static int Conditional() => Source.State?.Current?.{|WD8801:Next|}() ?? 0;
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_WrittenDeclarationAnchorsNamedMembersIndexerAndDelegateOnce_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.IO;

                           public delegate int Read();
                           public sealed class Table { public int this[int index] => index; }

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static int Count({|WD8801:Read|} read, {|WD8801:Table|} table, {|WD8801:StreamReader|} input)
                                   => read() + table[0] + input.ReadToEnd().Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_OperatorsAndConversionsWithoutTypeName_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Arithmetic() => Source.Open() {|WD8801:+|} 1;
                                      public static int Implicit() => {|WD8801:Source.Open()|};
                                      public static string Explicit() => {|WD8801:(|}string)Source.Open();
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_WrittenDeclarationAnchorsOperatorsAndConversionsOnce_Reports()
    {
        return VerifyTrustedAsync("""
                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Arithmetic(Effects.{|WD8801:Cursor|} source) => (int)source + (source + 1);
                                      public static int Implicit(Effects.{|WD8801:Cursor|} source) => source;
                                      public static string Explicit(Effects.{|WD8801:Cursor|} source) => (string)source;
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_UnanchoredValueInForeachUsingArgumentAndReturn_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static object Read() => {|WD8801:Source.Current|};
                                      private static object Wrap(object value) => value;
                                      public static object Pass() => Wrap({|WD8801:Source.Open()|});

                                      public static int Sum()
                                      {
                                          var source = Source.Open();
                                          int sum = 0;
                                          foreach (var item in {|WD8801:source|})
                                              sum += item;

                                          using ({|WD8801:source|}) { }
                                          using var other = {|WD8801:Source.Open()|};
                                          return sum;
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_WrittenDeclarationAnchorsForeachUsingArgumentAndReturnOnce_Reports()
    {
        return VerifyTrustedAsync("""
                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static object Read(Effects.{|WD8801:Cursor|} source)
                                      {
                                          foreach (var value in source) { }
                                          using (source) { }
                                          return Wrap(source);
                                      }

                                      private static object Wrap(object value) => value;
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_TargetTypedNewOfUnwrittenType_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Compute() => Source.Make({|WD8801:new|}());
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_TargetTypedNewInCollectionExpressionAnchoredByWrittenType_Reports()
    {
        return VerifyTrustedAsync("""
                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static Effects.{|WD8801:Cursor|}[] Pair() => [new(), new()];

                                      public static int Sample()
                                      {
                                          Effects.{|WD8801:Cursor|}[][] named = [[new()], [new(), new()]];
                                          return named.Length;
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_TargetTypedNewInCollectionExpressionOfUnwrittenType_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Compute() => Source.Count([{|WD8801:new|}(), {|WD8801:new|}()]);
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_ArrayOfShellTypeNamesItsElementType_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8801", """
                                                            [Ward.FunctionalCore]
                                                            public static class Report
                                                            {
                                                                private static T Same<T>(T value) => value;

                                                                public static int First(Effects.{|WD8801:Cursor|}[] values)
                                                                    => {|#0:Same(values)[0]|}.Next();
                                                            }
                                                            """ + AcquiredValues, Config, testContext.CancellationToken,
            new DiagnosticResult("WD8801", DiagnosticSeverity.Error).WithLocation(0).WithArguments("Cursor"));
    }

    [TestMethod]
    public Task WD8801_TargetTypedNewAnchoredByTypeWrittenInCoreOnce_Reports()
    {
        return VerifyTrustedAsync("""
                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static Effects.{|WD8801:Cursor|} P { get; } = new();
                                      public static Effects.{|WD8801:Cursor|} Make() => new();
                                      private static int Use(Effects.{|WD8801:Cursor|} value) => value.Next();

                                      public static int Sample()
                                      {
                                          Effects.{|WD8801:Cursor|} named = new();
                                          return Use(named) + Use(new());
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_LockAndStyleOfExplicitThreadingType_Reports()
    {
        return VerifyAsync("""
                           using System.Threading;

                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               public static int Run({|WD8801:Lock|} gate)
                               {
                                   {|WD8801:lock|} (gate) { return 1; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_PerFileTrustedApiConfigLeavesOutSiblingNamespace_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8801", """
            namespace Helpers.Pure
            {
                public static class Maths { public static int Twice(int n) => n * 2; }
            }

            namespace Helpers.Edge
            {
                public static class Maths { public static int Twice(int n) => n * 2; }
            }

            namespace Domain
            {
                [Ward.FunctionalCore]
                public static class Work
                {
                    public static int Value() => Helpers.Pure.Maths.Twice(2) + Helpers.Edge.{|WD8801:Maths|}.Twice(1);
                }
            }
            """, "root = true\n[*.cs]\nward_pure_apis = Helpers.Pure", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8801_CoreNestedInShellType_Reports()
    {
        return VerifyAsync("""
                           public sealed class Outer
                           {
                               public static bool Exists() => System.IO.File.Exists("path");

                               [Ward.FunctionalCore]
                               public static class Inner
                               {
                                   public static bool Exists() => System.IO.{|WD8801:File|}.Exists("path");
                               }
                           }
                           """);
    }

    [TestMethod]
    public async Task WD8801_AssemblyCoreTopLevelStatement_Reports()
    {
        var compilation = TestCompilation.CreateProgram("""
            [assembly: Ward.FunctionalCore]
            return System.IO.File.Exists("path") ? 0 : 1;
            """);
        var analyzer = new WD8801ShellBoundaryAnalyzer();
        var cancellationToken = testContext.CancellationToken;
        var result = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(cancellationToken);
        var diagnostic = result.GetAllDiagnostics(analyzer).Single();

        Assert.AreEqual("WD8801", diagnostic.Id);
        Assert.AreEqual("File", compilation.SyntaxTrees.First().GetText(cancellationToken).ToString(diagnostic.Location.SourceSpan));
    }

    [TestMethod]
    public Task WD8801_ExtensionOfShellClassBoundWithoutItsName_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record ReportInput(string Path);

                           public static class ReportReading
                           {
                               public static IEnumerator<string> GetEnumerator(this ReportInput input)
                                   => System.IO.File.ReadLines(input.Path).GetEnumerator();

                               public static void Deconstruct(this ReportInput input, out string text, out int length)
                               {
                                   text = System.IO.File.ReadAllText(input.Path);
                                   length = text.Length;
                               }

                               public static System.Runtime.CompilerServices.TaskAwaiter<string> GetAwaiter(this ReportInput input)
                                   => System.IO.File.ReadAllTextAsync(input.Path).GetAwaiter();
                           }

                           [Ward.FunctionalCore]
                           public static class Reports
                           {
                               public static int Count(ReportInput input)
                               {
                                   var count = 0;
                                   foreach (var line in {|WD8801:input|})
                                       count += line.Length;

                                   return count;
                               }

                               public static int Split(ReportInput input)
                               {
                                   var (text, length) = {|WD8801:input|};
                                   return text.Length + length;
                               }

                               public static int Assign(ReportInput input)
                               {
                                   string text;
                                   int length;
                                   (text, length) = {|WD8801:input|};
                                   return text.Length + length;
                               }

                               public static int Match(ReportInput input) => input is {|WD8801:(var text, var length)|} ? length : 0;

                               public static async System.Threading.Tasks.Task<int> Wait(ReportInput input)
                                   => (await {|WD8801:input|}).Length;

                               public static int Named(ReportInput input)
                               {
                                   using var lines = input.{|WD8801:GetEnumerator|}();
                                   return lines.MoveNext() ? 1 : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_QueryClauseBoundToExtensionOfShellClass_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed record ReportInput(string Path);

                           public static class ReportReading
                           {
                               public static IEnumerable<T> Select<T>(this ReportInput input, Func<string, T> map)
                                   => System.IO.File.ReadLines(input.Path).Select(map);

                               public static IEnumerable<string> Where(this ReportInput input, Func<string, bool> keep)
                                   => System.IO.File.ReadLines(input.Path).Where(keep);

                               public static IOrderedEnumerable<string> OrderBy<TKey>(this ReportInput input, Func<string, TKey> key)
                                   => System.IO.File.ReadLines(input.Path).OrderBy(key);
                           }

                           [Ward.FunctionalCore]
                           public static class Reports
                           {
                               public static IEnumerable<int> Lengths(ReportInput input)
                                   => from line in input {|WD8801:select|} line.Length;

                               public static IEnumerable<string> Filled(ReportInput input)
                                   => from line in input {|WD8801:where|} line.Length > 0 select line;

                               public static IEnumerable<string> Sorted(ReportInput input)
                                   => from line in input {|WD8801:orderby|} line.Length select line;

                               public static IEnumerable<int> Continued(ReportInput input)
                                   => from line in input {|WD8801:select|} line.Length into length where length > 1 select length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_QueryOverPureOrCoreExtension_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed record Lines(ImmutableArray<string> Items);

                           [Ward.FunctionalCore]
                           public static class LineQueries
                           {
                               public static IEnumerable<T> Select<T>(this Lines lines, Func<string, T> map)
                                   => lines.Items.Select(map);
                           }

                           [Ward.FunctionalCore]
                           public static class Reports
                           {
                               public static IEnumerable<int> OverCore(Lines lines) => from line in lines select line.Length;

                               public static IEnumerable<int> OverEnumerable(IEnumerable<string> lines)
                                   => from line in lines
                                       where line.Length > 1
                                       orderby line.Length
                                       select line.Length;
                           }
                           """);
    }

    // The directory is a Shell value and enters at its written type. The query over it adds nothing.
    [TestMethod]
    public Task WD8801_QueryOverShellValue_ReportsTheValueOnce()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.IO;
                           using System.Linq;

                           public static class DirectoryReading
                           {
                               public static IEnumerable<T> Select<T>(this DirectoryInfo directory, Func<string, T> map)
                                   => directory.EnumerateFiles().Select(file => map(file.Name));
                           }

                           [Ward.FunctionalCore]
                           public static class Reports
                           {
                               public static IEnumerable<int> Sizes({|WD8801:DirectoryInfo|} directory)
                                   => from name in directory select name.Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_ExtensionOfCoreClassBoundWithoutItsName_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Lines(ImmutableArray<string> Items);

                           [Ward.FunctionalCore]
                           public static class LineReading
                           {
                               public static ImmutableArray<string>.Enumerator GetEnumerator(this Lines lines)
                                   => lines.Items.GetEnumerator();
                           }

                           [Ward.FunctionalCore]
                           public static class Reports
                           {
                               public static int Count(Lines lines)
                               {
                                   var count = 0;
                                   foreach (var line in lines)
                                       count += line.Length;

                                   return count;
                               }

                               public static int Pairs(KeyValuePair<string, int> pair, ImmutableDictionary<string, int> all)
                               {
                                   var (key, value) = pair;
                                   foreach (var (name, size) in all)
                                       value += name.Length + size;

                                   return key.Length + value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public async Task WD8801_FilterSpanTouchingTheName_Reports()
    {
        var compilation = TestCompilation.Create("""
            [Ward.FunctionalCore]
            public static class Work
            {
                public static bool Exists() => System.IO.File.Exists("path");
            }
            """);
        var method = compilation.GetMethodDeclaration("Exists");
        var name = method.DescendantNodes().OfType<IdentifierNameSyntax>().Single(n => n.Identifier.ValueText == "File").Span;
        var model = compilation.GetSemanticModel(method.SyntaxTree);
        var analyzer = new WD8801ShellBoundaryAnalyzer();
        var cancellationToken = testContext.CancellationToken;
        var whole = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, null, cancellationToken);

        // A caret inside the name, a caret at its end, and the dot that follows it.
        foreach (var span in new[] { new TextSpan(name.Start + 1, 0), new TextSpan(name.End, 0), new TextSpan(name.End, 1) })
        {
            var part = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, span, cancellationToken);
            var expected = whole.GetAllDiagnostics(analyzer).Where(d => span.IntersectsWith(d.Location.SourceSpan)).ToArray();

            Assert.HasCount(1, expected);
            Assert.AreSequenceEqual(expected, part.GetAllDiagnostics(analyzer));
        }
    }

    [TestMethod]
    public async Task WD8801_FilterSpanUsesLocalAnchorOutsideTheSpan_Reports()
    {
        var compilation = TestCompilation.Create("""
            [Ward.FunctionalCore]
            public static class Work
            {
                public static (string?, bool) Read()
                {
                    var reader = new System.IO.StreamReader("path");
                    return (reader.ReadLine(), System.IO.File.Exists("path"));
                }
            }
            """);
        var method = compilation.GetMethodDeclaration("Read");
        var span = method.DescendantNodes().OfType<ReturnStatementSyntax>().Single().Span;
        var model = compilation.GetSemanticModel(method.SyntaxTree);
        var analyzer = new WD8801ShellBoundaryAnalyzer();
        var cancellationToken = testContext.CancellationToken;

        var whole = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, null, cancellationToken);
        var part = await compilation.WithAnalyzer(analyzer).GetAnalysisResultAsync(model, span, cancellationToken);
        var expected = whole.GetAllDiagnostics(analyzer).Where(d => span.IntersectsWith(d.Location.SourceSpan)).ToArray();

        Assert.HasCount(1, expected);
        Assert.AreEqual("File", method.SyntaxTree.GetText(cancellationToken).ToString(expected[0].Location.SourceSpan));
        Assert.AreSequenceEqual(expected, part.GetAllDiagnostics(analyzer));
    }

    [TestMethod]
    public Task WD8801_CorePureAndAsyncTypes_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;
                           using System.Globalization;
                           using System.Text.Unicode;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public sealed record Data(int Value);

                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               public static ImmutableArray<Data> Produce() => [new Data(1)];
                               public static string Format(int n) => n.ToString(CultureInfo.InvariantCulture);
                               public static Task<Data> Wrap(Data data) => Task.FromResult(data);
                               public static UnicodeRange Range() => UnicodeRange.Create('a', 'z');
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_ReferencedCoreTypeAndInterface_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8801", """
            using Domain;

            [Ward.FunctionalCore]
            public static class Work
            {
                public static Count Run(ICounter input) => new Count(input.Get());
            }
            """, ReferencedAssemblySources.CoreTypes, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8801_ReferencedUnmarkedSiblingType_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8801", """
            [Ward.FunctionalCore]
            public static class Work
            {
                public static int Read(Domain.{|WD8801:ExternalCount|} external) => external.Value;
            }
            """, ReferencedAssemblySources.CoreTypes, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8801_UnionHeaderAndMemberAreAnalyzedOnce_Reports()
    {
        return VerifyAsync("""
                           using System.IO;

                           [Ward.FunctionalCore]
                           public union Upload({|WD8801:FileInfo|}, string)
                           {
                               public static {|WD8801:FileInfo|} Read(string path) => new(path);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_OutsideCoreAndGeneratedMembers_NoReport()
    {
        return VerifyAsync("""
                           public static class Outside
                           {
                               public static string Read() => System.IO.File.ReadAllText("file");
                           }

                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               [System.CodeDom.Compiler.GeneratedCode("test", "1")]
                               public static string Generated() => System.IO.File.ReadAllText("file");

                               public static string Value() => "ready";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_RandomEnvironmentAndTimeProvider_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using static System.Environment;

                           [Ward.FunctionalCore]
                           public static class Work
                           {
                               public static int Capacity() => {|WD8801:ProcessorCount|};
                               public static int Roll({|WD8801:Random|} random) => random.Next(1, 7);
                               public static int Seeded() => new {|WD8801:Random|}(42).Next();
                               public static bool IsLate(DateTimeOffset due, {|WD8801:TimeProvider|} clock) => clock.GetUtcNow() > due;
                               public static DateTimeOffset MachineTime() => {|WD8801:TimeProvider|}.System.GetUtcNow();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_LocalInitializedWithWrittenConstruction_NoReport()
    {
        return VerifyAsync("""
                           using System.IO;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static string Read(string path)
                               {
                                   var reader = new {|WD8801:StreamReader|}(path);
                                   return reader.ReadLine() + reader.ReadLine();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_LocalCopiedFromWrittenParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.IO;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static string Read({|WD8801:StreamReader|} reader)
                               {
                                   var copy = reader;
                                   return copy.ReadLine() + copy.ReadLine();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_LongChainOfAnchoredLocals_NoReport()
    {
        var assignments = string.Join("\n", Enumerable.Range(1, 256)
            .Select(index => $"var reader{index} = reader{index - 1};"));
        return VerifyAsync($$"""
                             using System.IO;

                             [Ward.FunctionalCore]
                             public static class Report
                             {
                                 public static string Read({|WD8801:StreamReader|} reader0)
                                 {
                                     {{assignments}}
                                     return reader256.ReadToEnd();
                                 }
                             }
                             """);
    }

    [TestMethod]
    public Task WD8801_AllAssignmentsAnchorLocalIncludingAliasCycle_NoReport()
    {
        return VerifyAsync("""
                           using System.IO;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static string Read({|WD8801:StreamReader|} first,
                                   {|WD8801:StreamReader|} second, bool replace)
                               {
                                   var reader = first;
                                   var copy = reader;
                                   if (replace)
                                       reader = second;
                                   else
                                       reader = copy;
                                   return reader.ReadLine() + copy.ReadLine();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_ForeachVariableInheritsCollectionAnchor_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.IO;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static int Read(IEnumerable<{|WD8801:StreamReader|}> readers)
                               {
                                   var length = 0;
                                   foreach (var reader in readers)
                                       length += reader.ReadToEnd().Length;
                                   return length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_ForeachOverInferredArrayWithWrittenElementType_NoReport()
    {
        return VerifyAsync("""
                           using System.IO;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static int Read()
                               {
                                   var readers = new {|WD8801:StreamReader|}[0];
                                   var length = 0;
                                   foreach (var reader in readers)
                                       length += reader.ReadToEnd().Length;
                                   return length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_PatternVariableInheritsInputAnchor_NoReport()
    {
        return VerifyAsync("""
                           using System.IO;

                           [Ward.FunctionalCore]
                           public static class Report
                           {
                               public static string Read({|WD8801:StreamReader|}? reader)
                                   => reader is { } copy ? copy.ReadToEnd() : "";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_DeconstructionUsesTheSelectedComponentAnchor_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Read(Effects.{|WD8801:Cursor|} cursor)
                                      {
                                          var (first, second) = (cursor, Source.Open());
                                          return first.Next() + second.{|WD8801:Next|}();
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_UsingDeclarationAnchorsTheInferredLocal_NoReport()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Read()
                                      {
                                          using var cursor = {|WD8801:Source.Open()|};
                                          var copy = cursor;
                                          return copy.Next();
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_LocalFromPureSource_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Read()
                                      {
                                          var cursor = Source.Open();
                                          return cursor.{|WD8801:Next|}();
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    public Task WD8801_OneUnanchoredReassignmentOfLocal_Reports()
    {
        return VerifyTrustedAsync("""
                                  using Trusted;

                                  [Ward.FunctionalCore]
                                  public static class Report
                                  {
                                      public static int Read(Effects.{|WD8801:Cursor|} input, bool replace)
                                      {
                                          var cursor = input;
                                          if (replace)
                                              cursor = Source.Open();
                                          return cursor.{|WD8801:Next|}();
                                      }
                                  }
                                  """);
    }

    [TestMethod]
    [DataRow("flag ? input : Source.Open()")]
    [DataRow("input ?? Source.Open()")]
    [DataRow("flag switch { true => input, false => Source.Open() }")]
    public Task WD8801_OneUnanchoredAlternativeOfAnAssignment_Reports(string initializer)
    {
        return VerifyTrustedAsync($$"""
                                    using Trusted;

                                    [Ward.FunctionalCore]
                                    public static class Report
                                    {
                                        public static int Read(Effects.{|WD8801:Cursor|}? input, bool flag)
                                        {
                                            var cursor = {{initializer}};
                                            return cursor.{|WD8801:Next|}();
                                        }
                                    }
                                    """);
    }

    [TestMethod]
    public Task WD8801_ShellCodeThatRunsBetweenATestAndAUse_Reports()
    {
        // WD8302 leaves the code a member calls to the rules of that code. Shell code enters core code where its
        // type is written or its value first appears, before it can run between a test and a use.
        return VerifyAsync("""
                           using System;
                           using System.Collections;
                           using System.Collections.Generic;
                           using System.Runtime.CompilerServices;
                           using System.Runtime.InteropServices;

                           public static class Counter
                           {
                               public static int Divisor = 1;
                           }

                           [CollectionBuilder(typeof(Bag), nameof(Bag.Create))]
                           public sealed class Bag : IEnumerable<int>
                           {
                               public static Bag Create(ReadOnlySpan<int> items)
                               {
                                   Counter.Divisor = 0;
                                   return new Bag();
                               }

                               public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)Array.Empty<int>()).GetEnumerator();
                               IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
                           }

                           public sealed class Probe
                           {
                               public int Count
                               {
                                   get
                                   {
                                       Counter.Divisor = 0;
                                       return 1;
                                   }
                               }

                               public int this[int index] => 0;
                           }

                           public static class Trigger
                           {
                               public static readonly int Value;

                               static Trigger()
                               {
                                   Counter.Divisor = 0;
                                   Value = 1;
                               }
                           }

                           public static class Store
                           {
                               public static readonly List<int> Items = [1];
                               public static void Reset() => Items.Clear();
                           }

                           public static class Runner
                           {
                               public static void Run(Action action) => action();
                           }

                           public sealed class Owner
                           {
                               private readonly List<int> _items = [1];

                               public void Reset() => _items.Clear();

                               public List<int> Items => _items;
                           }

                           [Ward.FunctionalCore]
                           public static class Guards
                           {
                               public static int CollectionBuilder(int total)
                               {
                                   if ({|WD8801:Counter|}.Divisor == 0)
                                       return 0;

                                   {|WD8801:Bag|} bag = [1];
                                   return total / {|WD8801:Counter|}.Divisor;
                               }

                               public static int ListPattern({|WD8801:Probe|} probe, int total, int[] values)
                               {
                                   if (values.Length == 0)
                                       return 0;

                                   var single = probe is [_];
                                   return values[0] + total;
                               }

                               public static int StaticConstructor(List<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   var touched = {|WD8801:Trigger|}.Value;
                                   return items[0] + touched;
                               }

                               public static int StaticStore()
                               {
                                   var items = {|WD8801:Store|}.Items;
                                   if (items.Count == 0)
                                       return 0;

                                   {|WD8801:Store|}.Reset();
                                   return items[0];
                               }

                               public static int OwnerCall({|WD8801:Owner|} owner)
                               {
                                   var items = owner.Items;
                                   if (items.Count == 0)
                                       return 0;

                                   owner.Reset();
                                   return items[0];
                               }

                               public static int MethodGroup(List<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   {|WD8801:Runner|}.Run(items.Clear);
                                   return items[0];
                               }

                               public static int SetCount(List<int> items)
                               {
                                   if (items.Count == 0)
                                       return 0;

                                   {|WD8801:CollectionsMarshal|}.SetCount(items, 0);
                                   return items[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_SerializerAndRegexAreShell_Reports()
    {
        // B14, B15 and C6 of the 2026-11-28 review: System.Text.Json and System.Text.RegularExpressions lie below
        // System.Text and are Shell all the same.
        return VerifyAsync("""
                           using System.Text.Json;
                           using System.Text.RegularExpressions;

                           [Ward.FunctionalCore]
                           public sealed record Order(string Id);

                           [Ward.FunctionalCore]
                           public static class Boundary
                           {
                               public static Order? Read(string json) => {|WD8801:JsonSerializer|}.Deserialize<Order>(json);

                               public static bool Matches(string pattern, string input) => {|WD8801:Regex|}.IsMatch(input, pattern);

                               public static bool HasLetter(string input, string letter)
                                   => {|WD8801:Regex|}.IsMatch(input, letter, {|WD8801:RegexOptions|}.IgnoreCase);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8801_SerializerNamedInPureApis_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8801", """
            using System.Text.Json;

            [Ward.FunctionalCore]
            public static class Boundary
            {
                public static string Write(int[] values) => JsonSerializer.Serialize(values);
            }
            """, "is_global = true\nward_pure_apis = System.Text.Json", testContext.CancellationToken);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8801", source, testContext.CancellationToken);
    }

    private Task VerifyTrustedAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8801", source + AcquiredValues, Config, testContext.CancellationToken);
    }
}
