using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8101Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8101_VoidMethodInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Ledger
                           {
                               public void {|WD8101:Record|}(int amount)
                               {
                               }

                               private static void {|WD8101:Log|}() { }

                               internal void {|WD8101:Generic|}<T>(T value) => System.GC.KeepAlive(value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidExtensionMethodInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Extensions
                           {
                               public static void {|WD8101:Touch|}(this string text) => System.GC.KeepAlive(text);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidLocalFunctionInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Steps
                           {
                               public static int Run(int value)
                               {
                                   Ignore(value);
                                   return Twice(value);

                                   static void {|WD8101:Ignore|}(int x) => System.GC.KeepAlive(x);
                                   static int Twice(int x) => x * 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidLocalFunctionInsideAccessorAndConstructorInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Holder
                           {
                               public Holder()
                               {
                                   Init();

                                   static void {|WD8101:Init|}() { }
                               }

                               public int Value
                               {
                                   get
                                   {
                                       Noop();
                                       return 1;

                                       static void {|WD8101:Noop|}() { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ExplicitInterfaceImplementationInCore_ReportsAtMethodName()
    {
        return VerifyAsync("""
                           public interface ISink
                           {
                               void Put(int value);
                           }

                           [Ward.FunctionalCore]
                           public sealed class Sink : ISink
                           {
                               void ISink.{|WD8101:Put|}(int value)
                               {
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_AbstractAndInterfaceMethodsInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IVisitor
                               {
                                   void {|WD8101:Visit|}(int value);
                               }

                               public abstract class Base
                               {
                                   public abstract void {|WD8101:Apply|}();

                                   public virtual void {|WD8101:Hook|}() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_OverrideOfVoidMethodSuchAsDisposeInCore_Reports()
    {
        return VerifyAsync("""
                           public abstract class Resource
                           {
                               public abstract void Release();
                           }

                           [Ward.FunctionalCore]
                           public sealed class Handle : Resource, System.IDisposable
                           {
                               public override void {|WD8101:Release|}() { }

                               public void {|WD8101:Dispose|}() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_AsyncVoidMethodInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Events
                           {
                               public static async void {|WD8101:OnClick|}() => await System.Threading.Tasks.Task.Yield();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_PartialMethodInCore_ReportsAtBothDeclarations()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Part
                           {
                               partial void {|WD8101:OnChanged|}();

                               partial void {|WD8101:OnChanged|}() { }

                               partial void {|WD8101:Declared|}();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMainInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Entry
                           {
                               public static void {|WD8101:Main|}() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidCompoundAssignmentAndIncrementOperatorsInCore_ReportsAtOperatorToken()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter
                           {
                               public int Value { get; private set; }

                               public void operator {|WD8101:+=|}(int amount) => Value += amount;

                               public void operator {|WD8101:++|}() => Value++;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodInTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public static class Inner
                               {
                                   public static void {|WD8101:Fire|}() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public static class Anywhere
                           {
                               public static void {|WD8101:Fire|}() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodsOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public sealed class Shell : System.IDisposable
                           {
                               public void Dispose() { }

                               public static async void OnClick() => await System.Threading.Tasks.Task.Yield();

                               public static int Run()
                               {
                                   Ignore();
                                   return 0;

                                   static void Ignore() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ValueReturningMethodsInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pure
                           {
                               public static int Add(int a, int b) => a + b;

                               public static (int, int) Swap((int A, int B) pair) => (pair.B, pair.A);

                               public static System.ValueTuple Unit() => default;

                               public static int Twice(int value)
                               {
                                   return Double(value);

                                   static int Double(int x) => x * 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidEventTypeBesideConstructorsAndAccessorsInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               private readonly int _value;

                               static Box() { }

                               public Box(int value) => _value = value;

                               ~Box() { }

                               public int Value
                               {
                                   get => _value;
                                   init => _value = value;
                               }

                               public int this[int index] => _value + index;

                               public event System.{|WD8101:EventHandler|}? Changed
                               {
                                   add { }
                                   remove { }
                               }

                               public static Box operator +(Box left, Box right) => new(left._value + right._value);

                               public static implicit operator int(Box box) => box._value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidDelegateDeclarationAndWrittenReturnTypes_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public delegate void {|WD8101:Notify|}(int value);

                               public static System.{|WD8101:Action|}<int> Make() => value => System.GC.KeepAlive(value);

                               public static {|WD8101:Notify|} MakeNotify() => static delegate(int value) { System.GC.KeepAlive(value); };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_CompilerGeneratedRecordMembersInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Circle(double Radius)
                           {
                               public double Area() => System.Math.PI * Radius * Radius;
                           }

                           [Ward.FunctionalCore]
                           public readonly record struct Point(int X, int Y);
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMembersOfExtensionBlockInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class TextExtensions
                           {
                               extension(string text)
                               {
                                   public void {|WD8101:Touch|}() => System.GC.KeepAlive(text);

                                   public static void {|WD8101:Reset|}() { }

                                   public int Size => text.Length;

                                   public int Count() => text.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_LocalFunctionsInLambdasOfInitializersBaseArgumentsAndQueriesInCore_Reports()
    {
        return VerifyAsync("""
                           using System.Linq;

                           public abstract record Seeded(int Seed);

                           [Ward.FunctionalCore]
                           public sealed record Initializers(int Value) : Seeded(Compute(() =>
                           {
                               Mark();
                               return Value;

                               static void {|WD8101:Mark|}() { }
                           }))
                           {
                               private static readonly System.Func<int, int> Twice = value =>
                               {
                                   Ignore(value);
                                   return value * 2;

                                   static void {|WD8101:Ignore|}(int x) => System.GC.KeepAlive(x);
                               };

                               public System.Func<int> Answer { get; } = () =>
                               {
                                   Skip();
                                   return 42;

                                   static void {|WD8101:Skip|}() { }
                               };

                               private static int Compute(System.Func<int> f) => f() + Twice(1);

                               public static int Query(int[] values)
                                   => (from v in values
                                       select new System.Func<int>(() =>
                                       {
                                           Note(v);
                                           return v;

                                           static void {|WD8101:Note|}(int x) => System.GC.KeepAlive(x);
                                       })()).Sum();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_LocalFunctionsInIteratorsAsyncNestedLambdasAndUnsafeCodeInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Shapes
                           {
                               public static System.Collections.Generic.IEnumerable<int> Numbers()
                               {
                                   Start();
                                   yield return 1;

                                   static void {|WD8101:Start|}() { }
                               }

                               public static async System.Threading.Tasks.Task<int> LoadAsync()
                               {
                                   await System.Threading.Tasks.Task.Yield();
                                   Done();
                                   return 1;

                                   static void {|WD8101:Done|}() { }
                               }

                               public static int Outer()
                               {
                                   return Middle();

                                   static int Middle()
                                   {
                                       Inner();
                                       return 1;

                                       static void {|WD8101:Inner|}() { }
                                   }
                               }

                               public static int Lambdas() => new System.Func<int>(() => new System.Func<int>(() =>
                               {
                                   Deep(1);
                                   return 2;

                                   static void {|WD8101:Deep|}<T>(T value) where T : notnull => System.GC.KeepAlive(value);
                               })())();

                               public static int Fire()
                               {
                                   Later();
                                   return 0;

                                   static async void {|WD8101:Later|}() => await System.Threading.Tasks.Task.Yield();
                               }

                               public static unsafe int Pointer(int* p)
                               {
                                   Clear(p);
                                   return *p;

                                   static void {|WD8101:Clear|}(int* q) => *q = 0;
                               }

                               public static int Native()
                               {
                                   Beep();
                                   return 0;

                                   [System.Runtime.InteropServices.DllImport("native")]
                                   static extern void {|WD8101:Beep|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_LocalFunctionsInsideFinalizerIndexerEventAccessorOperatorsAndInitInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Members
                           {
                               private readonly int _value;

                               static Members()
                               {
                                   Boot();

                                   static void {|WD8101:Boot|}() { }
                               }

                               ~Members()
                               {
                                   Cleanup();

                                   static void {|WD8101:Cleanup|}() { }
                               }

                               public int this[int index]
                               {
                                   get
                                   {
                                       Probe(index);
                                       return _value;

                                       static void {|WD8101:Probe|}(int i) => System.GC.KeepAlive(i);
                                   }
                               }

                               public event System.{|WD8101:EventHandler|}? Changed
                               {
                                   add
                                   {
                                       Watch(value);

                                       static void {|WD8101:Watch|}(object? h) => System.GC.KeepAlive(h);
                                   }
                                   remove { }
                               }

                               public static Members operator +(Members l, Members r)
                               {
                                   Sum();
                                   return l;

                                   static void {|WD8101:Sum|}() { }
                               }

                               public static explicit operator int(Members m)
                               {
                                   Convert();
                                   return m._value;

                                   static void {|WD8101:Convert|}() { }
                               }

                               public int Value
                               {
                                   get => _value;
                                   init
                                   {
                                       Check(value);
                                       _value = value;

                                       static void {|WD8101:Check|}(int v) => System.GC.KeepAlive(v);
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodsInRecordsStructsAndNestedInterfacesInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Pair(int Left, int Right)
                           {
                               public void {|WD8101:Deconstruct|}(out int sum) => sum = Left + Right;
                           }

                           [Ward.FunctionalCore]
                           public readonly record struct Money(decimal Amount)
                           {
                               public void {|WD8101:Audit|}() { }
                           }

                           [Ward.FunctionalCore]
                           public readonly struct Vector
                           {
                               public readonly void {|WD8101:Inspect|}() { }
                           }

                           [Ward.FunctionalCore]
                           public ref struct Cursor
                           {
                               public void {|WD8101:Clear|}() { }
                           }

                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IShape<TSelf> where TSelf : IShape<TSelf>
                               {
                                   static abstract void {|WD8101:Register|}();

                                   static virtual void {|WD8101:Reset|}() { }

                                   void {|WD8101:Draw|}() => Helper();

                                   private void {|WD8101:Helper|}() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_TopLevelInterfaceUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public interface IVisitor
                           {
                               void {|WD8101:Visit|}(int value);

                               int Count();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ExternConditionalNewSealedOverrideAndUnsafeMethodsInCore_Reports()
    {
        return VerifyAsync("""
                           public class ShellBase
                           {
                               public void Reset() { }

                               public virtual void Tick() { }
                           }

                           [Ward.FunctionalCore]
                           public class Natives : ShellBase
                           {
                               [System.Runtime.InteropServices.DllImport("native")]
                               private static extern void {|WD8101:Beep|}(int frequency);

                               [System.Diagnostics.Conditional("DEBUG")]
                               private static void {|WD8101:Trace|}(string message) => System.GC.KeepAlive(message);

                               public new void {|WD8101:Reset|}() { }

                               public sealed override void {|WD8101:Tick|}() { }

                               private static unsafe void {|WD8101:Zero|}(int* pointer) => *pointer = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_PartialMethodsWithAttributeOnAnotherPartInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Split
                           {
                               partial void {|WD8101:Changed|}(int value);

                               public partial void {|WD8101:Extended|}();
                           }

                           public sealed partial class Split
                           {
                               partial void {|WD8101:Changed|}(int value) => System.GC.KeepAlive(value);
                           }

                           public sealed partial class Split
                           {
                               public partial void {|WD8101:Extended|}() { }

                               public partial int Size { get; }

                               public partial int Size => 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_QualifiedAndAliasQualifiedExplicitInterfaceImplementationsInCore_Reports()
    {
        return VerifyAsync("""
                           using Sinks = Contracts;

                           namespace Contracts
                           {
                               public interface ISink<in T>
                               {
                                   void Put(T value);
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Sink : Contracts.ISink<int>, global::Contracts.ISink<string>, Sinks::ISink<long>
                           {
                               void Contracts.ISink<int>.{|WD8101:Put|}(int value) { }

                               void global::Contracts.ISink<string>.{|WD8101:Put|}(string value) { }

                               void Sinks::ISink<long>.{|WD8101:Put|}(long value) { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_CommentsLineBreaksAndVerbatimNameInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Layout
                           {
                               public static void
                                   /* name follows */ {|WD8101:Spread|} // trailing
                                   (int value) => System.GC.KeepAlive(value);

                               public static void {|WD8101:@event|}() { }

                               public static void /**/{|WD8101:Generic|}/**/<T>() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ExplicitCheckedAndDecrementOperatorsInCore_Reports()
    {
        return VerifyAsync("""
                           public interface IAccumulator
                           {
                               void operator +=(int amount);
                           }

                           [Ward.FunctionalCore]
                           public sealed class Accumulator : IAccumulator
                           {
                               public int Total { get; private set; }

                               void IAccumulator.operator {|WD8101:+=|}(int amount) => Total += amount;

                               public void operator {|WD8101:-=|}(int amount) => Total -= amount;

                               public void operator checked {|WD8101:-=|}(int amount) => Total = checked(Total - amount);

                               public void operator {|WD8101:--|}() => Total--;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodsInNestedGenericTypesInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Outer<T>
                           {
                               public sealed class Inner<TInner> where TInner : struct
                               {
                                   public void {|WD8101:Use|}<TValue>(T outer, TInner inner, TValue? value)
                                       where TValue : class => System.GC.KeepAlive((outer, inner, value));
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_CoreTypeNestedInShellType_Reports()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static void Print() { }

                               public static int Run()
                               {
                                   Local();
                                   return 0;

                                   static void Local() { }
                               }

                               [Ward.FunctionalCore]
                               public static class Core
                               {
                                   public static void {|WD8101:Fire|}() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_TypeDerivedFromCoreType_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract class CoreBase
                           {
                               public abstract int Value();
                           }

                           public sealed class Shell : CoreBase
                           {
                               public override int Value() => 1;

                               public void Print() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_GeneratedCodeInCore_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public static class Generated
                           {
                               public static void Fire() { }

                               public static int Run()
                               {
                                   Local();
                                   return 0;

                                   static void Local() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_PointerFunctionPointerAndValueDelegateReturnTypesInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static unsafe class Pointers
                           {
                               public static void* Raw(void* pointer) => pointer;

                               public static delegate*<void> Function(delegate*<void> pointer) => pointer;

                               public static System.Func<int> Make()
                               {
                                   return Local;

                                   static int Local() => 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_TypicalFunctionalCoreCode_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Pricing
                           {
                               public sealed record Item(string Name, decimal Price, int Quantity);

                               public static decimal Total(ImmutableArray<Item> items)
                               {
                                   var total = 0m;
                                   foreach (var item in items)
                                       total += item.Price * item.Quantity;
                                   return total;
                               }

                               public static ImmutableArray<string> Names(ImmutableArray<Item> items)
                                   => [.. from item in items where item.Quantity > 0 orderby item.Name select item.Name];

                               public static string Describe(Item item) => item switch
                               {
                                   { Quantity: 0 } => "none",
                                   { Price: > 100m } => "expensive",
                                   _ => "regular",
                               };

                               public static System.Collections.Generic.IEnumerable<int> Counts(ImmutableArray<Item> items)
                               {
                                   foreach (var item in items)
                                       yield return item.Quantity;
                               }

                               public static System.Func<int, int> Adder(int amount) => value => value + amount;

                               public static Item Restock(Item item, int amount)
                               {
                                   return item with { Quantity = Add(item.Quantity) };

                                   int Add(int quantity) => quantity + amount;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_MemberWithGeneratedCodeAttributeInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Tool
                           {
                               [System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                               public static void Fire() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_FileLocalTypeMarkedThroughAttributeAlias_Reports()
    {
        return VerifyAsync("""
                           using Core = Ward.FunctionalCoreAttribute;

                           [Core]
                           file static class Hidden
                           {
                               public static void {|WD8101:Fire|}() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMembersInUnionBodyNestedInCoreClass_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public void {|WD8101:Feed|}() { }

                                   public int Legs()
                                   {
                                       Count();
                                       return 4;

                                       static void {|WD8101:Count|}() { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodInTopLevelUnionUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public record Cat;
                           public record Dog;

                           public union Pet(Cat, Dog)
                           {
                               public void {|WD8101:Feed|}() { }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodInClassNestedInUnionBodyInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static class Keeper
                                   {
                                       public static void {|WD8101:Feed|}() { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_LocalFunctionsInInitializerAccessorAndOperatorOfUnionInNamespaceUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           namespace Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   private static readonly System.Func<int, int> Twice = value =>
                                   {
                                       Ignore(value);
                                       return value * 2;

                                       static void {|WD8101:Ignore|}(int x) => System.GC.KeepAlive(x);
                                   };

                                   public static int Size
                                   {
                                       get
                                       {
                                           Probe();
                                           return Twice(1);

                                           static void {|WD8101:Probe|}() { }
                                       }
                                   }

                                   public static Pet operator +(Pet left, Pet right)
                                   {
                                       Sum();
                                       return left;

                                       static void {|WD8101:Sum|}() { }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_RecordBaseArgumentAndNestedUnionInsideUnionBodyInCore_Reports()
    {
        return VerifyAsync("""
                           public abstract record Seeded(int Seed);

                           [Ward.FunctionalCore]
                           public static class Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public sealed record Tag(int Value) : Seeded(Compute(() =>
                                   {
                                       Mark();
                                       return Value;

                                       static void {|WD8101:Mark|}() { }
                                   }));

                                   public union Inner(Cat, Dog)
                                   {
                                       public void {|WD8101:Pat|}() { }
                                   }

                                   private static int Compute(System.Func<int> f) => f();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ValueReturningMembersInUnionBodyInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public int Legs()
                                   {
                                       return Count();

                                       static int Count() => 4;
                                   }

                                   public static class Keeper
                                   {
                                       public static int Feed() => 1;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMembersInUnionBodyOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public record Cat;
                           public record Dog;

                           public union Pet(Cat, Dog)
                           {
                               public void Feed() { }

                               public int Legs()
                               {
                                   Count();
                                   return 4;

                                   static void Count() { }
                               }

                               public static class Keeper
                               {
                                   public static void Feed() { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_DelegateDeclarationInAssemblyCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public delegate void {|WD8101:Observe|}(string text);
                           public delegate int Measure(System.{|WD8101:Action|} callback);
                           """);
    }

    [TestMethod]
    public Task WD8101_WrittenDelegateParameterIncludingAlias_Reports()
    {
        return VerifyAsync("""
                           using Notify = System.Action<int>;

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Measure({|WD8101:Notify|} callback, int count)
                               {
                                   callback(count);
                                   return count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_WrittenDelegateLocal_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Measure()
                               {
                                   global::System.{|WD8101:Action|} callback = static () => { };
                                   callback();
                                   return 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_WrittenDelegateField_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               private static readonly System.{|WD8101:Action|} Notify = static () => { }, Audit = static () => { };
                               public static int Measure() { Notify(); Audit(); return 1; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_WrittenDelegateProperty_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static System.{|WD8101:Action|} Callback { get; } = static () => { };

                               public static System.{|WD8101:Action|} Make => static delegate { };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_WrittenDelegateTypeArguments_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static ImmutableArray<{|WD8101:Action|}> Empty => [];

                               public static int Run() => Count<{|WD8101:Action|}>(static () => { });
                               private static int Count<T>(T item) => 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_WrittenDelegatesInTupleAndFunctionPointerTypes_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           using Notify = System.Action<int>;

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static (global::System.{|WD8101:Action|}?[], {|WD8101:Notify|}) Read(
                                   (global::System.{|WD8101:Action|}?[], {|WD8101:Notify|}) source) => source;

                               public static unsafe delegate*<{|WD8101:Notify|}, int> Pointer(
                                   delegate*<{|WD8101:Notify|}, int> pointer) => pointer;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidLambdaPassedToOutsideMember_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver { public static int With(Action action) { action(); return 1; } }

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Run() => Driver.With(static () {|WD8101:=>|} { });
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidAnonymousMethodPassedToOutsideMember_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver { public static int With(Action action) { action(); return 1; } }

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Run() => Driver.With(static {|WD8101:delegate|} { });
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidMethodGroupPassedToOutsideMember_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver
                           {
                               public static int With(Action action) { action(); return 1; }
                               public static void Notify<T>() { }
                           }

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Run() => Driver.With(Driver.{|WD8101:Notify|}<int>);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_NaturalVoidDelegateTypeInVarLocal_Reports()
    {
        return VerifyAsync("""
                           public static class Driver { public static void Notify(int value) { } }

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Run()
                               {
                                   var callback = static (int _) {|WD8101:=>|} { };
                                   var reporting = Driver.{|WD8101:Notify|};
                                   callback(1);
                                   reporting(2);
                                   return 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_LambdaBranchesWithWrittenDelegateTarget_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static {|WD8101:Action|} Choose(bool first) => first
                                   ? static () => { }
                                   : static delegate { };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidDelegateArgumentBoundToWrittenCoreParameter_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Run() => With(static () => { });
                               private static int With({|WD8101:Action|} callback) { callback(); return 1; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ExplicitDelegateConversionOutsideWrittenPositions_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver { public static void Notify() { } }

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public static int Run()
                               {
                                   var cast = (Action)Driver.Notify;
                                   var constructed = new Action(Driver.Notify);
                                   cast();
                                   constructed();
                                   return 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_VoidDelegateAndItsUsesOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver
                           {
                               public delegate void Notice(int number);
                               public static Action Get() => static () => { };
                               public static Notice Create() => static delegate { };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_ValueReturningDelegateDeclarationAndConversions_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver
                           {
                               public static int With(Func<int> f) => f();
                               public static int One() => 1;
                           }

                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public delegate int Next();
                               public static Next Explicit() => static () => 2;

                               public static int Run()
                               {
                                   var inferred = static () => 3;
                                   return inferred() + Driver.With(static delegate { return 3; }) + Driver.With(Driver.One);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_DelegateDeclarationAndConversionsInUnionBody_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public static class Driver { public static int With(Action callback) { callback(); return 0; } }

                           [Ward.FunctionalCore]
                           public static class Zoo
                           {
                               public sealed record Cat;
                               public sealed record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public delegate void {|WD8101:Notify|}();
                                   public static {|WD8101:Notify|} Callback() => static () => { };
                                   public static int Run() => Driver.With(static () {|WD8101:=>|} { });
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_DelegateDeclarationWithOwnMarker_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public delegate void {|WD8101:Observe|}(string text);

                           [Ward.FunctionalCore]
                           public delegate int Measure(System.{|WD8101:Action|} callback);
                           """);
    }

    [TestMethod]
    public Task WD8101_PrimaryConstructorAndFieldLikeEventDelegateTypes_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Callbacks({|WD8101:Action|} initial)
                           {
                               public event {|WD8101:Action|} Changed = initial;

                               public int Count() { Changed(); return 1; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_EventAndPropertyAccessorValueHasWrittenType_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Callbacks
                           {
                               public event {|WD8101:Action|} Changed
                               {
                                   add { value = static () => { }; value(); }
                                   remove { }
                               }

                               public {|WD8101:Action|} Callback
                               {
                                   set { value = static () => { }; value(); }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_DelegateTypeWrittenAfterHiddenLines_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Hooks
                           {
                           #line hidden
                               public static readonly System.
                           #line default
                                   {|WD8101:Action|} Run = null!;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8101_DelegateTypeWrittenInHiddenLines_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Hooks
                           {
                           #line hidden
                               public static readonly System.Action Run = null!;
                           #line default
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8101", source, testContext.CancellationToken);
    }
}
