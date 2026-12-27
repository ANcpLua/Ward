using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8201Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8201_InstanceFieldInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter
                           {
                               private int {|WD8201:_count|};
                               public string {|WD8201:Name|} = "counter";

                               public int Next() => _count + Name.Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_EachOfSeveralDeclaratorsInOneDeclaration_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Point
                           {
                               public int {|WD8201:X|}, {|WD8201:Y|} = 1, {|WD8201:Z|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_StaticField_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Cache
                           {
                               private static int {|WD8201:_hits|};
                               public static string? {|WD8201:Last|} = null;

                               public static int Hits() => _hits;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_StructAndRecordStructFields_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public struct Money
                           {
                               public decimal {|WD8201:Amount|};
                               private static int {|WD8201:_created|};
                           }

                           [Ward.FunctionalCore]
                           public record struct Range(int Start)
                           {
                               public int {|WD8201:End|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldInRecordClass_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Person(string Name)
                           {
                               public int {|WD8201:Age|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_VolatileField_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Flag
                           {
                               private volatile bool {|WD8201:_set|};

                               public bool IsSet() => _set;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldLikeEventHasMutableBackingField_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Button
                           {
                               public event System.Action? Clicked, Pressed;
                               public static event System.EventHandler? Created;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_RefFieldWithReadonlyReferentIsReassignable_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public ref struct Cursor
                           {
                               public ref readonly int {|WD8201:Current|};
                               public ref int {|WD8201:Target|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FixedSizeBuffer_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public unsafe struct Packet
                           {
                               public fixed byte {|WD8201:Data|}[4];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldInPartialTypeAnnotatedOnOtherPart_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Ledger;

                           public sealed partial class Ledger
                           {
                               private int {|WD8201:_balance|};

                               public int Balance() => _balance;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldInTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public sealed class Inner
                               {
                                   public int {|WD8201:Value|};

                                   public struct Deeper
                                   {
                                       public int {|WD8201:Depth|};
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public sealed class Anywhere
                           {
                               public int {|WD8201:Value|};
                           }

                           public interface IDefaults
                           {
                               static int {|WD8201:Seed|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_MutableFieldsOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public sealed class Shell
                           {
                               private int _count;
                               public static string? Last;
                               private volatile bool _set;
                               public event System.Action? Clicked;

                               public int Count() => _count + (_set ? 1 : 0);
                           }

                           public struct Mutable
                           {
                               public int Value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_ReadonlyAndConstFields_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Settings
                           {
                               public const int Limit = 10;
                               private const string A = "a", B = "b";
                               private readonly int _value;
                               public static readonly string Name = A + B;
                               private readonly int _x = 1, _y = 2;

                               public Settings(int value) => _value = value;

                               public int Sum() => _value + _x + _y + Limit;
                           }

                           [Ward.FunctionalCore]
                           public readonly struct Money(decimal amount)
                           {
                               public readonly decimal Amount = amount;
                           }

                           [Ward.FunctionalCore]
                           public ref struct Cursor(ref int target)
                           {
                               public readonly ref int Target = ref target;
                               public readonly ref readonly int Current = ref target;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_CompilerGeneratedBackingFields_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Circle(double Radius)
                           {
                               public string Label { get; init; } = "";
                               public int Rank { get; } = 1;
                               public int Kept { get => field; init => field = value * 2; }
                           }

                           [Ward.FunctionalCore]
                           public readonly record struct Point(int X, int Y);

                           [Ward.FunctionalCore]
                           public record struct Size(int Width, int Height);

                           [Ward.FunctionalCore]
                           public sealed class Area(int width)
                           {
                               public int Width => width;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_EnumMembersAreConst_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Colors
                           {
                               public enum Color { Red, Green = 2, Blue }

                               public static Color Default() => Color.Red;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_EventsWithoutBackingField_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract class Source
                           {
                               public abstract event System.Action? Changed;

                               public event System.Action? Explicit
                               {
                                   add { }
                                   remove { }
                               }

                               public interface ISink
                               {
                                   event System.Action? Received;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed partial class Feed
                           {
                               public partial event System.Action? Updated;

                               public partial event System.Action? Updated
                               {
                                   add { }
                                   remove { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_LocalVariablesInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sums
                           {
                               public static int Total(int[] values)
                               {
                                   var total = 0;
                                   int a = 1, b = 2;
                                   foreach (var value in values)
                                       total += value;

                                   return total + a + b;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_GeneratedCodeInCore_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public sealed class Generated
                           {
                               public int Value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_SpanIsIdentifierDespiteAttributesCommentsAndLineBreaks_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Annotated
                           {
                               [System.NonSerialized]
                               public global::System.Int32
                                   /* the count */ {|WD8201:Count|} /* trailing */;

                               public int {|WD8201:@event|};

                               public System.Collections.Generic.List<int>? {|WD8201:Items|} = new() { 1, 2 };

                               public System.Func<int, int> {|WD8201:Twice|} = x =>
                               {
                                   var local = x;
                                   return local * 2;
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_RequiredNewProtectedInternalAndThreadStaticModifiers_Reports()
    {
        return VerifyAsync("""
                           public class Base
                           {
                               public int Shadowed;
                           }

                           [Ward.FunctionalCore]
                           public class Derived : Base
                           {
                               public required int {|WD8201:Id|};
                               public new int {|WD8201:Shadowed|};
                               protected internal static int {|WD8201:Shared|};
                               [System.ThreadStatic] private static int {|WD8201:_perThread|};
                               private static volatile int {|WD8201:_flag|};

                               public static int Read() => _perThread + _flag;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldsInGenericTypes_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Box<T>
                               where T : notnull
                           {
                               public T {|WD8201:Value|} = default!;
                               public static Box<T>? {|WD8201:Empty|};

                               public sealed class Slot<TKey>
                                   where TKey : notnull
                               {
                                   public System.Collections.Generic.Dictionary<TKey, T>? {|WD8201:Map|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PointerFunctionPointerAndRefStructFields_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public unsafe struct Native
                           {
                               public int* {|WD8201:Pointer|};
                               public delegate*<int, int> {|WD8201:Callback|};
                               public readonly int* Fixed;
                           }

                           [Ward.FunctionalCore]
                           public ref struct Window
                           {
                               public int {|WD8201:Length|};
                               public static int {|WD8201:Instances|};
                               public readonly int Start;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_TupleTypedFieldReportsOnlyFieldName_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Pairs
                           {
                               public (int Left, int Right) {|WD8201:Pair|};
                               public readonly (string Key, int Count) Entry = ("a", 1);

                               public int Sum() => Pair.Left + Pair.Right + Entry.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldMatchingPositionalRecordParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Person(string Name, int Age)
                           {
                               public string {|WD8201:Name|} = Name;
                               public readonly int Age = Age;
                           }

                           [Ward.FunctionalCore]
                           public readonly record struct Point(int X)
                           {
                               public readonly int X = X;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldInitializedFromPrimaryConstructorParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Account(decimal opening)
                           {
                               private decimal {|WD8201:_balance|} = opening;

                               public decimal Balance() => _balance;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldsInNamespacesFileLocalAndNestedRecords_Reports()
    {
        return VerifyAsync("""
                           namespace App.Domain
                           {
                               [Ward.FunctionalCore]
                               file sealed class Hidden
                               {
                                   public int {|WD8201:Value|};
                               }

                               [Ward.FunctionalCore]
                               public sealed record class Order(int Id)
                               {
                                   private static int {|WD8201:_next|};

                                   public sealed record Line(string Sku)
                                   {
                                       public decimal {|WD8201:Price|};
                                   }

                                   public record struct Tag(string Text)
                                   {
                                       public int {|WD8201:Weight|};
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldLikeEventsWithInitializerOverrideAndInInterface_NoReport()
    {
        return VerifyAsync("""
                           public abstract class Notifier
                           {
                               public abstract event System.Action? Changed;
                           }

                           [Ward.FunctionalCore]
                           public class Concrete : Notifier
                           {
                               public override event System.Action? Changed;
                               public virtual event System.Action Started = delegate { };
                           }

                           [Ward.FunctionalCore]
                           public struct Signal
                           {
                               public event System.Action? Fired;
                           }

                           [Ward.FunctionalCore]
                           public static class Hub
                           {
                               public interface IBus
                               {
                                   static event System.Action? Published;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_FieldLikeEventIsNotAField_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Publisher
                           {
                               private readonly int _id = 1;

                               public event EventHandler? Changed;

                               public static event Action? Reset;

                               public int Id => _id;

                               public bool HasSubscribers => Changed is not null || Reset is not null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_DelegateFieldBesideFieldLikeEvent_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Timer
                           {
                               public System.Action? {|WD8201:OnTick|};
                               public static System.EventHandler? {|WD8201:OnReset|}, {|WD8201:OnStop|};

                               public event System.Action? Ticked;
                               public static event System.EventHandler? Reset;
                           }

                           [Ward.FunctionalCore]
                           public struct Pulse
                           {
                               public System.Action? {|WD8201:Handler|};
                               public event System.Action? Fired;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_HandwrittenEventBackingField_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Store
                           {
                               private System.EventHandler? {|WD8201:_changed|};

                               public event System.EventHandler? Changed
                               {
                                   add => _changed += value;
                                   remove => _changed -= value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_ReadonlyDelegateFieldBesideFieldLikeEvent_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Relay
                           {
                               private readonly System.Action _noop = () => { };
                               public static readonly System.EventHandler? Empty = null;

                               public event System.Action? Forwarded;
                               public static event System.EventHandler? Closed;

                               public void Run() => _noop();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_ExternFieldLikeEvent_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Interop
                           {
                               public static extern event System.Action? Raised;
                               public extern event System.Action? Changed;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenByAMember_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Ticker(int {|WD8201:start|})
                           {
                               public int Next() => ++start;
                           }

                           [Ward.FunctionalCore]
                           public struct Step(int {|WD8201:size|})
                           {
                               public int Grow() => size += 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_EveryKindOfWriteToPrimaryConstructorParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Writes(
                               int {|WD8201:simple|},
                               int {|WD8201:compound|},
                               string? {|WD8201:coalesce|},
                               int {|WD8201:prefix|},
                               int {|WD8201:postfix|},
                               int {|WD8201:left|},
                               int {|WD8201:right|},
                               int {|WD8201:parsed|},
                               int {|WD8201:swapped|},
                               int onlyRead)
                           {
                               public int Simple() => simple = 1;

                               public int Compound() => compound *= 2;

                               public string Coalesce() => coalesce ??= "x";

                               public int Prefix() => --prefix;

                               public int Postfix() => postfix++;

                               public int Deconstruct()
                               {
                                   (left, (right, _)) = (1, (2, 3));
                                   return left + right;
                               }

                               public bool Parse(string text) => int.TryParse(text, out parsed);

                               public int Swap(ref int other)
                               {
                                   System.Threading.Interlocked.Exchange(ref swapped, other);
                                   return swapped + onlyRead;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenManyTimesReportedOnce_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter(int {|WD8201:count|}, string name)
                           {
                               public int Next() => ++count;

                               public int Previous() => --count;

                               public int Reset()
                               {
                                   count = 0;
                                   count += 1;
                                   return count;
                               }

                               public string Name => name;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenInAccessorsOperatorsAndFinalizer_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Members(int {|WD8201:getter|}, int {|WD8201:setter|}, int {|WD8201:indexer|}, int {|WD8201:operand|}, int {|WD8201:handler|}, int {|WD8201:last|})
                           {
                               public int Get => ++getter;

                               public int Set { get => setter; init => setter = value; }

                               public int this[int i] { get { indexer += i; return indexer; } }

                               public static int operator +(Members m, int i) => m.Add(i);

                               public event System.Action? Changed { add => handler++; remove => handler--; }

                               private int Add(int i) => operand += i;

                               ~Members() => last = 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenInLambdaOrLocalFunction_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class InitLambda(int {|WD8201:count|})
                           {
                               public Func<int> Next { get; } = () => ++count;
                           }

                           [Ward.FunctionalCore]
                           public sealed class FieldLambda(int {|WD8201:count|})
                           {
                               private readonly Func<int> _next = () => count++;

                               public int Next() => _next();
                           }

                           [Ward.FunctionalCore]
                           public sealed class LocalFunction(int {|WD8201:count|})
                           {
                               public int Next()
                               {
                                   return Bump();

                                   int Bump() => ++count;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class MethodLambda(int {|WD8201:count|})
                           {
                               public Func<int> Next() => () => count += 2;
                           }

                           public abstract class Base(Func<int> next)
                           {
                               public int Next() => next();
                           }

                           [Ward.FunctionalCore]
                           public sealed class BaseLambda(int {|WD8201:count|}) : Base(() => ++count);
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterInGenericPartialNestedAndAssemblyCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public sealed class Box<T>(T {|WD8201:value|})
                               {
                                   public T Swap(T next)
                                   {
                                       var old = value;
                                       value = next;
                                       return old;
                                   }
                               }
                           }

                           [Ward.FunctionalCore]
                           public partial class Split;

                           public partial class Split(int {|WD8201:count|})
                           {
                               public int Next() => ++count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public readonly struct Reader(int start)
                           {
                               public int Start => start;
                           }

                           public struct Cursor(int {|WD8201:position|})
                           {
                               public int Advance() => position++;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenOnlyDuringConstruction_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Normalized(string? name, int low, int high)
                           {
                               public string Name { get; } = (name ??= "anonymous").Trim();
                               public int Low { get; } = low > high ? low = high : low;
                               public int High { get; } = high;
                           }

                           [Ward.FunctionalCore]
                           public sealed class WrittenInInitializer(int count)
                           {
                               private readonly int _first = count++;
                               public int Sum => _first + count;
                           }

                           public abstract class Base(int value)
                           {
                               public int Value => value;
                           }

                           [Ward.FunctionalCore]
                           public sealed class BaseArgument(int count) : Base(count++ + (count = 2))
                           {
                               public int Count => count;
                           }

                           [Ward.FunctionalCore]
                           public sealed class OutInInitializer(string text, int parsed)
                           {
                               public bool Ok { get; } = int.TryParse(text, out parsed);
                               public int Parsed => parsed;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterOnlyReadOrShadowed_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class InvoiceNumbers(int last)
                           {
                               public int Last => last;

                               public InvoiceNumbers Next() => new(last + 1);

                               public int Shadow(int last) => ++last;

                               public int Local()
                               {
                                   var copy = last;
                                   copy++;
                                   return copy;
                               }

                               public string Name() => nameof(last);

                               public int Passed() => Read(in last) + Plain(last);

                               private static int Read(in int value) => value;

                               private static int Plain(int value) => ++value;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Holder(System.Text.StringBuilder builder)
                           {
                               public int Append() => builder.Append('x').Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenInRecordOrOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Named(int Start)
                           {
                               public int Start { get; set; } = Start;

                               public int Next() => ++Start;
                           }

                           [Ward.FunctionalCore]
                           public record struct Point(int x)
                           {
                               public int Move() => x += 1;
                           }

                           public sealed class Shell(int count)
                           {
                               public int Next() => ++count;
                           }

                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public static int Run() => new Inner(1).Next();
                           }

                           public sealed class Inner(int count)
                           {
                               public int Next() => ++count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_ClosuresQueriesAnonymousTypesAndLocalConstsInCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Pipeline
                           {
                               private static readonly System.Func<int, int> Twice = x => x * 2;

                               public static int[] Run(int[] values)
                               {
                                   var offset = 1;
                                   System.Func<int, int> shift = x => x + offset;
                                   var query = from v in values
                                               let doubled = Twice(v)
                                               where doubled > offset
                                               select new { Value = shift(doubled), Original = v };

                                   return query.Select(item => Local(item.Value)).ToArray();

                                   static int Local(int y)
                                   {
                                       const int step = 2;
                                       var acc = y;
                                       acc += step;
                                       return acc;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_BackingFieldsOfSettableAndPartialProperties_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public partial struct Tracked
                           {
                               public Tracked() { }

                               public int Value { get; set; }
                               public static int Count { get; set; }
                               public int Clamped { get => field; set => field = value < 0 ? 0 : value; }
                               public partial int Partial { get; set; }
                               public partial int Partial { get => field; set => field = value; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_ReadonlyFieldsOfMutableTypesAndInterfaceConstants_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Registry
                           {
                               private readonly int[] _items = [1, 2];
                               private static readonly System.Collections.Generic.List<string> Names = [];
                               private readonly System.Text.StringBuilder _builder = new();

                               public int Count() => _items.Length + Names.Count + _builder.Length;

                               public interface ILimits
                               {
                                   const int Max = 3;
                                   static readonly int Min = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_GeneratedCodeAttributeInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           [System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                           public sealed class Emitted
                           {
                               public int Value;
                               public event System.Action? Changed;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_UnusualShapesInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static unsafe class Odd
                           {
                               public delegate int Map(int x);

                               [System.Flags]
                               public enum Bits : byte { None = 0, A = 1 << 0, B = A | 2 }

                               private static readonly System.Func<int, System.Func<int, System.Func<int, int>>> Curry =
                                   a => b => c => a + b + c;

                               [System.Runtime.InteropServices.DllImport("native")]
                               public static extern int Native(int* pointer);

                               public static T Identity<T>(T value)
                                   where T : allows ref struct
                                   => value;

                               public static int Apply() => Curry(1)(2)(3);

                               extension(int value)
                               {
                                   public int Doubled => value * 2;
                               }
                           }

                           [Ward.FunctionalCore]
                           public abstract class Shape
                           {
                               public abstract double Area();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorParameterWrittenThroughARefLocal_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter(int {|WD8201:count|}, int {|WD8201:initial|})
                           {
                               public int Next(bool first)
                               {
                                   ref var alias = ref (first ? ref count : ref initial);
                                   ref var next = ref alias;
                                   return ++next;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_ReadThroughRefLocalAndWriteToCopy_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter(int count)
                           {
                               public int Next()
                               {
                                   ref readonly var alias = ref count;
                                   var copy = alias;
                                   return ++copy;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_StorageThatCalledCoreCodeWrites_Reports()
    {
        // WD8302 leaves the code a member calls to the rules of that code; these are the writes it relies on.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Box(int {|WD8201:parts|}, int[] {|WD8201:items|})
                           {
                               private int {|WD8201:_mutable|} = parts;

                               public int CapturedParameter(int amount)
                               {
                                   if (parts == 0)
                                       return 0;

                                   var reset = Reset();
                                   return amount / parts + reset + items.Length;
                               }

                               public int MutableField(int amount) => _mutable != 0 ? amount / _mutable : 0;

                               private int Reset()
                               {
                                   _mutable = 0;
                                   parts = 0;
                                   items = [];
                                   return 0;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Countdown
                           {
                               private int {|WD8201:_left|} = 1;

                               private int Divisor => _left--;

                               public int Split(int total) => Divisor != 0 ? total / Divisor : 0;
                           }

                           [Ward.FunctionalCore]
                           public static class Counter
                           {
                               public static int {|WD8201:Divisor|} = 1;
                           }

                           [Ward.FunctionalCore]
                           public static class Trigger
                           {
                               public static readonly int Value;

                               static Trigger()
                               {
                                   Counter.Divisor = 0;
                                   Value = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_EnumeratorStepOnPrimaryConstructorParameter_Reports()
    {
        // MoveNext of a struct enumerator changes the parameter's own storage (Mutators.WritesStructReceiver).
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Cursor(List<int>.Enumerator {|WD8201:cursor|})
                           {
                               public bool Next() => cursor.MoveNext();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_NonMutatingCallsOnPrimaryConstructorStruct_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Pair((int, int) pair)
                           {
                               public string Show() => pair.ToString();

                               public bool Same((int, int) other) => pair.Equals(other) && pair.GetHashCode() == other.GetHashCode();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8201_PrimaryConstructorStructPropertySetterInlineArrayAndParens_Reports()
    {
        return VerifyAsync("""
                           using System.Runtime.CompilerServices;

                           public struct Counter
                           {
                               private int _value;
                               public int Value { get => _value; set => _value = value; }
                           }

                           [InlineArray(2)]
                           public struct TwoInts
                           {
                               private int _first;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Holder(Counter {|WD8201:counter|}, TwoInts {|WD8201:pair|}, int {|WD8201:count|})
                           {
                               public int Run()
                               {
                                   counter.Value = 1;
                                   pair[0] = 2;
                                   (count) = 3;
                                   return counter.Value + pair[0] + count;
                               }
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8201", source, testContext.CancellationToken);
    }
}