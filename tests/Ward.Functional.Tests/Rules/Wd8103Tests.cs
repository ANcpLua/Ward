using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8103Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8103_RefParameterOnMethodInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Counter
                           {
                               public static int Increment(ref int {|WD8103:value|}) => ++value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_OutParameterOnMethodInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Splitter
                           {
                               public static int Split(int value, out int {|WD8103:remainder|})
                               {
                                   remainder = value % 2;
                                   return value / 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_HandWrittenTryParseOutParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Age(int Years)
                           {
                               public static bool TryParse(string text, out Age? {|WD8103:age|})
                               {
                                   age = int.TryParse(text, out var years) ? new Age(years) : null;
                                   return age is not null;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_HandWrittenDeconstruct_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Point(int x, int y)
                           {
                               public int X { get; } = x;

                               public int Y { get; } = y;

                               public void Deconstruct(out int {|WD8103:x|}, out int {|WD8103:y|})
                               {
                                   x = X;
                                   y = Y;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_HandWrittenDeconstructOnRecord_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Range(int Low, int High)
                           {
                               public void Deconstruct(out int {|WD8103:width|}) => width = High - Low;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_CompilerGeneratedRecordDeconstruct_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Circle(double Radius);

                           [Ward.FunctionalCore]
                           public readonly record struct Size(int Width, int Height);

                           [Ward.FunctionalCore]
                           public static class Areas
                           {
                               public static int Area(Size size)
                               {
                                   var (width, height) = size;
                                   return width * height;
                               }

                               public static double Diameter(Circle circle)
                               {
                                   circle.Deconstruct(out var radius);
                                   return radius * 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefAndOutOnConstructor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Holder
                           {
                               public Holder(ref int {|WD8103:seed|}, out bool {|WD8103:created|})
                               {
                                   Value = seed;
                                   created = true;
                               }

                               public int Value { get; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterOnPrimaryConstructor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Seeded(ref int {|WD8103:seed|})
                           {
                               public int Value { get; } = seed;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LocalFunctionParameters_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sums
                           {
                               public static int Sum(int a, int b)
                               {
                                   Add(a, b, out var result);
                                   return result;

                                   static void Add(int left, int right, out int {|WD8103:sum|}) => sum = left + right;
                               }

                               public static int Twice(int value)
                               {
                                   Double(ref value);
                                   return value;

                                   static void Double(ref int {|WD8103:number|}) => number *= 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LambdaWithExplicitModifiers_Reports()
    {
        return VerifyAsync("""
                           public delegate int Bump(ref int value);

                           public delegate bool Probe(string text, out int value);

                           [Ward.FunctionalCore]
                           public static class Lambdas
                           {
                               public static Bump Typed() => (ref int {|WD8103:value|}) => ++value;

                               public static Probe Untyped() => (text, out {|WD8103:value|}) => int.TryParse(text, out value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LambdaWithImplicitRefFromDelegateType_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Lambdas
                           {
                               public static System.Func<int, int> Typed() => value => value + 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_DelegateDeclarationNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Callbacks
                           {
                               public delegate void Update(ref int {|WD8103:state|});

                               public delegate bool TryGet(string key, out string {|WD8103:value|});
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_DelegateDeclarationUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public delegate void Update(ref int {|WD8103:state|});
                           """);
    }

    [TestMethod]
    public Task WD8103_DelegateDeclarationOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public delegate void Update(ref int state);

                           [Ward.FunctionalCore]
                           public static class Uses
                           {
                               public static int Identity(int value) => value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_ExtensionMethodRefReceiver_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class IntExtensions
                           {
                               public static void Reset(this ref int {|WD8103:value|}) => value = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_ExtensionBlockRefReceiver_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class IntExtensions
                           {
                               extension(ref int {|WD8103:value|})
                               {
                                   public void Reset() => value = 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_PartialMethodReportsDefinitionAndImplementation_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static partial class Parts
                           {
                               public static partial bool Read(string text, out int {|WD8103:value|});

                               public static partial bool Read(string text, out int {|WD8103:value|}) => int.TryParse(text, out value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_AbstractInterfaceAndOverrideMembers_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IReader
                               {
                                   bool Read(out int {|WD8103:value|});
                               }

                               public abstract class Base
                               {
                                   public abstract void Fill(ref int {|WD8103:value|});
                               }

                               public sealed class Derived : Base
                               {
                                   public override void Fill(ref int {|WD8103:value|}) => value = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_ScopedRefParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Spans
                           {
                               public static int Peek(scoped ref System.Span<int> {|WD8103:span|}) => span[0];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterInStructAndTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public readonly struct Inner
                               {
                                   public static void Swap(ref int {|WD8103:a|}, ref int {|WD8103:b|}) => (a, b) = (b, a);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public static class Anywhere
                           {
                               public static void Clear(out int {|WD8103:value|}) => value = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefAndOutOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static int Increment(ref int value) => ++value;

                               public static void Clear(out int value) => value = 0;

                               public static void Run()
                               {
                                   var number = 1;
                                   Local(ref number);

                                   static void Local(ref int x) => x++;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_InAndRefReadonlyParameters_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Readers
                           {
                               public static int First(in System.ValueTuple<int, int> pair) => pair.Item1;

                               public static int Second(ref readonly System.ValueTuple<int, int> pair) => pair.Item2;

                               public static int Local(int value)
                               {
                                   return Read(in value);

                                   static int Read(in int x) => x;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_InParametersOnOperatorAndIndexer_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly record struct Money(decimal Amount)
                           {
                               public static Money operator +(in Money left, in Money right) => new(left.Amount + right.Amount);

                               public decimal this[in int factor] => Amount * factor;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_OutArgumentAndRefReturnAndRefLocal_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Callers
                           {
                               public static int ParseOrZero(string text) => int.TryParse(text, out var value) ? value : 0;

                               public static ref readonly int FirstOf(int[] values) => ref values[0];

                               public static int Copy(int[] values)
                               {
                                   ref readonly var first = ref values[0];
                                   return first;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_FunctionPointerRefParameterHasNoName_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static unsafe class Pointers
                           {
                               public static int Call(delegate*<in int, int> function, int value) => function(in value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_ValueParametersAndParams_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Plain
                           {
                               public static int Sum(int first, params int[] rest) => first + rest.Length;

                               public static System.Func<int, int, int> Adder() => (int a, int b) => a + b;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_MethodInUnannotatedPartialPart_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static partial class Split
                           {
                           }

                           public static partial class Split
                           {
                               public static void Clear(out int {|WD8103:value|}) => value = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_CoreTypeNestedInShellType_Reports()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static void Outside(ref int value) => value++;

                               [Ward.FunctionalCore]
                               public static class Core
                               {
                                   public static void Inside(ref int {|WD8103:value|}) => value++;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterInGeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public static class Generated
                           {
                               public static void Clear(out int value) => value = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LambdaAndAnonymousMethodInInitializers_Reports()
    {
        return VerifyAsync("""
                           public delegate int Bump(ref int value);

                           [Ward.FunctionalCore]
                           public sealed class Bumps
                           {
                               private static readonly Bump Field = (ref int {|WD8103:a|}) => ++a;

                               public static Bump Property { get; } = (ref int {|WD8103:b|}) => ++b;

                               public Bump Instance => delegate (ref int {|WD8103:c|}) { return ++c; };

                               public static Bump FromField() => Field;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LambdaWithNaturalDelegateType_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Natural
                           {
                               public static int Twice(int seed)
                               {
                                   var bump = (ref int {|WD8103:x|}) => x *= 2;
                                   bump(ref seed);
                                   return seed;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_DeeplyNestedLambdaAndSwitchArm_Reports()
    {
        return VerifyAsync("""
                           public delegate int Bump(ref int value);

                           [Ward.FunctionalCore]
                           public static class Nested
                           {
                               public static System.Func<System.Func<Bump>> Make() => () => () => (ref int {|WD8103:v|}) => ++v;

                               public static Bump Pick(bool twice) => twice switch
                               {
                                   true => (ref int {|WD8103:t|}) => t *= 2,
                                   false => static (ref int {|WD8103:f|}) => ++f,
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LambdaInConstructorInitializerArguments_Reports()
    {
        return VerifyAsync("""
                           public delegate int Bump(ref int value);

                           public abstract class Base(Bump bump)
                           {
                               public Bump Bump { get; } = bump;
                           }

                           [Ward.FunctionalCore]
                           public static class Holders
                           {
                               public sealed class Primary() : Base((ref int {|WD8103:x|}) => ++x);

                               public sealed class Classic : Base
                               {
                                   public Classic() : base((ref int {|WD8103:y|}) => ++y)
                                   {
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_DiscardLambdaParameters_Reports()
    {
        return VerifyAsync("""
                           public delegate int Pick(ref int first, ref int second);

                           [Ward.FunctionalCore]
                           public static class Discards
                           {
                               public static Pick Zero() => (ref int {|WD8103:_|}, ref int {|WD8103:_|}) => 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_SpanIsNameOnlyWithAttributesCommentsAndVerbatimName_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Names
                           {
                               public static void Fill(
                                   [System.Diagnostics.CodeAnalysis.NotNull] /* before */ out
                                   // between
                                   string? {|WD8103:@event|} /* after */)
                                   => @event = "";

                               public static void Reset(ref this int {|WD8103:value|}) => value = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_GenericRefAndOutParameters_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Box<T>(T Value)
                           {
                               public bool TryMap<TResult>(System.Func<T, TResult?> map, out TResult? {|WD8103:result|})
                                   where TResult : class
                               {
                                   result = map(Value);
                                   return result is not null;
                               }

                               public static void Swap(ref Box<T> {|WD8103:left|}, ref Box<T> {|WD8103:right|})
                                   => (left, right) = (right, left);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_ImplementingBclInterfaceOutParameter_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Diagnostics.CodeAnalysis;

                           [Ward.FunctionalCore]
                           public sealed record Age(int Years) : IParsable<Age>
                           {
                               public static Age Parse(string s, IFormatProvider? provider) => new(int.Parse(s, provider));

                               static bool IParsable<Age>.TryParse(
                                   [NotNullWhen(true)] string? s,
                                   IFormatProvider? provider,
                                   [MaybeNullWhen(false)] out Age {|WD8103:result|})
                               {
                                   result = int.TryParse(s, provider, out var years) ? new Age(years) : null;
                                   return result is not null;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_StaticAbstractVirtualAndDefaultInterfaceMembers_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Contracts
                           {
                               public interface IParser<TSelf>
                                   where TSelf : IParser<TSelf>
                               {
                                   static abstract bool TryParse(string text, out TSelf {|WD8103:value|});

                                   static virtual void Reset(ref TSelf {|WD8103:value|})
                                   {
                                   }

                                   bool Count(out int {|WD8103:count|})
                                   {
                                       count = 0;
                                       return true;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_ExternMethodAndExternLocalFunction_Reports()
    {
        return VerifyAsync("""
                           using System.Runtime.InteropServices;

                           [Ward.FunctionalCore]
                           public static class Native
                           {
                               [DllImport("native")]
                               public static extern int Read(out int {|WD8103:value|});

                               public static int Call()
                               {
                                   var x = 0;
                                   return Local(ref x);

                                   [DllImport("native")]
                                   static extern int Local(ref int {|WD8103:value|});
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_LocalFunctionsInIteratorAndAsyncMethods_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public static class Flows
                           {
                               public static IEnumerable<int> Halves(int[] values)
                               {
                                   foreach (var value in values)
                                   {
                                       if (TryHalf(value, out var half))
                                           yield return half;
                                   }

                                   static bool TryHalf(int value, out int {|WD8103:half|})
                                   {
                                       half = value / 2;
                                       return value % 2 == 0;
                                   }
                               }

                               public static async Task<int> LaterAsync(int seed)
                               {
                                   await Task.Yield();
                                   return Bump(ref seed);

                                   static int Bump(ref int {|WD8103:x|}) => ++x;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_PointerTypedRefAndOutParameters_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static unsafe class Pointers
                           {
                               public static void Advance(ref int* {|WD8103:pointer|}) => pointer++;

                               public static void Clear(out byte* {|WD8103:pointer|}) => pointer = null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_PartialConstructorReportsBothParts_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Holder
                           {
                               public partial Holder(ref int {|WD8103:seed|});

                               public partial Holder(ref int {|WD8103:seed|}) => Value = seed;

                               public int Value { get; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterOnStructPrimaryConstructor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly struct Seeded(ref int {|WD8103:seed|})
                           {
                               public int Value { get; } = seed;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_InAndRefReadonlyOnLambdasDelegatesAndRecords_NoReport()
    {
        return VerifyAsync("""
                           public delegate int Reader(in int value);

                           [Ward.FunctionalCore]
                           public static class Readers
                           {
                               public delegate int Peek(ref readonly int value);

                               public readonly record struct Pair(in int Left, int Right);

                               public static Reader Read() => (in int value) => value;

                               public static Peek Look() => (ref readonly int value) => value;

                               public static int Length(scoped in System.ReadOnlySpan<int> span) => span.Length;

                               public static int Extend(this in Pair pair) => pair.Left + pair.Right;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_FunctionalCoreWithOutArgumentsAndRefLocals_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Inventory
                           {
                               public sealed record Item(string Name, int Quantity);

                               public static ImmutableArray<Item> Restock(ImmutableArray<Item> items, ImmutableDictionary<string, int> deliveries)
                                   => [.. items.Select(item => deliveries.TryGetValue(item.Name, out var extra)
                                       ? item with { Quantity = item.Quantity + extra }
                                       : item)];

                               public static int Total(System.ReadOnlySpan<int> quantities)
                               {
                                   var total = 0;
                                   foreach (ref readonly var quantity in quantities)
                                       total += quantity;
                                   return total;
                               }

                               public static string Describe(Item item) => item switch
                               {
                                   { Quantity: 0 } => $"{item.Name}: out of stock",
                                   var (name, quantity) => $"{name}: {quantity}",
                               };

                               public static int Sum(ImmutableArray<Item> items)
                                   => (from item in items where item.Quantity > 0 select item.Quantity).Sum();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterOnRecordExplicitConstructor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Seeded(int Seed)
                           {
                               public Seeded(ref int {|WD8103:seed|}, bool consume)
                                   : this(seed)
                               {
                                   if (consume)
                                       seed = 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_UnnamedAndInExtensionReceivers_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class IntExtensions
                           {
                               extension(int)
                               {
                                   public static int Zero() => 0;
                               }

                               extension(in int value)
                               {
                                   public int Twice() => value * 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_RefParameterInGeneratedCodeAttributedType_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Mixed
                           {
                               [System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                               public static class Generated
                               {
                                   public static void Clear(out int value) => value = 0;
                               }

                               public static class Written
                               {
                                   public static void Clear(out int {|WD8103:value|}) => value = 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_CustomUnionTryGetValueCaseAccessor_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Runtime.CompilerServices;

                           [Ward.FunctionalCore]
                           [Union]
                           public readonly struct Quantity : IUnion
                           {
                               private readonly int _number;
                               private readonly string? _text;

                               public Quantity(int? number) => _number = number ?? 0;
                               public Quantity(string text) => _text = text;
                               public object Value => _text is null ? (object)_number : _text;

                               public bool TryGetValue(out int value)
                               {
                                   value = _number;
                                   return _text is null;
                               }

                               public bool TryGetValue(out string value)
                               {
                                   value = _text ?? string.Empty;
                                   return _text is not null;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8103_NonUnionOrNonCaseTryGetValue_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Runtime.CompilerServices;

                           [Ward.FunctionalCore]
                           public readonly struct PlainBox(int number)
                           {
                               public bool TryGetValue(out int {|WD8103:value|})
                               {
                                   value = number;
                                   return true;
                               }
                           }

                           [Ward.FunctionalCore]
                           [Union]
                           public readonly struct Choice : IUnion
                           {
                               private readonly int _number;

                               public Choice(int number) => _number = number;
                               public object Value => _number;

                               public bool TryGetValue(out double {|WD8103:value|})
                               {
                                   value = _number;
                                   return true;
                               }

                               private bool TryGetValue(out int {|WD8103:value|})
                               {
                                   value = _number;
                                   return true;
                               }
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8103", source, testContext.CancellationToken);
    }
}