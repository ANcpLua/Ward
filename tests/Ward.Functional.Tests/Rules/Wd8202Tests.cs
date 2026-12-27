using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8202Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8202_AutoPropertyWithSetInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Account
                           {
                               public int Balance { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_PrivateSetIsStillSet_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Account
                           {
                               public int Balance { get; private {|WD8202:set|}; }

                               public static string Label { get; private {|WD8202:set|}; } = "";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetWithBodyAndFieldKeyword_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter
                           {
                               private readonly int[] _values = new int[1];

                               public int Value
                               {
                                   get => _values[0];
                                   {|WD8202:set|} => _values[0] = value;
                               }

                               public string Name
                               {
                                   get;
                                   {|WD8202:set|} { field = value.Trim(); }
                               } = "";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetOnlyProperty_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Sink
                           {
                               private readonly int[] _last = new int[1];

                               public int Last
                               {
                                   {|WD8202:set|} => _last[0] = value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_IndexerWithSetCountsAsProperty_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Grid
                           {
                               private readonly int[] _cells = new int[4];

                               public int this[int index]
                               {
                                   get => _cells[index];
                                   {|WD8202:set|} => _cells[index] = value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_AbstractAndVirtualAndOverrideSetWithoutBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract class Shape
                           {
                               public abstract int Width { get; {|WD8202:set|}; }

                               public virtual int Height { get; {|WD8202:set|}; }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Box : Shape
                           {
                               public override int Width { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_InterfacePropertyAndIndexerInCoreReportsAccessorWithoutBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IShape
                               {
                                   int Width { get; {|WD8202:set|}; }

                                   int this[int index] { get; {|WD8202:set|}; }

                                   static abstract int Default { get; {|WD8202:set|}; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_ExplicitInterfaceImplementationInCore_Reports()
    {
        return VerifyAsync("""
                           public interface IHasWidth
                           {
                               int Width { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Shape : IHasWidth
                           {
                               int IHasWidth.Width { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_PartialPropertyReportsBothDeclarations_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Person
                           {
                               public partial string Name { get; {|WD8202:set|}; }

                               public partial string Name
                               {
                                   get => field;
                                   {|WD8202:set|} => field = value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_RecordAndStructPropertiesWithSet_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Person(string Name)
                           {
                               public int Age { get; {|WD8202:set|}; }
                           }

                           [Ward.FunctionalCore]
                           public struct Point
                           {
                               public int X { readonly get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetInTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public sealed class Inner
                               {
                                   public int Value { get; {|WD8202:set|}; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public sealed class Anywhere
                           {
                               public int Value { get; {|WD8202:set|}; }
                           }

                           public interface IAnywhere
                           {
                               int Value { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public sealed class Shell
                           {
                               private readonly int[] _cells = new int[4];

                               public int Value { get; set; }

                               public string Name { get; private set; } = "";

                               public int this[int index]
                               {
                                   get => _cells[index];
                                   set => _cells[index] = value;
                               }
                           }

                           public interface IShell
                           {
                               int Value { get; set; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_InitAndGetOnlyPropertiesInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Person
                           {
                               public string Name { get; init; } = "";

                               public int Age { get; private init; }

                               public int Id { get; }

                               public string Display => Name + " " + Age;

                               public int Next
                               {
                                   get => Id + 1;
                               }

                               public required string Email { get; init; }
                           }

                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IPerson
                               {
                                   string Name { get; init; }

                                   int Age { get; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_PositionalRecordStructSynthesizedSetter_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public record struct Point(int X, int Y);

                           [Ward.FunctionalCore]
                           public sealed record Person(string Name, int Age);
                           """);
    }

    [TestMethod]
    public Task WD8202_EventAccessorsAndSetterMethodNamesInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Bus
                           {
                               public event System.EventHandler Changed
                               {
                                   add { }
                                   remove { }
                               }

                               public static Bus SetValue(int value) => new() { Value = value };

                               public int Value { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_GeneratedCodeInCore_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public sealed class Generated
                           {
                               public int Value { get; set; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_ExtensionBlockPropertiesInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class GridExtensions
                           {
                               extension(int[] cells)
                               {
                                   public int First
                                   {
                                       get => cells[0];
                                       {|WD8202:set|} => cells[0] = value;
                                   }

                                   public int Size => cells.Length;
                               }

                               extension(string)
                               {
                                   public static int Width
                                   {
                                       get => 0;
                                       {|WD8202:set|} { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_ExtensionBlockOnCoreTypeDeclaredOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Cells
                           {
                               public int[] Values { get; } = new int[1];
                           }

                           public static class ShellExtensions
                           {
                               extension(Cells cells)
                               {
                                   public int First
                                   {
                                       get => cells.Values[0];
                                       set => cells.Values[0] = value;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_GeneratedCodeAttributeOnCoreType_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           [System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                           public sealed class Generated
                           {
                               public int Value { get; set; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_RequiredPropertyWithSet_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Order
                           {
                               public required string Id { get; {|WD8202:set|}; }

                               public required int Count { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_ReadonlyStructAndReadonlySetAccessor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly struct Meter
                           {
                               public int Value
                               {
                                   get => 0;
                                   {|WD8202:set|} { }
                               }
                           }

                           [Ward.FunctionalCore]
                           public struct Gauge
                           {
                               public int Raw
                               {
                                   get => 0;
                                   readonly {|WD8202:set|} { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_InterfaceDefaultAndStaticSetInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IScale
                               {
                                   int Factor
                                   {
                                       get => 1;
                                       {|WD8202:set|} { }
                                   }

                                   static virtual int Unit
                                   {
                                       get => 1;
                                       {|WD8202:set|} { }
                                   }

                                   static int Shared { get; {|WD8202:set|}; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_PositionalRecordRedeclaresParameterPropertyWithSet_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Person(string Name)
                           {
                               public string Name { get; {|WD8202:set|}; } = Name;
                           }

                           [Ward.FunctionalCore]
                           public record struct Point(int X)
                           {
                               public int X { get; {|WD8202:set|}; } = X;

                               public int Y { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_PartialTypeWithAttributeOnOtherPart_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Ledger
                           {
                           }

                           public sealed partial class Ledger
                           {
                               public int Total { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_GenericAndFileLocalTypesInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Box<T> where T : struct
                           {
                               public T? Value { get; {|WD8202:set|}; }

                               public sealed class Slot<TKey> where TKey : notnull
                               {
                                   public System.Collections.Generic.KeyValuePair<TKey, T> Entry { get; {|WD8202:set|}; }
                               }
                           }

                           [Ward.FunctionalCore]
                           file sealed class Hidden
                           {
                               internal string? Note { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SpanIsSetKeywordOnlyDespiteAttributesModifiersAndTrivia_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Account
                           {
                               private readonly int[] _cells = new int[1];

                               public int Balance
                               {
                                   get => _cells[0];
                                   [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
                                   /* before */ private
                                       {|WD8202:set|} // after
                                       => _cells[0] = value;
                               }

                               public int Limit { get; /* gap */
                                   {|WD8202:set|}
                                   ; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_OnlyCoreSideOfInheritanceIsReported_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract class Shape
                           {
                               public abstract int Width { get; {|WD8202:set|}; }
                           }

                           public sealed class Square : Shape
                           {
                               public override int Width { get; set; }
                           }

                           public class Shell
                           {
                               public virtual int Height { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public sealed class CoreShell : Shell
                           {
                               public override int Height
                               {
                                   get => 0;
                                   {|WD8202:set|} { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_CoreTypeNestedInShellReportsOnlyInsideCore_Reports()
    {
        return VerifyAsync("""
                           public sealed class Shell
                           {
                               public int Count { get; set; }

                               [Ward.FunctionalCore]
                               public sealed class Core
                               {
                                   public int Count { get; {|WD8202:set|}; }

                                   public sealed class Deeper
                                   {
                                       public struct Deepest
                                       {
                                           public int Count { get; {|WD8202:set|}; }
                                       }
                                   }
                               }

                               public sealed class Sibling
                               {
                                   public int Count { get; set; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_UnsafePointerAndRefStructProperties_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed unsafe class Native
                           {
                               public int* Pointer { get; {|WD8202:set|}; }

                               public delegate*<int, int> Callback { get; {|WD8202:set|}; }
                           }

                           [Ward.FunctionalCore]
                           public ref struct Window
                           {
                               public System.Span<int> Cells { get; {|WD8202:set|}; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_ExplicitInterfaceIndexerImplementation_Reports()
    {
        return VerifyAsync("""
                           public interface IGrid
                           {
                               int this[int index] { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Grid : IGrid
                           {
                               int IGrid.this[int index]
                               {
                                   get => index;
                                   {|WD8202:set|} { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetBodyWithNestedLambdasAndLocalFunctionsReportsOnce_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Deep
                           {
                               private readonly System.Func<int, int>[] _functions = new System.Func<int, int>[1];

                               public int Value
                               {
                                   get => _functions[0](0);
                                   {|WD8202:set|}
                                   {
                                       System.Func<int, System.Func<int, System.Func<int, int>>> curry = a => b => c => a + b + c + value;
                                       _functions[0] = x => Local(curry(x)(x)(x));

                                       static int Local(int y) => y switch { > 0 => y, _ => -y };
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_LookalikeAttributeInOtherNamespace_NoReport()
    {
        return VerifyAsync("""
                           namespace Other
                           {
                               [System.AttributeUsage(System.AttributeTargets.Class)]
                               public sealed class FunctionalCoreAttribute : System.Attribute { }

                               [FunctionalCore]
                               public sealed class NotCore
                               {
                                   public int Value { get; set; }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_FunctionalCoreUsingShellSettersAndPatterns_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed class ShellOptions
                           {
                               public int Retries { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public static class Pricing
                           {
                               public sealed record Line(string Sku, decimal Price, int Quantity)
                               {
                                   public decimal Total => Price * Quantity;
                               }

                               public readonly record struct Tag(string Value);

                               public static ShellOptions Defaults() => new() { Retries = 3 };

                               public static Line Discount(Line line) => line with { Price = line.Price * 0.9m };

                               public static bool IsBulk(Line line) => line is { Quantity: > 10 };

                               public static decimal Sum(ImmutableArray<Line> lines)
                               {
                                   var total = 0m;
                                   foreach (var line in lines)
                                       total += line.Total;
                                   return total;
                               }

                               public static ImmutableArray<string> Skus(ImmutableArray<Line> lines)
                                   => [.. from line in lines where line.Quantity > 0 select line.Sku];

                               public static string Describe(object value) => value switch
                               {
                                   Line { Sku: var sku } => sku,
                                   _ => nameof(ShellOptions.Retries),
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_RefReturningPropertiesAndInitIndexer_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Cells
                           {
                               private readonly int[] _cells = new int[4];

                               public ref int First => ref _cells[0];

                               public ref readonly int Last => ref _cells[^1];

                               public int this[int index] => _cells[index];

                               public int this[string key]
                               {
                                   get => key.Length;
                                   init { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetInUnionBodyNestedInCoreClass_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;
                               public union Pet(Cat, Dog)
                               {
                                   public int Tag
                                   {
                                       get => 0;
                                       {|WD8202:set|} { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetInTopLevelUnionUnderAssemblyCoreReportsOnce_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public record Cat;
                           public record Dog;
                           public union Pet(Cat, Dog)
                           {
                               public int Tag
                               {
                                   get => 0;
                                   {|WD8202:set|} { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetInClassNestedInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;
                               public union Pet(Cat, Dog)
                               {
                                   public sealed class Box
                                   {
                                       public int Tag { get; {|WD8202:set|}; }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetIndexerAndStaticSetInNamespacedUnionUnderAssemblyCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           namespace Zoo
                           {
                               public record Cat;
                               public record Dog;
                               public union Pet(Cat, Dog)
                               {
                                   public static int Count { get; {|WD8202:set|}; }

                                   public int this[int index]
                                   {
                                       get => index;
                                       {|WD8202:set|} { }
                                   }

                                   public int Size
                                   {
                                       get => 0;
                                       init { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_CoreClassNestedInShellUnionBody_Reports()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public record Cat;
                               public record Dog;
                               public union Pet(Cat, Dog)
                               {
                                   public int Tag
                                   {
                                       get => 0;
                                       set { }
                                   }

                                   [Ward.FunctionalCore]
                                   public sealed class Box
                                   {
                                       public int Tag { get; {|WD8202:set|}; }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SetInUnionBodyOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public record Cat;
                           public record Dog;
                           public union Pet(Cat, Dog)
                           {
                               public int Tag
                               {
                                   get => 0;
                                   set { }
                               }
                           }

                           public static class Shell
                           {
                               public union Pet(Cat, Dog)
                               {
                                   public sealed class Box
                                   {
                                       public int Tag { get; set; }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8202_SettablePropertyThatCalledCoreCodeWrites_Reports()
    {
        // WD8302 leaves the code a member calls to the rules of that code; this is the write it relies on.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Box(int parts)
                           {
                               public int Settable { get; {|WD8202:set|}; } = parts;

                               public int SettableProperty(int amount)
                               {
                                   if (Settable == 0)
                                       return 0;

                                   var reset = Reset();
                                   return amount / Settable + reset;
                               }

                               private int Reset()
                               {
                                   Settable = 0;
                                   return 0;
                               }
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8202", source, testContext.CancellationToken);
    }
}
