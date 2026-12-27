using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8104Tests(TestContext testContext)
{
    private const string Types = """

                                 public class Box
                                 {
                                     public int Count;
                                     public string? Name { get; set; }
                                     public int X { get; set; }
                                     public int Y { get; set; }
                                     public Box? Inner { get; set; }
                                     public Box[] Items = [];
                                     public System.Collections.Generic.List<int> Values { get; } = [];
                                     public event System.EventHandler? Changed;
                                     public Box Get() => this;
                                     public void Raise() => Changed?.Invoke(this, System.EventArgs.Empty);
                                 }

                                 public sealed class DerivedBox : Box;

                                 public struct Point
                                 {
                                     public int X;
                                     public int Y;
                                 }

                                 public interface IHasCount
                                 {
                                     int Count { get; set; }
                                 }
                                 """;

    private const string OrderTypes = """

                                      public sealed class Order
                                      {
                                          public System.Collections.Generic.List<int> Lines { get; } = [];
                                          public int[] Raw { get; } = [0];
                                      }

                                      public readonly record struct OrderPair(Order First, Order Second);
                                      """;

    [TestMethod]
    public Task WD8104_FieldAssignment_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Set(Box box)
                               {
                                   {|WD8104:box.Count|} = 1;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_PropertyAssignment_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static Box Rename(Box box, string name)
                               {
                                   {|WD8104:box.Name|} = name;
                                   return box;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_CompoundAssignment_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Add(Box box, int amount)
                               {
                                   {|WD8104:box.Count|} += amount;
                                   {|WD8104:box.X|} *= 2;
                                   {|WD8104:box.Name|} += "!";
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_IncrementAndDecrement_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Bump(Box box)
                               {
                                   {|WD8104:box.Count|}++;
                                   ++{|WD8104:box.X|};
                                   {|WD8104:box.Y|}--;
                                   return --{|WD8104:box.Count|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ArrayParameterElement_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Fill(int[] values, int[,] grid)
                               {
                                   {|WD8104:values[0]|} = 1;
                                   {|WD8104:values[^1]|} += 2;
                                   {|WD8104:values[1]|}++;
                                   {|WD8104:grid[0, 1]|} = 3;
                                   return values[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_IndexerOnParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Put(List<int> list, Dictionary<string, int> map)
                               {
                                   {|WD8104:list[0]|} = 1;
                                   {|WD8104:list[^1]|} = 2;
                                   {|WD8104:map["key"]|} = 3;
                                   {|WD8104:map["key"]|}++;
                                   return list.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ChainOfMembersAndElements_ReportsWholeTarget()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Deep(Box box)
                               {
                                   {|WD8104:box.Inner!.Items[0].Inner!.Count|} = 1;
                                   {|WD8104:box.Values[0]|} = 2;
                                   {|WD8104:box.Items[0]|} = new Box();
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ElementCallAndMethodHandingBackItsReceiver_Reports()
    {
        // Box.Get returns this.
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int ViaCall(Box box)
                               {
                                   {|WD8104:box.Get().Count|} = 1;
                                   {|WD8104:box.Items.First().X|} = 2;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_CastOfParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Cast(Box box, object any)
                               {
                                   {|WD8104:((DerivedBox)box).Count|} = 1;
                                   {|WD8104:((Box)any).X|} = 2;
                                   {|WD8104:(box as DerivedBox)!.Y|} = 3;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_CoalesceAssignment_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static string Default(Box box)
                               {
                                   {|WD8104:box.Name|} ??= "none";
                                   return box.Name;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_DeconstructionAssignment_ReportsEachTarget()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Move(Box box, int[] values)
                               {
                                   int local;
                                   ({|WD8104:box.X|}, {|WD8104:box.Y|}) = (1, 2);
                                   ({|WD8104:values[0]|}, (local, {|WD8104:box.Count|})) = (3, (4, 5));
                                   return local;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_NullConditionalAssignment_ReportsFromParameter()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Maybe(Box? box)
                               {
                                   {|WD8104:box?.Name|} = "x";
                                   {|WD8104:box?.Inner?.Count|} = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_EventSubscriptionOnParameterCounts_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static Box Watch(Box box, System.EventHandler handler)
                               {
                                   {|WD8104:box.Changed|} += handler;
                                   {|WD8104:box.Changed|} -= handler;
                                   return box;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_InterfaceParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Reset(IHasCount counter)
                               {
                                   {|WD8104:counter.Count|} = 0;
                                   return counter.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_UnconstrainedTypeParameterMayBeReference_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Reset<T>(T counter) where T : IHasCount
                               {
                                   {|WD8104:counter.Count|} = 0;
                                   return counter.Count;
                               }

                               public static T[] First<T>(T[] values, T value)
                               {
                                   {|WD8104:values[0]|} = value;
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ClassConstrainedTypeParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Reset<T>(T counter) where T : class, IHasCount
                               {
                                   {|WD8104:counter.Count|} = 0;
                                   return counter.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_StructConstrainedTypeParameter_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static T Reset<T>(T counter) where T : struct, IHasCount
                               {
                                   counter.Count = 0;
                                   counter.Count++;
                                   return counter;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_StructParameterByValue_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static Point Shift(Point point)
                               {
                                   point.X = 1;
                                   point.Y += 2;
                                   point.X++;
                                   (point.X, point.Y) = (point.Y, point.X);
                                   return point;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefStructParameterWritesCallerStorage_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Shift(ref Point point, out Point other)
                               {
                                   other = default;
                                   {|WD8104:point.X|} = 1;
                                   {|WD8104:other.Y|}++;
                                   return point.X;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_LambdaParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static System.Action<Box> Reset() => b => {|WD8104:b.Count|} = 0;

                               public static int Local(Box box)
                               {
                                   return Set(box);

                                   static int Set(Box target) => {|WD8104:target.Count|} = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_PrimaryConstructorParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Counter(Box box)
                           {
                               public int Next() => ++{|WD8104:box.Count|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteInConstructor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Owner
                           {
                               public Owner(Box box)
                               {
                                   {|WD8104:box.Count|} = 1;
                                   Box = box;
                               }

                               public Box Box { get; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_InTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public static class Inner
                               {
                                   public static int Set(Box box) => {|WD8104:box.Count|} = 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_UnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public static class Anywhere
                           {
                               public static int Set(Box box) => {|WD8104:box.Count|} = 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static int Set(Box box, int[] values)
                               {
                                   box.Count = 1;
                                   box.Name ??= "x";
                                   box.X++;
                                   values[0] = 2;
                                   (box.X, box.Y) = (1, 2);
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_AssigningParameterItself_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static Box Pick(Box box, Box other, int count, string? name)
                               {
                                   box = other;
                                   count++;
                                   count += 2;
                                   name ??= "x";
                                   (box, other) = (other, box);
                                   return count > 0 && name.Length > 0 ? box : other;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ThisAndLocalsAndStatics_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Builder
                           {
                               private static int total;
                               private int count;
                               private readonly int[] cells = new int[4];

                               public Builder(Box box)
                               {
                                   count = box.Count;
                                   this.count += box.X;
                               }

                               public int Build(Box box)
                               {
                                   var copy = new Box { Count = box.Count, Name = box.Name };
                                   copy.Count++;
                                   copy.Items = [new Box()];
                                   copy.Items[0].X = box.X;
                                   var local = new int[2];
                                   local[0] = box.Count;
                                   count++;
                                   cells[0] = box.Y;
                                   total += box.Count;
                                   return copy.Count + local[0] + count + total;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReadsAndWithExpressionsOfParameter_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public sealed record Account(string Owner, decimal Balance);

                               public static Account Deposit(Account account, decimal amount)
                                   => account with { Balance = account.Balance + amount };

                               public static int Sum(Box box, int[] values) => box.Count + values[0] + box.Items.Length;

                               public static Box Clone(Box box) => new() { Count = box.Count, X = box.X, Inner = { Count = 1 } };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_CompilerGeneratedRecordMembers_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Models
                           {
                               public sealed record Money(decimal Amount, string Currency);

                               public record Person(string Name, int Age);

                               public sealed record Employee(string Name, int Age, string Role) : Person(Name, Age);

                               public record struct Pair(int Left, int Right);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ParenthesizedOrCommentedTarget_ReportsWholeLeftOperand()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Set(Box box)
                               {
                                   {|WD8104:(box.Count)|} = 1;
                                   {|WD8104:((box).X)|}++;
                                   --{|WD8104:(box.Y)|};
                                   {|WD8104:box /* why */
                                       .Inner!
                                       .Count|} += 2;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_NullConditionalElementAndCompound_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Maybe(Box? box, int[]? values, List<int>? list)
                               {
                                   {|WD8104:values?[0]|} = 1;
                                   {|WD8104:list?[0]|} += 2;
                                   {|WD8104:box?.Items[0].Count|} = 3;
                                   {|WD8104:box?.Inner?.Name|} ??= "x";
                                   {|WD8104:box?.Count|} -= 4;
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefReturningMemberTarget_Reports()
    {
        return VerifyAsync("""
                           public sealed class Slots
                           {
                               private int first;
                               private readonly int[] cells = new int[2];
                               public ref int First => ref first;
                               public ref int At(int index) => ref cells[index];
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Set(Slots slots)
                               {
                                   {|WD8104:slots.First|} = 1;
                                   {|WD8104:slots.At(0)|} = 2;
                                   {|WD8104:slots.At(1)|}++;
                                   return slots.First;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_SpanAndMemoryShareStorage_Reports()
    {
        return VerifyAsync("""
                           public ref struct Holder
                           {
                               public ref int Ref;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Fill(System.Span<int> span, System.Memory<int> memory, Holder holder, params System.Span<int> rest)
                               {
                                   {|WD8104:span[0]|} = 1;
                                   {|WD8104:span[^1]|} += 1;
                                   {|WD8104:memory.Span[0]|}++;
                                   {|WD8104:holder.Ref|} = 5;
                                   {|WD8104:rest[0]|} = 6;
                                   return span[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_StructParameterHoldingReference_Reports()
    {
        return VerifyAsync("""
                           public struct Wrapper
                           {
                               public Box Box;
                               public int[] Values;
                               public Point Point;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static Wrapper Touch(Wrapper wrapper)
                               {
                                   {|WD8104:wrapper.Box.Count|} = 1;
                                   {|WD8104:wrapper.Values[0]|}++;
                                   {|WD8104:wrapper.Box.Items[0]|} = new Box();
                                   wrapper.Point.X = 2;
                                   wrapper.Box = new Box();
                                   return wrapper;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefReassignmentAndBoxedCopy_NoReport()
    {
        return VerifyAsync("""
                           public ref struct Holder
                           {
                               public ref int Ref;
                           }

                           public struct Counter : IHasCount
                           {
                               public int Count { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Rebind(Holder holder, int[] values)
                               {
                                   holder.Ref = ref values[0];
                                   return holder.Ref;
                               }

                               public static int Boxed<T>(Counter counter, T value) where T : struct, IHasCount
                               {
                                   ((IHasCount)counter).Count = 0;
                                   ((IHasCount)value).Count = 1;
                                   return counter.Count + value.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_SpanLambdaParameterOfStringCreate_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Text
                           {
                               public static string Reverse(string text)
                                   => string.Create(text.Length, text, static (span, source) =>
                                   {
                                       for (var i = 0; i < span.Length; i++)
                                           {|WD8104:span[i]|} = source[source.Length - 1 - i];
                                   });
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_SpanParameterOfHelperFillingLocalBuffer_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Hex
                           {
                               public static string Format(byte value)
                               {
                                   System.Span<char> buffer = stackalloc char[2];
                                   var written = Write(buffer, value);
                                   return new string(buffer[..written]);
                               }

                               private static int Write(System.Span<char> destination, byte value)
                               {
                                   {|WD8104:destination[0]|} = Digit(value >> 4);
                                   {|WD8104:destination[1]|} = Digit(value & 0xF);
                                   return 2;
                               }

                               private static char Digit(int nibble) => (char)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_TupleAccumulatorHoldingArray_Reports()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Histogram
                           {
                               public static int[] Count(int[] values, int buckets)
                                   => values.Aggregate(
                                       (Counts: new int[buckets], Total: 0),
                                       (acc, value) =>
                                       {
                                           {|WD8104:acc.Counts[value % buckets]|}++;
                                           return (acc.Counts, acc.Total + 1);
                                       }).Counts;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_TupleAccumulatorUpdatingFreshCopy_NoReport()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Histogram
                           {
                               public static int[] Count(int[] values, int buckets)
                                   => values.Aggregate(
                                       (Counts: new int[buckets], Total: 0),
                                       (acc, value) =>
                                       {
                                           int[] updated = [.. acc.Counts];
                                           updated[value % buckets]++;
                                           return (updated, acc.Total + 1);
                                       }).Counts;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_SpanReachedFromReferenceTypeParameter_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public sealed class Buffer
                           {
                               public Memory<int> Memory;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Fill(int[] values, Buffer buffer)
                               {
                                   {|WD8104:values.AsSpan()[0]|} = 1;
                                   {|WD8104:values.AsSpan(1)[^1]|} += 2;
                                   {|WD8104:buffer.Memory.Span[0]|}++;
                                   return values[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_HelperFillingArrayParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Hex
                           {
                               private static int Write(char[] destination, byte value)
                               {
                                   {|WD8104:destination[0]|} = Digit(value >> 4);
                                   {|WD8104:destination[1]|} = Digit(value & 0xF);
                                   return 2;
                               }

                               private static char Digit(int nibble) => (char)(nibble < 10 ? '0' + nibble : 'a' + nibble - 10);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ArrayAccumulatorLambdaParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Histogram
                           {
                               public static int[] Count(int[] values, int buckets)
                                   => values.Aggregate(
                                       new int[buckets],
                                       (acc, value) =>
                                       {
                                           {|WD8104:acc[value % buckets]|}++;
                                           return acc;
                                       });
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefParameterOfStructHoldingReferenceOrSpan_Reports()
    {
        return VerifyAsync("""
                           public struct Wrapper
                           {
                               public Box Box;
                               public int[] Values;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Touch(ref Wrapper wrapper, ref System.Span<int> span)
                               {
                                   {|WD8104:wrapper.Box.Count|} = 1;
                                   {|WD8104:wrapper.Values[0]|}++;
                                   {|WD8104:span[0]|} = 2;
                                   return span[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_SpanExtensionReceiverAndInSpanParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class SpanOps
                           {
                               public static int FillWith(this System.Span<int> span, int value)
                               {
                                   for (var i = 0; i < span.Length; i++)
                                       {|WD8104:span[i]|} = value;
                                   return span.Length;
                               }

                               public static int First(in System.Span<int> span) => {|WD8104:span[0]|} = 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_AccessorIndexerAndOperatorParameters_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Holder
                           {
                               private readonly Box box = new();

                               public Box Current
                               {
                                   get => box;
                                   init
                                   {
                                       {|WD8104:value.Count|} = 0;
                                       box = value;
                                   }
                               }

                               public int this[Box key] => {|WD8104:key.X|} = 1;

                               public static Holder operator +(Holder holder, Box extra)
                               {
                                   {|WD8104:extra.Y|}++;
                                   return holder;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_InitializerWritesPrimaryConstructorParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Seeded(Box box)
                           {
                               private readonly int first = {|WD8104:box.Count|}++;
                               public int Second { get; } = {|WD8104:box.X|} = 2;
                               public int Sum => first + Second;
                           }

                           [Ward.FunctionalCore]
                           public sealed record Tagged(Box Source)
                           {
                               public int Tag { get; } = {|WD8104:Source.Count|} += 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ExtensionReceiverParameters_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class BoxExtensions
                           {
                               public static int Reset(this Box box) => {|WD8104:box.Count|} = 0;

                               extension(Box target)
                               {
                                   public int Clear() => {|WD8104:target.X|} = 0;

                                   public Box Self => target;

                                   public Box Me() => target;
                               }

                               public static int ViaExtensions(Box box)
                               {
                                   {|WD8104:box.Self.Y|} = 1;
                                   {|WD8104:box.Me().Count|} = 2;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_IteratorAndAsyncBodies_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Threading.Tasks;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static IEnumerable<int> Walk(Box box)
                               {
                                   {|WD8104:box.Count|}++;
                                   yield return box.Count;
                               }

                               public static async Task<int> Later(Box box)
                               {
                                   await Task.Yield();
                                   {|WD8104:box.X|} = 1;
                                   return box.X;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_InsideInterpolationLambdaQueryAndSwitch_Reports()
    {
        return VerifyAsync("""
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static string Mixed(Box box, int[] values)
                               {
                                   var text = $"{{|WD8104:box.Count|}++}";
                                   var picked = values.Select(v => {|WD8104:box.X|} += v).ToArray();
                                   var query = from v in values
                                               let w = {|WD8104:box.Y|}++
                                               select v + w;
                                   var kind = box.Count switch
                                   {
                                       0 => {|WD8104:box.Name|} = "zero",
                                       _ => "many"
                                   };
                                   return text + picked.Length + query.Sum() + kind;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_StructGenericInterfaceAndPartialShapes_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly struct Calc
                           {
                               public static int Set(Box box) => {|WD8104:box.Count|} = 1;
                           }

                           [Ward.FunctionalCore]
                           public static partial class Shapes<TItem> where TItem : class
                           {
                               public interface IVisitor
                               {
                                   static int Visit(Box box) => {|WD8104:box.X|} = 2;

                                   int Default(Box box) => {|WD8104:box.Y|} = 3;
                               }

                               public static TItem Store(TItem[] items, TItem item) => {|WD8104:items[0]|} = item;

                               public static partial int Split(Box box);

                               public static partial int Split(Box box) => {|WD8104:box.Count|} = 4;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_DynamicParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static object Poke(dynamic target)
                               {
                                   {|WD8104:target.Count|} = 1;
                                   {|WD8104:target[0]|} += 2;
                                   {|WD8104:target.Inner.X|}++;
                                   return target;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ParameterReassignedThenWritten_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Fresh(Box box)
                               {
                                   box = new Box();
                                   {|WD8104:box.Count|} = 1;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_GeneratedCode_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8104", """
                                                            // <auto-generated/>
                                                            [Ward.FunctionalCore]
                                                            public static class Generated
                                                            {
                                                                public static int Set(Box box) => box.Count = 1;
                                                            }
                                                            """ + Types, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8104_PointerParametersAndBodilessMembers_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract unsafe class Native
                           {
                               public abstract int Abstract(Box box);

                               [System.Runtime.InteropServices.DllImport("native")]
                               public static extern int External(Box box);

                               public static int Empty(Box box) { return 0; }

                               public static int Pointers(int* cells, Point* point, delegate*<Box, int> callback)
                               {
                                   *cells = 1;
                                   cells[1] = 2;
                                   point->X = 3;
                                   (*point).Y = 4;
                                   return cells[0] + callback(new Box());
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_MutatingCallsDistinguishLocalAndParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Pricing
                           {
                               public sealed record Line(string Sku, int Quantity, decimal Price);

                               public sealed record Order(ImmutableList<Line> Lines, decimal Discount);

                               public static decimal Total(Order order)
                               {
                                   var total = 0m;
                                   foreach (var line in order.Lines)
                                       total += line.Quantity * line.Price;
                                   var builder = new StringBuilder();
                                   builder.Append(order.Discount);
                                   var lines = ImmutableArray.CreateBuilder<Line>();
                                   lines.Add(order.Lines[0]);
                                   var point = new Point();
                                   point.X += lines.Count;
                                   return total - order.Discount + point.X;
                               }

                               public static Order AddLine(Order order, Line line)
                                   => order with { Lines = order.Lines.Add(line) };

                               public static string Describe(Line line) => line switch
                               {
                                   { Quantity: 0 } => "empty",
                                   { Price: > 100m } expensive => expensive.Sku,
                                   _ => line.Sku
                               };

                               public static int Change(List<int> list, Box box)
                               {
                                   list.{|WD8104:Add|}(1);
                                   list.{|WD8104:Sort|}();
                                   box.Raise();
                                   return list.Sum();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_InAndRefReadonlyParameters_Reports()
    {
        return VerifyAsync("""
                           public struct Wrapper
                           {
                               public Box Box;
                               public Point Point;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Touch(in Box box, ref readonly Wrapper wrapper, in Point point)
                               {
                                   {|WD8104:box.Count|} = 1;
                                   {|WD8104:wrapper.Box.X|} += 2;
                                   return point.X + wrapper.Point.Y;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_MutatedLocalCopiesOfParameterData_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int[] Sorted(int[] values, IEnumerable<int> source, Point point)
                               {
                                   var copy = values.ToArray();
                                   copy[0] = 1;
                                   var list = new List<int>(source);
                                   list[0] = 2;
                                   var shifted = point;
                                   shifted.X++;
                                   var span = copy.AsSpan();
                                   span[1] = shifted.X + list[0];
                                   return copy;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefAndOutArgumentsIntoParameterObject_Reports()
    {
        return VerifyAsync("""
                           public static class Io
                           {
                               public static bool TryRead(string text, out int value) => int.TryParse(text, out value);

                               public static int Bump(ref int value) => ++value;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Read(Box box, int[] values)
                               {
                                   var ok = Io.TryRead("1", out {|WD8104:box.Count|});
                                   return Io.Bump(ref {|WD8104:values[0]|}) + (ok ? box.Count : 0);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_OutArgumentOfBclMethodIntoParameterObject_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Reader
                           {
                               public static bool Read(string text, Box box) => int.TryParse(text, out {|WD8104:box.Count|});

                               public static bool ReadInto(string text, int[] slots) => int.TryParse(text, out {|WD8104:slots[0]|});

                               public static bool Deep(string text, Box box)
                                   => int.TryParse(text, out {|WD8104:box.Items[0].Inner!.Count|})
                                      && int.TryParse(text, out {|WD8104:(box.Items[0].Count)|});
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefArgumentToLocalFunctionConstructorAndSwap_Reports()
    {
        return VerifyAsync("""
                           public sealed class Cell
                           {
                               public Cell(ref int slot) => slot++;
                           }

                           public static class Lib
                           {
                               public static void Swap(ref int a, ref int b) => (a, b) = (b, a);
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Touch(Box box, int[] values, ref Point point)
                               {
                                   Lib.Swap(ref {|WD8104:values[0]|}, ref {|WD8104:values[1]|});
                                   _ = new Cell(ref {|WD8104:box.Count|});
                                   Bump(ref {|WD8104:point.X|});
                                   return Bump(ref {|WD8104:box.Inner!.Items[0].Count|});

                                   static int Bump(ref int value) => ++value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefReadonlyInAndLocalArguments_NoReport()
    {
        return VerifyAsync("""
                           public sealed class State
                           {
                               public int Count;
                               public long Total;
                           }

                           public static class Lib
                           {
                               public static int Peek(ref readonly int value) => value;
                               public static int PeekIn(in int value) => value;
                               public static int Bump(ref int value) => ++value;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int ReadOnlyRef(State state) => Lib.Peek(ref state.Count);

                               public static int InArgument(State state) => Lib.PeekIn(in state.Count) + Lib.PeekIn(state.Count);

                               public static long VolatileRead(State state) => System.Threading.Volatile.Read(ref state.Total);

                               public static System.ReadOnlySpan<int> View(State state) => new(in state.Count);

                               public static int Locals(string text)
                               {
                                   int.TryParse(text, out var parsed);
                                   int local;
                                   int.TryParse(text, out local);
                                   var cells = new int[1];
                                   return parsed + local + Lib.Bump(ref cells[0]) + Lib.Bump(ref local);
                               }

                               public static bool OwnOutParameter(string text, out int value) => int.TryParse(text, out value);

                               public static int OwnRefParameter(ref int value, string text, int fallback)
                               {
                                   int.TryParse(text, out fallback);
                                   return Lib.Bump(ref value) + fallback;
                               }

                               public static int StructParameterByValue(Point point) => Lib.Bump(ref point.X);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefAndOutArgumentsOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static bool Read(string text, Box box, int[] values)
                                   => int.TryParse(text, out box.Count) && int.TryParse(text, out values[0]);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReceiverChosenByConditionalCoalesceOrSwitch_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Booking
                           {
                               public static int Credit(bool toFirst, Box first, Box second, int amount)
                               {
                                   {|WD8104:(toFirst ? first : second).Count|} += amount;
                                   return first.Count + second.Count;
                               }

                               public static int Fallback(Box? preferred, Box fallback, int amount)
                               {
                                   {|WD8104:(preferred ?? fallback).Count|} += amount;
                                   return fallback.Count;
                               }

                               public static int ByIndex(int index, Box first, Box second, int amount)
                               {
                                   {|WD8104:(index switch { 0 => first, _ => second }).Count|} = amount;
                                   return amount;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReceiverChosenWhenOnlyOneBranchIsParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Mixed(bool f, bool g, int index, Box box, Box other, Box third, int[] values)
                               {
                                   {|WD8104:(f ? new Box() : box).Count|} = 1;
                                   {|WD8104:(box.Inner ?? new Box()).Count|} = 2;
                                   {|WD8104:(f ? (g ? box : new Box()) : new Box()).X|}++;
                                   {|WD8104:(index switch { 0 => new Box(), 1 => box.Inner!, _ => throw new System.ArgumentException() }).Y|} = 3;
                                   {|WD8104:(f ? values : new int[1])[0]|} = 4;
                                   {|WD8104:(f ? box : other)?.Name|} = "x";
                                   {|WD8104:(f ? ref box : ref other).Count|} = 5;
                                   {|WD8104:(f ? box.Items[0] : third.Inner!).Count|} -= 6;
                                   ({|WD8104:(f ? box : other).X|}, {|WD8104:(f ? other : box).Y|}) = (7, 8);
                                   return int.TryParse("9", out {|WD8104:(f ? box : other).Count|}) ? box.Count : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReceiverChosenAmongFreshObjectsOrCopies_NoReport()
    {
        return VerifyAsync("""
                           public struct Counter : IHasCount
                           {
                               public int Count { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int BothFresh(bool f, int index, Box? maybe)
                               {
                                   (f ? new Box() : new Box()).Count = 1;
                                   (index switch { 0 => new Box(), _ => new Box { X = 1 } }).X = 2;
                                   var local = new Box();
                                   (f ? local : new Box()).Y = 3;
                                   (maybe?.Get() is null ? local : new Box()).Count = 4;
                                   return local.Count;
                               }

                               public static int BoxedBranches(bool f, Counter a, Counter b)
                               {
                                   (f ? (IHasCount)a : (IHasCount)b).Count = 1;
                                   (f ? a : (IHasCount)b).Count = 2;
                                   return a.Count;
                               }

                               public static int StructBranchesByValue(bool f, Point a, Point b)
                               {
                                   (f ? ref a : ref b).X = 1;
                                   return a.X;
                               }

                               public static int RebindParameter(bool f, Box a, Box b)
                               {
                                   (f ? ref a : ref b) = new Box();
                                   return a.Count + b.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReceiverChosenByConditionalOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static int Credit(bool f, Box first, Box second, Box? maybe)
                               {
                                   (f ? first : second).Count = 1;
                                   (maybe ?? first).X++;
                                   return first.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughLocalAliasOfParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Normalizer
                           {
                               public static int ViaLocal(Box box)
                               {
                                   var same = box;
                                   {|WD8104:same.Count|} = 0;
                                   return same.Count;
                               }

                               public static int ViaMember(Box box)
                               {
                                   var first = box.Inner;
                                   if (first is null) return 0;
                                   {|WD8104:first.Count|}++;
                                   var item = box.Items[0];
                                   {|WD8104:item.X|} = 1;
                                   var values = box.Values;
                                   {|WD8104:values[0]|} += 2;
                                   return first.Count;
                               }

                               public static int Chained(Box box, object any)
                               {
                                   var a = box;
                                   var b = a.Inner;
                                   {|WD8104:b!.Count|} = 1;
                                   var derived = box as DerivedBox;
                                   {|WD8104:derived!.X|} = 2;
                                   var maybe = box?.Inner?.Inner;
                                   {|WD8104:maybe!.Y|} = 3;
                                   object o = box;
                                   {|WD8104:((Box)o).Count|} = 4;
                                   var cast = (Box)any;
                                   {|WD8104:cast.Items[0]|} = new Box();
                                   return int.TryParse("5", out {|WD8104:a.Count|}) ? a.Count : 0;
                               }

                               public static System.Func<int> InLambda(Box box)
                               {
                                   var same = box;
                                   return () => {|WD8104:same.Count|} = 1;
                               }

                               public static int Deconstructed(Box box)
                               {
                                   var same = box;
                                   ({|WD8104:same.X|}, {|WD8104:same.Y|}) = (1, 2);
                                   return same.X;
                               }
                           }
                           """);
    }

    [TestMethod]
    [Timeout(5000, CooperativeCancellation = true)]
    public Task WD8104_WriteThroughDeepSpanAliasChain_Reports()
    {
        const int depth = 64;
        var source = new StringBuilder("""
                                       using System;

                                       [Ward.FunctionalCore]
                                       public static class Ops
                                       {
                                           public static int Write(int[] values, bool fromStart)
                                           {
                                               var view0 = values.AsSpan();
                                       """).AppendLine();
        for (var index = 1; index <= depth; index++)
            source.AppendLine(CultureInfo.InvariantCulture, $"        var view{index} = fromStart ? view{index - 1}.Slice(0) : view{index - 1}.Slice(1);");

        source.AppendLine(CultureInfo.InvariantCulture, $$"""
                                    return {|WD8104:view{{depth}}[0]|} = 1;
                                }
                            }
                            """);
        return VerifyAsync(source.ToString());
    }

    [TestMethod]
    [Timeout(5000, CooperativeCancellation = true)]
    public Task WD8104_WriteThroughDeepConditionalAliasChain_Reports()
    {
        const int depth = 64;
        var source = new StringBuilder("""
                                       [Ward.FunctionalCore]
                                       public static class Ops
                                       {
                                           public static int Write(bool prefer, int[] first, int[] second)
                                           {
                                               var choice0 = first;
                                               var choice1 = second;
                                       """).AppendLine();
        for (var index = 2; index <= depth; index++)
            source.AppendLine(CultureInfo.InvariantCulture, $"        var choice{index} = prefer ? choice{index - 1} : choice{index - 2};");

        source.AppendLine(CultureInfo.InvariantCulture, $$"""
                                    return {|WD8104:choice{{depth}}[0]|} = 10;
                                }
                            }
                            """);
        return VerifyAsync(source.ToString());
    }

    [TestMethod]
    public Task WD8104_WriteThroughTupleSlotKeptAroundACycle_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Write(Box box)
                               {
                                   var pair = (box, new Box());
                                   var copy = pair;
                                   pair = (copy.Item1, new Box());
                                   ({|WD8104:pair.Item1.Count|}, pair.Item2.Count) = (1, 2);
                                   return box.Count;
                               }
                           }
                           """);
    }

    // The second slot is refilled from the first, which holds a new Box in every assignment.
    [TestMethod]
    public Task WD8104_WriteThroughTupleSlotRefilledWithAFreshValue_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Write(Box box)
                               {
                                   var pair = (new Box(), box);
                                   var copy = pair;
                                   pair = (new Box(), copy.Item1);
                                   var (_, second) = pair;
                                   second.Count = 2;
                                   return box.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughForeachVariable_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Normalizer
                           {
                               public static int Reset(Box box, List<Box> list, IEnumerable<Box> sequence)
                               {
                                   foreach (var item in box.Items)
                                       {|WD8104:item.Count|} = 0;
                                   foreach (var item in list)
                                       {|WD8104:item.X|}++;
                                   foreach (Box item in sequence)
                                       {|WD8104:item.Name|} ??= "x";
                                   var items = box.Items;
                                   foreach (var item in items)
                                       {|WD8104:item.Items[0]|} = item;
                                   return list.Count;
                               }

                               public static T[] Generic<T>(T[] values) where T : IHasCount
                               {
                                   foreach (var value in values)
                                       {|WD8104:value.Count|} = 0;
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughPatternVariable_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Normalizer
                           {
                               public static int ViaIs(object any, Box box)
                               {
                                   if (any is Box b)
                                       {|WD8104:b.Count|} = 1;
                                   if (any is Box { Count: > 0 } c and { X: 0 })
                                       {|WD8104:c.X|} = 2;
                                   if (any is (DerivedBox d))
                                       {|WD8104:d.Y|} = 3;
                                   if (box.Inner is { } inner)
                                       {|WD8104:inner.Count|}++;
                                   if (any is Box[] and [var head, ..] array)
                                       {|WD8104:array[0]|} = head;
                                   return 0;
                               }

                               public static int ViaCase(object any)
                               {
                                   switch (any)
                                   {
                                       case Box { Count: 0 } b when b.X > 0:
                                           {|WD8104:b.X|} = 1;
                                           return 1;
                                       default:
                                           return 0;
                                   }
                               }

                               public static int ViaArm(object any) => any switch
                               {
                                   Box b => {|WD8104:b.Count|} = 2,
                                   _ => 0
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughLocalHoldingFreshObjectOrCopy_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed record Tag(string Name)
                           {
                               public int[] Slots { get; init; } = [];
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Copies(int[] values, IEnumerable<int> source, ImmutableArray<int> frozen, List<int> list)
                               {
                                   var copy = values.ToArray();
                                   copy[0] = 1;
                                   var fromSource = source.ToList();
                                   fromSource[0] = 2;
                                   var builder = frozen.ToBuilder();
                                   builder[0] = 3;
                                   var tail = values[1..];
                                   tail[0] = 4;
                                   var part = list[1..];
                                   part[0] = 5;
                                   return copy[0] + fromSource[0] + builder[0] + tail[0] + part[0];
                               }

                               public static int Fresh(Box box, Tag tag)
                               {
                                   var fresh = new Box { Count = box.Count };
                                   fresh.Count++;
                                   var renamed = tag with { Slots = [1] };
                                   renamed.Slots[0] = 2;
                                   Box[] array = [box];
                                   array[0] = new Box();
                                   return fresh.Count + renamed.Slots[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_LocalRequiresEveryAssignmentToBeReached_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Reassigned(Box box, object any)
                               {
                                   var line = box;
                                   line = new Box();
                                   line.Count = 5;
                                   var pair = box;
                                   (pair, _) = (new Box(), 1);
                                   pair.X = 1;
                                   var maybe = box.Inner;
                                   maybe ??= new Box();
                                   maybe.Y = 2;
                                   var renewed = box;
                                   Renew(out renewed);
                                   renewed.Count = 3;
                                   var target = box;
                                   ref var slot = ref target;
                                   slot = new Box();
                                   target.Count = 4;
                                   var captured = box;
                                   System.Action reset = () => captured = new Box();
                                   captured.X = 5;
                                   if (any is Box b)
                                   {
                                       b = new Box();
                                       b.Count = 6;
                                   }

                                   Box late;
                                   late = box;
                                   {|WD8104:late.Count|} = 7;
                                   return line.Count;
                               }

                               private static bool Renew(out Box box)
                               {
                                   box = new Box();
                                   return true;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughStructCopyOrBoxedCopy_NoReport()
    {
        return VerifyAsync("""
                           public struct Counter : IHasCount
                           {
                               public int Count { get; set; }
                           }

                           public sealed class Holder
                           {
                               public Counter C;
                               public Counter[] All = new Counter[1];
                               public Point P;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Copies(Holder holder, Point point, object any)
                               {
                                   var moved = point;
                                   moved.X++;
                                   var inner = holder.P;
                                   inner.Y = 1;
                                   if (any is Point p)
                                   {
                                       p.X = 5;
                                   }

                                   foreach (var counter in holder.All)
                                   {
                                       var local = counter;
                                       local.Count = 2;
                                   }

                                   return moved.X + inner.Y;
                               }

                               public static int Boxed(Holder holder)
                               {
                                   if (holder.C is IHasCount c)
                                       c.Count = 1;
                                   foreach (IHasCount each in holder.All)
                                       each.Count = 2;
                                   IHasCount boxed = holder.C;
                                   boxed.Count = 3;
                                   object o = holder.P;
                                   return holder.C.Count + (o is Point q ? q.X : 0);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReadOnlyLoopsAndPatternsOverParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Sum(List<Box> boxes, object any)
                               {
                                   var total = 0;
                                   foreach (var box in boxes)
                                       total += box.Count;
                                   if (any is Box b)
                                       total += b.X;
                                   var first = boxes[0];
                                   return total + first.Count + (any switch { Box c => c.Y, _ => 0 });
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughAliasOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static int Reset(Box box, object any)
                               {
                                   var same = box;
                                   same.Count = 0;
                                   foreach (var item in box.Items)
                                       item.X = 1;
                                   if (any is Box b)
                                       b.Y = 2;
                                   return same.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughAliasInUnionBody_ReportsOnce()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;

                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static int Reset(Box box)
                                   {
                                       var same = box;
                                       {|WD8104:same.Count|} = 0;
                                       return int.TryParse("1", out {|WD8104:box.Count|}) ? 1 : 0;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_StaticWritersAndCopyToDestination_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Load(int[] keys, int[] values, Span<int> span, List<int> items)
                               {
                                   Array.{|WD8104:Sort|}(keys, values);
                                   Array.{|WD8104:Clear|}(values);
                                   Array.{|WD8104:Fill|}(values, 1);
                                   Array.{|WD8104:Copy|}(keys, destinationArray: values, 1);
                                   Buffer.{|WD8104:BlockCopy|}(dst: values, dstOffset: 0, src: keys, srcOffset: 0, count: 4);
                                   items.{|WD8104:CopyTo|}(values);
                                   Span<int> local = stackalloc int[1];
                                   items.CopyTo(new int[items.Count]);
                                   keys.CopyTo(local);
                                   var copy = new int[keys.Length];
                                   Array.Copy(keys, copy, keys.Length);
                                   keys.{|WD8104:CopyTo|}(span);
                                   span.{|WD8104:TryCopyTo|}(values.AsSpan());
                                   span.{|WD8104:Reverse|}();
                                   MemoryExtensions.{|WD8104:Sort|}(span, values.AsSpan());
                                   return values.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ViewLocalsPreserveTheOriginalStorage_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Fill(int[] array, Span<int> span, Memory<int> memory)
                               {
                                   Span<int> fromArray = array;
                                   fromArray.{|WD8104:Clear|}();
                                   var portion = span[1..].Slice(1);
                                   {|WD8104:portion[0]|} = 1;
                                   var fromMemory = memory.Slice(1);
                                   {|WD8104:fromMemory.Span[^1]|} = 2;
                                   var memoryFromArray = array.AsMemory(1);
                                   memoryFromArray.Span.{|WD8104:Fill|}(3);
                                   var spanFromArray = array.AsSpan(1);
                                   var same = spanFromArray;
                                   {|WD8104:same[0]|} = 4;
                                   return same.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_SpanAndArrayCopiesHaveFreshStorage_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Fill(int[] array, ReadOnlySpan<int> input)
                               {
                                   var span = input.ToArray().AsSpan();
                                   span.Fill(3);
                                   var range = array[1..];
                                   range.AsSpan().Clear();
                                   var memory = new Memory<int>(span.ToArray());
                                   memory.Span[0] = 2;
                                   return memory.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefLocalsAndRefIteration_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(int[] values, Box box, bool first)
                               {
                                   ref var slot = ref values[0];
                                   {|WD8104:slot|}++;
                                   slot = ref values[1];
                                   {|WD8104:slot|} = 3;
                                   ref var chosen = ref (first ? ref values[0] : ref box.Count);
                                   {|WD8104:chosen|} += 2;
                                   foreach (ref int value in values.AsSpan())
                                       {|WD8104:value|}++;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_RefLocalReboundToFreshStorage_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(int[] values)
                               {
                                   ref var slot = ref values[0];
                                   slot = ref (new int[1])[0];
                                   slot = 3;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReassignmentsAndChoicesStayReached_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(Box first, Box second, bool pick)
                               {
                                   Box alias;
                                   if (pick)
                                       alias = first;
                                   else
                                       alias = second;
                                   alias = alias.Items[0];
                                   {|WD8104:alias.X|} = 1;
                                   var choice = pick ? first : new Box();
                                   {|WD8104:choice.Y|} = 2;
                                   var either = first.Inner ?? second;
                                   {|WD8104:either.Y|} = 3;
                                   var selected = pick switch { true => first, false => second };
                                   {|WD8104:selected.Y|} = 4;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_DeconstructionTracksTheMatchingElement_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public sealed record Pair(Box First, Box Second);
                               public sealed record Wrapped(Pair Pair, int Count);

                               public static void Change(Box first, Box second, Wrapped wrapped, Pair[] pairs)
                               {
                                   var (copy, (selected, other)) = (new Box(), (first, second));
                                   copy.Count++;
                                   {|WD8104:selected.Count|}++;
                                   {|WD8104:other.X|}++;
                                   var tuple = (new Box(), first);
                                   var (local, alias) = tuple;
                                   local.Count++;
                                   {|WD8104:alias.Count|}++;
                                   ((selected, other), local) = ((second, first), new Box());
                                   {|WD8104:selected.X|}++;
                                   var (pair, _) = wrapped;
                                   var (left, right) = pair;
                                   {|WD8104:left.X|}++;
                                   {|WD8104:right.X|}++;
                                   foreach (var (item, _) in pairs)
                                       {|WD8104:item.X|}++;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_NestedPropertyPositionalAndListPatterns_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public sealed record Pair(Box Left, Box Right);

                               public static int Change(Pair pair, Box[] items, Box box)
                               {
                                   if (pair is Pair({ Inner: { } deeplyNested }, var other))
                                   {
                                       {|WD8104:deeplyNested.X|}++;
                                       {|WD8104:other.X|}++;
                                   }

                                   if (box is { Inner.Inner: { } leaf })
                                       {|WD8104:leaf.X|}++;
                                   if (items is [var first, ..])
                                       {|WD8104:first.X|}++;

                                   if (box.Inner is not { } selected)
                                       return 0;
                                   {|WD8104:selected.X|}++;

                                   switch (pair)
                                   {
                                       case { Left.Inner: var x } when x is not null:
                                           {|WD8104:x.X|}++;
                                           break;
                                   }

                                   return pair switch
                                   {
                                       { Right: var right } => {|WD8104:right.X|}++,
                                       null => 0
                                   };
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ElementFromCollectionCallsAndOutVariables_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(List<Box> orders, Dictionary<int, Box> byId)
                               {
                                   var first = orders.First();
                                   {|WD8104:first.Count|}++;
                                   var found = orders.Find(order => order.Count > 0);
                                   if (found is not null)
                                       {|WD8104:found.X|} = 2;

                                   if (byId.TryGetValue(1, out var selected))
                                       {|WD8104:selected.X|} += 3;

                                   Box? other;
                                   if (byId.TryGetValue(2, out other))
                                       {|WD8104:other.X|} += 4;

                                   var copy = orders.ToArray();
                                   copy[0] = new Box();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReferenceInsideImmutableArrayParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Append(ImmutableArray<Order> orders)
                               {
                                   orders[0].Lines.{|WD8104:Add|}(1);
                                   return 1;
                               }

                               public static int Replace(ImmutableArray<Order> orders)
                               {
                                   {|WD8104:orders[0].Raw[0]|} = 1;
                                   return 1;
                               }
                           }
                           """ + OrderTypes);
    }

    [TestMethod]
    public Task WD8104_ReferenceInsideTupleParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Append((Order a, Order b) pair)
                               {
                                   pair.a.Lines.{|WD8104:Add|}(1);
                                   return 1;
                               }
                           }
                           """ + OrderTypes);
    }

    [TestMethod]
    public Task WD8104_ReferenceInsideRecordStructParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Replace(OrderPair pair)
                               {
                                   {|WD8104:pair.First.Raw[0]|} = 1;
                                   var copy = pair;
                                   copy.First.Lines.{|WD8104:Add|}(2);
                                   return 1;
                               }
                           }
                           """ + OrderTypes);
    }

    [TestMethod]
    public Task WD8104_ReferencesInNullableRecordStructPattern_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Replace(OrderPair? pair)
                               {
                                   if (pair is OrderPair selected)
                                       {|WD8104:selected.First.Raw[0]|} = 1;
                                   if (pair is { First: var first })
                                       first.Lines.{|WD8104:Add|}(2);
                                   return 1;
                               }
                           }
                           """ + OrderTypes);
    }

    [TestMethod]
    public Task WD8104_ElementFromImmutableArrayCallThroughLocal_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Append(ImmutableArray<Order> orders)
                               {
                                   var first = orders.First();
                                   first.Lines.{|WD8104:Add|}(1);
                                   return 1;
                               }
                           }
                           """ + OrderTypes);
    }

    [TestMethod]
    public Task WD8104_ExtensionIndexerWritingItsReceiver_Reports()
    {
        return VerifyAsync("""
                           public sealed record Grid(int[] Cells);
                           public readonly record struct ValueGrid(int[] Cells);

                           [Ward.FunctionalCore]
                           public static class GridExtensions
                           {
                               extension(Grid grid)
                               {
                                   public int this[int i]
                                   {
                                       set => {|WD8104:grid.Cells[i]|} = value;
                                   }
                               }

                               extension(ValueGrid grid)
                               {
                                   public int this[int i]
                                   {
                                       set => {|WD8104:grid.Cells[i]|} = value;
                                   }
                               }

                               public static int Write(Grid grid, ValueGrid copy)
                               {
                                   {|WD8104:grid[1]|} = 7;
                                   copy[1] = 7;
                                   return 7;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ReplacingSlotOfValueParameterOrLocalCopy_NoReport()
    {
        return VerifyAsync("""
                           public record struct MutableOrderPair(Order First, Order Second);

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static Order Tuple((Order First, Order Second) pair, Order other)
                               {
                                   pair.First = other;
                                   return pair.First;
                               }

                               public static Order Struct(MutableOrderPair pair, Order other)
                               {
                                   pair.First = other;
                                   return pair.First;
                               }

                               public static Order Copy(ref MutableOrderPair pair, Order other)
                               {
                                   var copy = pair;
                                   copy.First = other;
                                   return copy.First;
                               }
                           }
                           """ + OrderTypes);
    }

    [TestMethod]
    public Task WD8104_PrintMembersCanAppendToItsParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed record Named(string Name)
                           {
                               private bool PrintMembers(StringBuilder builder)
                               {
                                   builder.Append("Name = ").Append(Name);
                                   return true;
                               }
                           }
                           """);
    }

    [TestMethod]
    [Timeout(5000, CooperativeCancellation = true)]
    public Task WD8104_WriteThroughDeepProjectionChain_Reports()
    {
        const int depth = 64;
        var source = new StringBuilder("""
                                       public abstract class ChainStep
                                       {
                                           public abstract ChainLeft Left { get; }
                                           public abstract ChainRight Right { get; }
                                           public int Value { get; set; }
                                       }

                                       public abstract class ChainLeft : ChainStep;
                                       public abstract class ChainRight : ChainStep;

                                       [Ward.FunctionalCore]
                                       public static class Ops
                                       {
                                           public static int Write(ChainStep origin, bool chooseLeft)
                                           {
                                               var x0 = origin;
                                       """).AppendLine();
        for (var index = 0; index < depth; index++)
        {
            source.AppendLine(CultureInfo.InvariantCulture, $"        if (!(x{index} is {{ Left: var a{index}, Right: var b{index} }})) return 0;");
            source.AppendLine(CultureInfo.InvariantCulture, $"        var x{index + 1} = chooseLeft ? (ChainStep)a{index} : (ChainStep)b{index};");
        }

        source.AppendLine(CultureInfo.InvariantCulture, $$"""
                                    return {|WD8104:x{{depth}}.Value|} = 1;
                                }
                            }
                            """);
        return VerifyAsync(source.ToString());
    }

    [TestMethod]
    public Task WD8104_WriteThroughTargetTypedBranches_Reports()
    {
        return VerifyAsync("""
                           public abstract class Shape { public int Sides { get; set; } }
                           public sealed class Square : Shape;
                           public sealed class Triangle : Shape;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Conditional(Square square, Triangle triangle, bool pick)
                               {
                                   Shape shape = pick ? square : triangle;
                                   return {|WD8104:shape.Sides|} = 4;
                               }

                               public static int Switch(Square square, Triangle triangle, int pick)
                               {
                                   Shape shape = pick switch { 0 => square, _ => triangle };
                                   return {|WD8104:shape.Sides|} = 3;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteToCopyFromTargetTypedBranches_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static long Pick(int small, long large, bool pick)
                               {
                                   long chosen = pick ? small : large;
                                   chosen += 1;
                                   object boxed = pick ? small : large;
                                   return chosen + boxed.ToString()!.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteToValueFromUserDefinedConversion_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Entry { public int Count { get; set; } }

                           public sealed class EntryCopy
                           {
                               public int Count { get; set; }
                               public static implicit operator EntryCopy(Entry entry) => new EntryCopy { Count = entry.Count };
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Each(List<Entry> entries)
                               {
                                   var total = 0;
                                   foreach (EntryCopy copy in entries)
                                       total += ++copy.Count;

                                   return total;
                               }

                               public static int Pair(Entry entry)
                               {
                                   var pair = (entry, 0);
                                   EntryCopy stored;
                                   (stored, _) = pair;
                                   return ++stored.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteToLoopVariableOfTheElementType_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Entry { public int Count { get; set; } }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Each(List<Entry> entries)
                               {
                                   var total = 0;
                                   foreach (var entry in entries)
                                       total += ++{|WD8104:entry.Count|};

                                   return total;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughConvertedTupleOrNullableBranch_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public abstract class Figure { public int Sides { get; set; } }
                           public sealed class Square : Figure;
                           public sealed class Triangle : Figure;
                           public readonly record struct Carrier(Figure Child);

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Literal(Square square, Triangle triangle, bool pick)
                               {
                                   (Figure Child, int Index) pair = pick ? (square, 0) : (triangle, 1);
                                   return ++{|WD8104:pair.Child.Sides|};
                               }

                               public static int Value((Square Child, int Index) squares)
                               {
                                   (Figure Child, int Index) pair = squares;
                                   return ++{|WD8104:pair.Child.Sides|};
                               }

                               public static int Nested(((Square Child, int Index) Inner, int Outer) squares)
                               {
                                   ((Figure Child, int Index) Inner, long Outer) pair = squares;
                                   return ++{|WD8104:pair.Inner.Child.Sides|};
                               }

                               public static int Wrapped(Carrier source, bool pick)
                               {
                                   Carrier? chosen = pick switch { true => source, _ => null };
                                   return chosen is { } carrier ? ++{|WD8104:carrier.Child.Sides|} : 0;
                               }

                               public static int Unwrapped(Carrier? source)
                               {
                                   if (source is null)
                                       return 0;

                                   var carrier = (Carrier)source;
                                   return ++{|WD8104:carrier.Child.Sides|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteToTupleElementMadeByConversion_NoReport()
    {
        return VerifyAsync("""
                           public sealed class Entry { public int Count { get; set; } }

                           public sealed class EntryCopy
                           {
                               public int Count { get; set; }
                               public static implicit operator EntryCopy(Entry entry) => new EntryCopy { Count = entry.Count };
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Literal(Entry entry, bool pick)
                               {
                                   (EntryCopy Copy, int Index) pair = pick ? (entry, 0) : (entry, 1);
                                   return ++pair.Copy.Count;
                               }

                               public static int Value((Entry Entry, int Index) entries)
                               {
                                   (EntryCopy Copy, int Index) pair = entries;
                                   return ++pair.Copy.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_NamedTupleSlotsSelectTheSameStorageAsTheirOrdinals_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(List<int> input)
                               {
                                   var pair = (Items: input, Fresh: new List<int>());
                                   pair.Items.{|WD8104:Add|}(1);
                                   pair.Item1.{|WD8104:Add|}(2);
                                   pair.Fresh.Add(3);
                                   pair.Item2.Add(4);

                                   var wide = (1, 2, 3, 4, 5, 6, 7, input);
                                   wide.input.{|WD8104:Clear|}();
                                   wide.Item8.{|WD8104:Clear|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_TupleSlotAssignmentsFollowOnlyTheSelectedStorage_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(Box input, Box other)
                               {
                                   var pair = (Reset: input, Keep: input);
                                   pair.Item1 = new Box();
                                   pair.Reset.X++;
                                   pair.Keep = other;
                                   {|WD8104:pair.Item2.X|}++;

                                   var outer = (Nested: (Reset: input, Keep: input), Keep: input);
                                   ref var inner = ref outer.Nested;
                                   ref var slot = ref inner.Reset;
                                   slot = new Box();
                                   slot.X++;
                                   outer.Nested.Item1.X++;
                                   {|WD8104:inner.Item2.X|}++;
                                   {|WD8104:outer.Keep.X|}++;

                                   var copied = outer;
                                   copied.Keep = new Box();
                                   copied.Keep.X++;
                                   {|WD8104:outer.Keep.Y|}++;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_FreshListAssignedToTupleSlotDirectlyOrThroughRef_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(List<int> input)
                               {
                                   var direct = (input, 0);
                                   direct.Item1 = new List<int>();
                                   direct.Item1.Add(42);

                                   var indirect = (input, 0);
                                   ref var slot = ref indirect.Item1;
                                   slot = new List<int>();
                                   indirect.Item1.Add(42);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_TupleSlotCycleThroughAnObjectMemberStaysReached_Reports()
    {
        return VerifyAsync("""
                           public sealed class Node
                           {
                               public (Node Left, Node Right) Children;
                               public int Value;
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Change(Node input)
                               {
                                   var pair = (Current: input, Fresh: new Node());
                                   pair.Current = pair.Current.Children.Right;
                                   pair.Fresh = pair.Fresh.Children.Right;
                                   pair.Fresh.Value++;
                                   return ++{|WD8104:pair.Current.Value|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_TupleSlotsKeepTheDocumentedAssignmentJoin_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static void Change(Box input, bool choose)
                               {
                                   var pair = (Reset: input, Keep: input);
                                   var saved = pair.Reset;
                                   saved.X++;
                                   (pair.Reset, pair.Keep) = (new Box(), choose ? input : new Box());
                                   var (_, kept) = pair;
                                   {|WD8104:kept.X|}++;

                                   var other = ((input, input), (input, input));
                                   ref var both = ref other;
                                   ref var selected = ref (choose ? ref both.Item1 : ref both.Item2);
                                   selected.Item1 = new Box();
                                   other.Item1.Item1.X++;
                                   other.Item2.Item1.X++;
                                   {|WD8104:other.Item1.Item2.X|}++;
                                   {|WD8104:other.Item2.Item2.X|}++;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ConstructorWritesThroughOwnFieldHoldingParameter_Reports()
    {
        // During construction an own field holds what the constructor stored there; a parameter's storage is the
        // caller's.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Clearer
                           {
                               private readonly List<int> _items;

                               public Clearer(List<int> items)
                               {
                                   _items = items;
                                   _items.{|WD8104:Clear|}();
                               }

                               public Clearer(List<int> first, List<int> second) : this(first)
                               {
                                   Others = second;
                                   Others.{|WD8104:Add|}(1);
                               }

                               public List<int> Others { get; } = [];

                               public int Size => _items.Count;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Primary(List<int> items)
                           {
                               private readonly List<int> _items = items;

                               public Primary(List<int> items, int first) : this(items) => _items.{|WD8104:Add|}(first);

                               public int Size => _items.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ConstructorWritesThroughOwnFieldItCreated_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Filler
                           {
                               private readonly List<int> _created = [];
                               private readonly List<int> _copied;
                               private readonly Dictionary<string, int> _lengths;

                               public Filler(List<int> items, IEnumerable<string> keys)
                               {
                                   _copied = items.ToList();
                                   _lengths = new Dictionary<string, int>();
                                   _created.Add(items.Count);
                                   _copied.Clear();
                                   foreach (var key in keys)
                                       _lengths[key] = key.Length;
                               }

                               public int Size => _created.Count + _copied.Count + _lengths.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_WriteThroughWrapperOfParameter_Reports()
    {
        // Collection<T> and a span made from an array share the storage they receive.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public static class Wrappers
                           {
                               public static int Cleared(IList<int> items)
                               {
                                   var view = new Collection<int>(items);
                                   view.{|WD8104:Clear|}();
                                   return 0;
                               }

                               public static int Filled(int[] values)
                               {
                                   var span = new Span<int>(values);
                                   span.{|WD8104:Fill|}(0);
                                   return 0;
                               }

                               public static int Segment(int[] values)
                               {
                                   var segment = new ArraySegment<int>(values, 0, 1);
                                   {|WD8104:segment[0]|} = 0;
                                   return segment.Count;
                               }

                               public static int OwnSegment(int length)
                               {
                                   var segment = new ArraySegment<int>(new int[length]);
                                   segment[0] = 1;
                                   return segment.Count;
                               }

                               public static int Copied(List<int> items)
                               {
                                   var copy = new List<int>(items);
                                   copy.Clear();
                                   return copy.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_EnumeratorAndSetCountOnParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Runtime.InteropServices;

                           [Ward.FunctionalCore]
                           public static class Cursors
                           {
                               public static bool Advanced(IEnumerator<int> cursor) => cursor.{|WD8104:MoveNext|}();

                               public static int Rewound(IEnumerator<int> cursor)
                               {
                                   cursor.{|WD8104:Reset|}();
                                   return cursor.Current;
                               }

                               public static int Truncated(List<int> items)
                               {
                                   CollectionsMarshal.{|WD8104:SetCount|}(items, 0);
                                   return items.Count;
                               }

                               public static int OwnEnumerator(List<int> items)
                               {
                                   var cursor = items.GetEnumerator();
                                   return cursor.MoveNext() ? cursor.Current : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_CallHandsBackWhatItReceived_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           public sealed class Holder
                           {
                               public List<int> Items { get; } = [];
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static List<int> Same(List<int> list) => list;

                               public static List<int> ItemsOf(Holder holder) => holder.Items;

                               public static List<int> Self(this List<int> list) => list;

                               public static int Identity(List<int> list)
                               {
                                   Same(list).{|WD8104:Clear|}();
                                   list.Self().{|WD8104:Add|}(1);
                                   var same = Same(list);
                                   same.{|WD8104:Add|}(2);
                                   return 0;
                               }

                               public static int Inner(Holder holder)
                               {
                                   ItemsOf(holder).{|WD8104:Clear|}();
                                   return 0;
                               }

                               public static int ThroughDelegate(List<int> list, Func<List<int>, List<int>> pick)
                               {
                                   pick(list).{|WD8104:Clear|}();
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_CoreMethodFromReferencedAssemblyHandsBackItsArgument_Reports()
    {
        // A core member read from metadata can return what it receives; a method of another library is a framework call.
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD8104", """
            using System.Collections.Generic;

            [Ward.FunctionalCore]
            public static class Use
            {
                public static int Wipe(List<int> list)
                {
                    Picks.Same(list).{|WD8104:Clear|}();
                    return 0;
                }
            }
            """, """
                 using System.Collections.Generic;

                 [Ward.FunctionalCore]
                 public static class Picks
                 {
                     public static List<int> Same(List<int> list) => list;
                 }
                 """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8104_ViewOrNodeOfAParameter_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Range(SortedSet<int> set)
                               {
                                   set.GetViewBetween(0, 10).{|WD8104:Clear|}();
                                   return 0;
                               }

                               public static bool Lookup(HashSet<string> names) =>
                                   names.GetAlternateLookup<ReadOnlySpan<char>>().{|WD8104:Remove|}("a");

                               public static bool TriedLookup(Dictionary<string, int> counts)
                               {
                                   if (!counts.TryGetAlternateLookup<ReadOnlySpan<char>>(out var lookup))
                                       return false;

                                   return lookup.{|WD8104:Remove|}("a");
                               }

                               public static int Node(LinkedList<int> list)
                               {
                                   if (list.Find(3) is { } node)
                                       {|WD8104:node.Value|} = 4;

                                   return 0;
                               }

                               public static int Segment(ArraySegment<int> segment)
                               {
                                   var tail = segment.Slice(1);
                                   {|WD8104:tail[0]|} = 5;
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ObjectHoldingAParameter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           public sealed class Holder(List<int> items)
                           {
                               public List<int> Items { get; } = items;
                               public int Tag { get; init; }
                           }

                           public sealed record Pair(List<int> Items, int Tag);

                           public readonly record struct Slot(List<int> Items);

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Created(List<int> list)
                               {
                                   new Holder(list).Items.{|WD8104:Clear|}();
                                   var holder = new Holder(list) { Tag = 1 };
                                   holder.Items.{|WD8104:Add|}(1);
                                   return 0;
                               }

                               public static int Elements(List<int> list)
                               {
                                   var all = new[] { list };
                                   all[0].{|WD8104:Clear|}();
                                   List<List<int>> more = [list];
                                   more[0].{|WD8104:Add|}(2);
                                   KeyValuePair.Create(1, list).Value.{|WD8104:Clear|}();
                                   var anonymous = new { Items = list };
                                   anonymous.Items.{|WD8104:Clear|}();
                                   return 0;
                               }

                               public static int Copied(List<List<int>> lists, Pair pair, List<Slot> slots)
                               {
                                   lists.ToList()[0].{|WD8104:Clear|}();
                                   (pair with { Tag = 2 }).Items.{|WD8104:Clear|}();
                                   slots.First().Items.{|WD8104:Clear|}();
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_FreshObjectsAndCopiesOfAParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed class Holder(List<int> items)
                           {
                               public List<int> Items { get; init; } = items;
                           }

                           public sealed record Pair(List<int> Items, int Tag);

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static List<int> Make(int size) => new(size);

                               public static int Copies(List<int> list, List<List<int>> lists, ImmutableArray<int> frozen, Pair pair)
                               {
                                   list.ToList().Add(1);
                                   new List<int>(list).Add(2);
                                   lists.ToList().Clear();
                                   frozen.ToBuilder().Add(3);
                                   (pair with { Items = [] }).Items.Add(4);
                                   new Holder(list) { Items = [] }.Items.Add(5);
                                   Make(list.Count).Add(6);
                                   var copy = new List<int>(list);
                                   var outer = new[] { copy };
                                   outer[0].Add(7);
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_FreshResultOfACallThatReceivedAParameter_Reports()
    {
        // A source method or constructor that receives the caller's list can hand it back. The rule does not look into
        // the callee, so a write to the copy that this one returns is reported too.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Snapshot(List<int> items)
                           {
                               public List<int> Items { get; } = [.. items];
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static List<int> Copy(List<int> list) => [.. list];

                               public static int Use(List<int> list)
                               {
                                   Copy(list).{|WD8104:Add|}(1);
                                   new Snapshot(list).Items.{|WD8104:Add|}(2);
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    [Timeout(60000, CooperativeCancellation = true)]
    public Task WD8104_LongChainsOfSourceCalls_Reports()
    {
        // Each call's receiver and arguments are traced as the object itself and as what holds it. Forty calls deep,
        // the trace stays linear in the chain.
        var chain = string.Concat(Enumerable.Repeat(".With(1)", 40));
        var nested = Enumerable.Range(0, 40).Aggregate("list", (inner, _) => "Same(" + inner + ")");
        return VerifyAsync($$"""
                             using System.Collections.Generic;

                             public sealed class Builder
                             {
                                 public List<int> Items { get; } = [];
                                 public Builder With(int value) => this;
                             }

                             [Ward.FunctionalCore]
                             public static class Use
                             {
                                 public static List<int> Same(List<int> list) => list;

                                 public static int Chain(Builder builder)
                                 {
                                     builder{{chain}}.Items.{|WD8104:Clear|}();
                                     return 0;
                                 }

                                 public static int Nested(List<int> list)
                                 {
                                     {{nested}}.{|WD8104:Clear|}();
                                     return 0;
                                 }

                                 public static int Fresh(int seed)
                                 {
                                     new Builder(){{chain}}.Items.Clear();
                                     return seed;
                                 }
                             }
                             """);
    }

    [TestMethod]
    public Task WD8104_StructConstructorTakesOverStorageItReceived_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public struct Cart
                           {
                               public readonly List<int> Items;

                               public Cart(List<int> items) => Items = items;

                               public Cart(Cart other)
                               {
                                   this = other;
                                   Items.{|WD8104:Clear|}();
                               }

                               public Cart(Cart other, int skip)
                               {
                                   (this, var kept) = (other, skip);
                                   Items.{|WD8104:RemoveAt|}(kept);
                               }

                               public Cart(List<int> items, bool reset)
                               {
                                   this = new Cart(items);
                                   if (reset)
                                       Items.{|WD8104:Clear|}();
                               }

                               public Cart(ImmutableDictionary<int, Cart> byId)
                               {
                                   if (byId.TryGetValue(1, out this))
                                       Items.{|WD8104:Clear|}();
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Basket
                           {
                               private readonly List<int> _items = [];

                               public Basket(Dictionary<int, List<int>> byId)
                               {
                                   if (byId.TryGetValue(1, out _items))
                                       _items.{|WD8104:Clear|}();
                               }

                               public int Count => _items.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_StructConstructorReplacingItselfWithFreshStorage_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public struct Cart
                           {
                               public readonly List<int> Items;

                               public Cart(List<int> items) => Items = items;

                               public Cart(int first)
                               {
                                   this = new Cart(new List<int>());
                                   Items.Add(first);
                               }

                               public Cart(Cart other, int first)
                               {
                                   this = new Cart([.. other.Items]);
                                   Items.Add(first);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_MessageForPlainParameterWrite_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Write(Box box, List<int> scores)
                               {
                                   {|#0:box.Count|} = 1;
                                   scores.{|#1:Clear|}();
                                   return box.Count;
                               }
                           }
                           """,
            PlainMessage(0, "box"),
            PlainMessage(1, "scores"));
    }

    [TestMethod]
    public Task WD8104_MessageForConditionalTarget_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Write(bool toFirst, Box first, Box second)
                               {
                                   {|#0:(toFirst ? first : second).Count|} += 1;
                                   return first.Count + second.Count;
                               }
                           }
                           """,
            PlainMessage(0, "first"));
    }

    [TestMethod]
    public Task WD8104_EffectRowWritesAnArgumentOrTheReceiver_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Buffers.Binary;
                           using System.Collections.Generic;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Writers
                           {
                               public static int Write(Span<byte> destination, int value)
                               {
                                   if (destination.Length < 4)
                                       return 0;

                                   BinaryPrimitives.{|WD8104:WriteInt32LittleEndian|}(destination, value);
                                   return 4;
                               }

                               public static int Encode(byte[] bytes, string text)
                                   => Encoding.UTF8.{|WD8104:GetBytes|}(text, 0, text.Length, bytes, 0);

                               public static int Decode(Decoder decoder, byte[] bytes)
                                   => decoder.{|WD8104:GetChars|}(bytes, 0, bytes.Length, new char[bytes.Length], 0);

                               public static int Insert(List<int> items, int[] extra)
                               {
                                   CollectionExtensions.{|WD8104:InsertRange|}(items, 0, new ReadOnlySpan<int>(extra));
                                   return items.Count;
                               }

                               // The node the caller passed joins a new list: its List, Next and Previous change.
                               public static int Adopt(LinkedListNode<int> node)
                               {
                                   var list = new LinkedList<int>();
                                   list.{|WD8104:AddFirst|}(node);
                                   return list.Count;
                               }

                               // The receivers are fresh, so only the argument the row names can report.
                               public static int Copy(ArraySegment<int> destination)
                               {
                                   if (destination.Count < 4)
                                       return 0;

                                   new ArraySegment<int>(new int[4]).{|WD8104:CopyTo|}(destination);
                                   return 4;
                               }

                               public static int Save(System.Runtime.Serialization.SerializationInfo info)
                               {
                                   new System.Collections.Hashtable().{|WD8104:GetObjectData|}(info, default);
                                   return info.MemberCount;
                               }

                               // Register sets the scheme and port on the parser the caller passed.
                               public static int Register(UriParser parser)
                               {
                                   UriParser.{|WD8104:Register|}(parser, "fprog", 80);
                                   return 0;
                               }

                               // A getter that writes its receiver also reports when its value only fills a tuple.
                               public static (int, int) Pair(Lazy<int> lazy) => (lazy.{|WD8104:Value|}, 0);

                               public static int Split(Lazy<int> lazy)
                               {
                                   var (first, second) = (lazy.{|WD8104:Value|}, 1);
                                   return first + second;
                               }

                               // A handler created over the caller's builder appends to that builder.
                               public static int Append(StringBuilder builder)
                               {
                                   var handler = new StringBuilder.AppendInterpolatedStringHandler(1, 0, builder);
                                   handler.{|WD8104:AppendLiteral|}("x");
                                   return builder.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_EffectRowWritesFreshStorageOrAByRefArgument_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Buffers.Binary;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Writers
                           {
                               public static byte[] Write(int value)
                               {
                                   var buffer = new byte[4];
                                   BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
                                   return buffer;
                               }

                               // The source of an encoding is read, not written; the destination is created here.
                               public static byte[] Encode(char[] chars)
                               {
                                   var bytes = new byte[Encoding.UTF8.GetMaxByteCount(chars.Length)];
                                   Encoding.UTF8.GetBytes(chars, 0, chars.Length, bytes, 0);
                                   return bytes;
                               }

                               // Array.Resize rebinds the by-value parameter's own variable, which the caller does not see.
                               public static int[] Grow(int[] values)
                               {
                                   Array.Resize(ref values, values.Length + 1);
                                   return values;
                               }

                               // Pinning changes no value or element of the memory; WD8102 reports it as process-wide state.
                               public static int Pinned(Memory<int> memory)
                               {
                                   using var handle = memory.Pin();
                                   return memory.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8104_ConstructorAssignsParameterToFieldThroughRefLocalOrRefConditional_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class RefAliasHolder
                           {
                               private readonly Box _first;
                               private readonly Box _second;

                               public RefAliasHolder(Box callerBox, bool pickFirst)
                               {
                                   ref var slot = ref _first;
                                   slot = callerBox;
                                   {|WD8104:_first.Count|} = 1;

                                   (pickFirst ? ref _first : ref _second) = callerBox;
                                   {|WD8104:_second.Count|} = 2;
                               }
                           }
                           """);
    }

    private static DiagnosticResult PlainMessage(int location, string parameter)
    {
        return new DiagnosticResult("WD8104", DiagnosticSeverity.Error)
            .WithLocation(location)
            .WithMessage(
                $"Leave the data reached from parameter '{parameter}' unchanged and return a changed copy instead: a 'with' expression for a record, a new immutable collection for elements; change the return type to include the updated state alongside any computed result instead of discarding the update (ward explain WD8104)");
    }

    private Task VerifyAsync(string source, params DiagnosticResult[] expected)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8104", source + Types, testContext.CancellationToken, expected);
    }
}