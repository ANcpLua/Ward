using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8105Tests(TestContext testContext)
{
    private const string Types = """

                                 public sealed class Holder
                                 {
                                     public int Value;
                                     public Holder? Inner;
                                     public int[] Cells = new int[2];
                                     public event System.EventHandler? Changed;
                                     public void Raise() => Changed?.Invoke(this, System.EventArgs.Empty);
                                 }

                                 public struct Point
                                 {
                                     public int X;
                                     public int Y;
                                 }

                                 public interface IHasCount
                                 {
                                     int Count { get; set; }
                                 }

                                 public struct Counter : IHasCount
                                 {
                                     public int Count { get; set; }
                                 }

                                 public static class Lib
                                 {
                                     public static int Bump(ref int value) => ++value;
                                     public static int Peek(ref readonly int value) => value;
                                 }
                                 """;

    [TestMethod]
    public Task WD8105_StaticCacheWrite_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Pricing
                           {
                               private static readonly Dictionary<string, decimal> Cache = new();

                               public static decimal Price(string sku, decimal basePrice)
                               {
                                   if (Cache.TryGetValue(sku, out var cached)) return cached;
                                   var price = basePrice * 1.2m;
                                   {|WD8105:Cache[sku]|} = price;
                                   {|WD8105:Pricing.Cache["last"]|} += price;
                                   return price;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_InstanceListAdd_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Basket
                           {
                               private readonly List<string> _items = new();
                               private readonly List<string>? _maybe = null;

                               public int Add(string item)
                               {
                                   _items.{|WD8105:Add|}(item);
                                   this._items.{|WD8105:Insert|}(0, item);
                                   _maybe?.{|WD8105:Remove|}(item);
                                   {|WD8105:_items[0]|} = item;
                                   _items.{|WD8105:Sort|}();
                                   _items.{|WD8105:Reverse|}();
                                   return _items.Count;
                               }

                               public System.Action Later() => () => _items.{|WD8105:Clear|}();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ArrayElementIncrement_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Tally
                           {
                               private readonly int[] _totals = new int[2];
                               private static readonly int[,] Grid = new int[2, 2];

                               public int Bump()
                               {
                                   {|WD8105:_totals[0]|}++;
                                   --{|WD8105:this._totals[^1]|};
                                   {|WD8105:(_totals[1])|} *= 2;
                                   ({|WD8105:_totals[0]|}, var other) = (1, 2);
                                   {|WD8105:Grid[0, 1]|} = other;
                                   return _totals[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_StringBuilderFieldAppend_Reports()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed class Log
                           {
                               private readonly StringBuilder _text = new();

                               public string Write(string line)
                               {
                                   _text.{|WD8105:Append|}(line).Append('!');
                                   _text.{|WD8105:AppendLine|}();
                                   _text.{|WD8105:AppendFormat|}("{0}", 1);
                                   _text.{|WD8105:AppendJoin|}(",", "a", "b");
                                   _text.{|WD8105:Replace|}("a", "b");
                                   _text.{|WD8105:Insert|}(0, "x");
                                   _text.{|WD8105:Remove|}(0, 1);
                                   {|WD8105:_text.Length|} = 0;
                                   {|WD8105:_text[0]|} = 'y';
                                   _text.{|WD8105:Clear|}();
                                   return _text.ToString();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ImmutableBuilderField_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed class Draft
                           {
                               private readonly ImmutableArray<int>.Builder _numbers = ImmutableArray.CreateBuilder<int>();
                               private readonly ImmutableDictionary<string, int>.Builder _counts = ImmutableDictionary.CreateBuilder<string, int>();
                               private readonly ImmutableHashSet<int>.Builder _seen = ImmutableHashSet.CreateBuilder<int>();

                               public ImmutableArray<int> Add(int value)
                               {
                                   _numbers.{|WD8105:Add|}(value);
                                   _counts.{|WD8105:Remove|}("a");
                                   {|WD8105:_counts["b"]|} = value;
                                   _seen.{|WD8105:UnionWith|}([value]);
                                   return _numbers.{|WD8105:DrainToImmutable|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_AutoPropertyHoldingCollection_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Registry
                           {
                               private static List<string> Seen { get; } = [];

                               public Dictionary<string, int> Index { get; } = new();

                               public HashSet<int> Ids { get; init; } = [];

                               public int Register(string name)
                               {
                                   Seen.{|WD8105:Add|}(name);
                                   {|WD8105:Index[name]|} = Seen.Count;
                                   this.Ids.{|WD8105:Add|}(Seen.Count);
                                   return Seen.Count;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed record Bag(List<int> Items, int[] Slots)
                           {
                               public int Put(int item)
                               {
                                   Items.{|WD8105:Add|}(item);
                                   {|WD8105:Slots[0]|} = item;
                                   return Items.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_StaticArrayHelperOnField_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Table
                           {
                               private readonly int[] _a = new int[4];
                               private readonly string[] _names = new string[4];
                               private static readonly int[] Shared = new int[4];

                               public int Shuffle(int[] source)
                               {
                                   Array.{|WD8105:Sort|}(_a);
                                   Array.{|WD8105:Sort|}<int>(this._a);
                                   Array.{|WD8105:Reverse|}(_a);
                                   Array.{|WD8105:Clear|}(_a);
                                   Array.{|WD8105:Fill|}(_a, 1);
                                   Array.{|WD8105:Copy|}(source, _a, 2);
                                   Array.{|WD8105:ConstrainedCopy|}(source, 0, Shared, 0, 1);
                                   var keys = new int[4];
                                   Array.{|WD8105:Sort|}(keys, _names);
                                   return _a[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_RefAndOutArgumentIntoFieldElement_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Reader
                           {
                               private readonly int[] _cells = new int[2];
                               private readonly Holder _holder = new();

                               public int Read(string text)
                               {
                                   var ok = int.TryParse(text, out {|WD8105:_cells[0]|});
                                   Lib.Bump(ref {|WD8105:_holder.Value|});
                                   System.Threading.Interlocked.Increment(ref {|WD8105:_cells[1]|});
                                   return ok ? _cells[0] : Lib.Peek(ref _holder.Value);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_StaticFieldOfNonCoreTypeMutatedFromCore_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public static class Globals
                           {
                               public static readonly List<string> Names = new();
                               public static readonly int[] Slots = new int[2];
                               public static readonly Holder Current = new();
                           }

                           [Ward.FunctionalCore]
                           public static class Ops
                           {
                               public static int Touch(string name)
                               {
                                   Globals.Names.{|WD8105:Add|}(name);
                                   {|WD8105:Globals.Slots[0]|} = 1;
                                   {|WD8105:Globals.Current.Value|}++;
                                   {|WD8105:Globals.Current.Inner!.Cells[0]|} = 2;
                                   return Globals.Names.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ConcurrentMemoAndOtherCollections_Reports()
    {
        return VerifyAsync("""
                           using System.Collections;
                           using System.Collections.Concurrent;
                           using System.Collections.Generic;

                           public sealed class Bag : List<int>;

                           [Ward.FunctionalCore]
                           public sealed class Memo
                           {
                               private static readonly ConcurrentDictionary<int, long> Squares = new();
                               private readonly IList<int> _list = new List<int>();
                               private readonly IDictionary<string, int> _map = new Dictionary<string, int>();
                               private readonly Bag _bag = new();
                               private readonly Queue<int> _queue = new();
                               private readonly BitArray _bits = new(4);
                               private readonly LinkedList<int> _linked = new();

                               public static long Square(int n) => Squares.{|WD8105:GetOrAdd|}(n, static k => (long)k * k);

                               public int Mixed(int value)
                               {
                                   _list.{|WD8105:Add|}(value);
                                   {|WD8105:_map["a"]|} = value;
                                   _bag.{|WD8105:Add|}(value);
                                   _queue.{|WD8105:Enqueue|}(value);
                                   _bits.{|WD8105:SetAll|}(true);
                                   _linked.{|WD8105:AddFirst|}(value);
                                   return _queue.{|WD8105:Dequeue|}();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ObjectHeldInFieldWritten_Reports()
    {
        return VerifyAsync("""
                           public struct Wrapper
                           {
                               public Holder Box;
                               public Point Point;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Owner
                           {
                               private readonly Holder _holder = new();
                               private readonly Wrapper _wrapper = new() { Box = new Holder() };

                               public int Set()
                               {
                                   {|WD8105:_holder.Value|} = 1;
                                   {|WD8105:_holder.Inner!.Cells[0]|}++;
                                   {|WD8105:_holder?.Value|} = 2;
                                   {|WD8105:_wrapper.Box.Value|} = 3;
                                   return _holder.Value;
                               }
                           }

                           [Ward.FunctionalCore]
                           public struct Cursor
                           {
                               private readonly System.Collections.Generic.List<int> _seen;

                               public Cursor() => _seen = [];

                               public int Visit(int value)
                               {
                                   _seen.{|WD8105:Add|}(value);
                                   return _seen.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_StaticFieldWrittenInInstanceConstructor_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Tracked
                           {
                               private static readonly List<Tracked> All = new();
                               private readonly List<int> _own = new();

                               public Tracked()
                               {
                                   All.{|WD8105:Add|}(this);
                                   _own.Add(All.Count);
                               }

                               public int Count => _own.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_InUnionBody_ReportsOnce()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;

                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   private static readonly List<string> Names = new();

                                   public static int Name(string name)
                                   {
                                       Names.{|WD8105:Add|}(name);
                                       return Names.Count;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Shell
                           {
                               private static readonly Dictionary<string, int> Cache = new();
                               private readonly List<int> _items = new();
                               private readonly int[] _cells = new int[1];

                               public int Use(string key)
                               {
                                   Cache[key] = 1;
                                   _items.Add(1);
                                   _cells[0]++;
                                   System.Array.Sort(_cells);
                                   return int.TryParse(key, out _cells[0]) ? _items.Count : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_RootIsLocalOrParameter_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;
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

                           [Ward.FunctionalCore]
                           public sealed class Nine
                           {
                               private readonly List<int> _items = new();

                               public static string Join(IEnumerable<string> parts)
                                   => parts.Aggregate(new StringBuilder(), (builder, part) => builder.Append(part)).ToString();

                               public static string Render(ImmutableArray<string> lines)
                               {
                                   var text = new StringBuilder();
                                   foreach (var line in lines) AppendLine(text, line);
                                   return text.ToString();
                               }

                               private static StringBuilder AppendLine(StringBuilder text, string line) => text.Append(line).Append('\n');

                               public static ImmutableArray<int> Evens(ImmutableArray<int> values, int[] cells, List<int> list)
                               {
                                   var result = ImmutableArray.CreateBuilder<int>();
                                   foreach (var value in values) if (value % 2 == 0) result.Add(value);
                                   var local = new int[2];
                                   local[0]++;
                                   System.Array.Sort(local);
                                   list.Add(1);
                                   cells[0] = 2;
                                   System.Array.Sort(cells);
                                   return result.ToImmutable();
                               }

                               public int Other(Nine other, Holder holder)
                               {
                                   other._items.Add(1);
                                   holder.Cells[0] = 1;
                                   return int.TryParse("1", out holder.Value) ? other._items.Count : 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ConstructorAndInitializerFillOwnFields_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Index
                           {
                               private static readonly Dictionary<string, int> Defaults = new();
                               private static readonly int[] Table = new int[4];
                               private static readonly int Seed = Table[0] = 1;
                               private readonly Dictionary<string, int> _lengths = new();
                               private readonly int[] _cells = new int[2];
                               private readonly List<string> _keys = new();

                               static Index()
                               {
                                   Defaults["a"] = 1;
                                   Defaults.Add("b", 2);
                                   System.Array.Fill(Table, Seed);
                               }

                               public Index(IEnumerable<string> keys)
                               {
                                   foreach (var key in keys) _lengths[key] = key.Length;
                                   _cells[0]++;
                                   int.TryParse("1", out _cells[1]);
                                   System.Array.Sort(_cells);
                                   foreach (var key in keys.ToList()) _keys.Add(key);
                               }

                               public int Length(string key) => _lengths.TryGetValue(key, out var length) ? length : 0;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Primary(int size)
                           {
                               private readonly int[] _cells = new int[size];

                               public Primary(int size, int first) : this(size) => _cells[0] = first;

                               public int First => _cells[0];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_AssigningFieldItself_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public struct Inner
                           {
                               public Point Point;
                               public int Value;

                               public int Move()
                               {
                                   Point.X = 1;
                                   Value++;
                                   return Point.X;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Counters
                           {
                               private static int total;
                               private int _count;
                               private int[] _cells = new int[1];
                               private Point _point;
                               private Counter _counter;

                               public static int Total { get; set; }

                               public int Bump()
                               {
                                   _count = 1;
                                   _count++;
                                   total += 2;
                                   Total += 1;
                                   _point.X = 3;
                                   (_point.Y, _count) = (4, 5);
                                   _cells = new int[2];
                                   System.Array.Resize(ref _cells, 4);
                                   System.Threading.Interlocked.Increment(ref _count);
                                   int.TryParse("6", out _point.X);
                                   ((IHasCount)_counter).Count = 7;
                                   return _count + total;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ReadsAndImmutableCollectionsInFields_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed class Catalog
                           {
                               private static readonly ImmutableDictionary<string, decimal> Rates =
                                   ImmutableDictionary<string, decimal>.Empty.Add("standard", 1.2m);
                               private static readonly FrozenSet<string> Known = new[] { "a" }.ToFrozenSet();
                               private readonly ImmutableList<string> _items = [];
                               private readonly ImmutableArray<int> _numbers = [];
                               private readonly List<int> _list = [1];
                               private readonly int[] _values = [1, 2];
                               private readonly HashSet<int> _set = [1];
                               private readonly SortedSet<int> _sorted = [1];
                               private readonly Dictionary<string, int> _map = new();
                               private readonly StringBuilder _text = new();
                               private readonly Holder _holder = new();

                               public Catalog Add(string item)
                               {
                                   var added = _items.Add(item);
                                   var more = _numbers.Add(1).Insert(0, 2);
                                   var rates = Rates.SetItem("x", 1m).Remove("standard");
                                   return added.Count + more.Length + rates.Count > 0 ? this : this;
                               }

                               public int Read(string key)
                               {
                                   var found = _map.TryGetValue(key, out var value) ? value : _map.Count;
                                   var has = _list.Contains(1) && _set.Contains(2) && Known.Contains(key) && Rates.ContainsKey(key);
                                   IEnumerable<int> appended = _list.Append(3);
                                   IEnumerable<int> reversed = _values.Reverse();
                                   IEnumerable<int> backwards = _sorted.Reverse();
                                   IEnumerable<int> union = _set.Union(appended);
                                   var copy = _list.ToArray();
                                   copy[0] = _values[0] + _list[0] + _holder.Value + _holder.Cells[0];
                                   _holder.Raise();
                                   return found + (has ? 1 : 0) + appended.Count() + reversed.Count() + backwards.Count() + union.Count()
                                          + _text.ToString().Length + _text.Length + copy[0];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FreshResultsOfCallsAndCopies_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Fresh
                           {
                               private readonly List<int> _items = [1];

                               private static List<int> Make() => [];

                               public int Use()
                               {
                                   Make().Add(3);
                                   _items.GetRange(0, 1).Add(4);
                                   new List<int>(_items).Add(5);
                                   return _items.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FieldReachedThroughLocalAlias_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Concurrent;

                           [Ward.FunctionalCore]
                           public static class Nine
                           {
                               private static readonly ConcurrentDictionary<int, long> Memo = new();

                               public static int AliasOfField()
                               {
                                   var memo = Memo;
                                   memo.{|WD8105:TryAdd|}(-1, 1);
                                   return memo.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ReferenceInsideValueFieldThroughPatternOrElementCall_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           public readonly record struct HolderPair(Holder First, Holder Second);

                           [Ward.FunctionalCore]
                           public sealed class Cache
                           {
                               private readonly HolderPair? _pair = new HolderPair(new Holder(), new Holder());
                               private readonly ImmutableArray<Holder> _items = [new()];

                               public int Update()
                               {
                                   if (_pair is HolderPair pair)
                                       {|WD8105:pair.First.Cells[0]|} = 1;

                                   var item = _items.First();
                                   {|WD8105:item.Value|}++;
                                   return item.Value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FieldRootUsesSharedAliasesAndWriters_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class FieldCounter
                           {
                               private readonly int[] cells = new int[4];
                               private readonly List<Holder> items = [new()];
                               public IDictionary<int, Holder> Entries { get; set; } = new Dictionary<int, Holder>();

                               public int Change(int[] source)
                               {
                                   var span = cells.AsSpan()[1..];
                                   span.{|WD8105:Fill|}(1);
                                   var same = cells;
                                   same = this.cells;
                                   {|WD8105:same[0]|}++;
                                   ref var slot = ref same[1];
                                   {|WD8105:slot|} = 4;

                                   Entries.{|WD8105:TryAdd|}(2, new Holder());
                                   CollectionExtensions.{|WD8105:Remove|}(Entries, 2, out _);
                                   {|WD8105:Entries[1]|} = new Holder();
                                   if (Entries.TryGetValue(3, out var value))
                                       {|WD8105:value.Value|} = 1;
                                   var item = items.First();
                                   {|WD8105:item.Value|} = 2;
                                   foreach (var each in items)
                                       {|WD8105:each.Value|}++;
                                   var alias = (Ready: true, List: items);
                                   var (_, list) = alias;
                                   list.{|WD8105:Add|}(item);
                                   Buffer.{|WD8105:BlockCopy|}(source, 0, cells, 0, 4);
                                   source.{|WD8105:CopyTo|}(span);
                                   return slot;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_EventSubscriptions_ReportsAtEventName()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Watcher
                           {
                               private readonly Holder holder = new();
                               public event EventHandler? Changed;
                               public static event EventHandler? Any;

                               public Watcher(EventHandler handler)
                               {
                                   Changed += handler;
                                   holder.Changed += handler;
                               }

                               public void Watch(EventHandler handler, Holder other)
                               {
                                   {|WD8105:Changed|} += handler;
                                   this.{|WD8105:Changed|} -= handler;
                                   Watcher.{|WD8105:Any|} += handler;
                                   var alias = holder;
                                   alias.{|WD8105:Changed|} += handler;
                                   alias.{|WD8105:Changed|} -= handler;
                                   other.Changed += handler;
                                   var local = new Holder();
                                   local.Changed += handler;
                               }

                               public void Fire() => Changed?.Invoke(this, EventArgs.Empty);
                               public static void FireAny() => Any?.Invoke(null, EventArgs.Empty);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ConstructionViaLocalAliases_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class FieldCounter
                           {
                               private readonly List<int> items;
                               private static readonly int[] Totals = new int[1];

                               static FieldCounter()
                               {
                                   var totals = Totals;
                                   totals[0] = 1;
                               }

                               public FieldCounter(int value)
                               {
                                   items = [];
                                   var same = items;
                                   same.Add(value);
                               }

                               public int Count => items.Count + Totals.Length;
                           }
                           """);
    }

    [TestMethod]
    [Timeout(5000, CooperativeCancellation = true)]
    public Task WD8105_WriteThroughDeepProjectionChain_Reports()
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
                                       public static class ChainSource { public static ChainStep Make() => null!; }

                                       [Ward.FunctionalCore]
                                       public static class Ops
                                       {
                                           private static readonly ChainStep Origin = ChainSource.Make();

                                           public static int Write(bool chooseLeft)
                                           {
                                               var x0 = Origin;
                                       """).AppendLine();
        for (var index = 0; index < depth; index++)
        {
            source.AppendLine(CultureInfo.InvariantCulture, $"        if (!(x{index} is {{ Left: var a{index}, Right: var b{index} }})) return 0;");
            source.AppendLine(CultureInfo.InvariantCulture, $"        var x{index + 1} = chooseLeft ? (ChainStep)a{index} : (ChainStep)b{index};");
        }

        source.AppendLine(CultureInfo.InvariantCulture, $$"""
                                    return {|WD8105:x{{depth}}.Value|} = 1;
                                }
                            }
                            """);
        return VerifyAsync(source.ToString());
    }

    [TestMethod]
    public Task WD8105_WriteThroughConvertedTupleBranch_Reports()
    {
        return VerifyAsync("""
                           public abstract class Figure { public int Sides { get; set; } }
                           public sealed class Square : Figure;
                           public sealed class Triangle : Figure;

                           [Ward.FunctionalCore]
                           public sealed class Drawing(Square square, Triangle triangle)
                           {
                               private readonly Square _square = square;
                               private readonly Triangle _triangle = triangle;

                               public int Grow(bool pick)
                               {
                                   (Figure Child, int Index) pair = pick ? (_square, 0) : (_triangle, 1);
                                   return ++{|WD8105:pair.Child.Sides|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_NamedTupleSlotsTrackFieldStorageThroughRefAssignments_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Scores
                           {
                               private readonly List<int> _values = [];

                               public int Reset()
                               {
                                   var pair = (Items: _values, Kept: _values);
                                   ref var slot = ref pair.Item1;
                                   slot = new List<int>();
                                   pair.Kept.{|WD8105:Add|}(42);
                                   return pair.Item2.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FreshListAssignedThroughRefToTupleSlot_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Scores
                           {
                               private readonly List<int> _values = [];

                               public int Reset()
                               {
                                   var pair = (Items: _values, Count: 0);
                                   ref var slot = ref pair.Item1;
                                   slot = new List<int>();
                                   pair.Items.Clear();
                                   slot.Clear();
                                   return pair.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ConstructorWritesThroughFieldHoldingOtherState_Reports()
    {
        // During construction an own field holds what the construction stored there. Storage read from another
        // field or a static member was there before the construction.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Store
                           {
                               public static readonly List<int> Items = [1];
                           }

                           [Ward.FunctionalCore]
                           public static class Trigger
                           {
                               private static readonly List<int> Alias = Store.Items;
                               public static readonly int Value;

                               static Trigger()
                               {
                                   Alias.{|WD8105:Clear|}();
                                   Value = 1;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Borrower
                           {
                               private readonly List<int> _shared;

                               public Borrower()
                               {
                                   _shared = Store.Items;
                                   _shared.{|WD8105:Add|}(1);
                               }

                               public int Size => _shared.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ThisReplacedOutsideConstructor_Reports()
    {
        return VerifyAsync("""
                           public static class Resetter
                           {
                               public static void Reset(ref Split value) => value = default;
                           }

                           [Ward.FunctionalCore]
                           public struct Split
                           {
                               private readonly int _divisor;

                               public Split(int divisor) => _divisor = divisor;

                               public int Divisor => _divisor;

                               private int Reset()
                               {
                                   {|WD8105:this|} = default;
                                   return 0;
                               }

                               public int HandOver()
                               {
                                   Resetter.Reset(ref {|WD8105:this|});
                                   return _divisor;
                               }

                               public int Replace(Split other)
                               {
                                   {|WD8105:this|} = other;
                                   return Reset();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ThisAssignedInStructConstructor_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public struct Split
                           {
                               private readonly int _divisor;

                               public Split(int divisor)
                               {
                                   this = default;
                                   _divisor = divisor;
                               }

                               public Split(Split other) => this = other;

                               public int Divisor => _divisor;

                               public Split With(int divisor) => new(divisor);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ChangesThatCalledCoreCodeMakes_Reports()
    {
        // WD8302 leaves the code a member calls to the rules of that code; these are the changes it relies on.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Store
                           {
                               private readonly List<int> _values = [1];

                               private int Drained
                               {
                                   get
                                   {
                                       _values.{|WD8105:Clear|}();
                                       return 0;
                                   }
                               }

                               public int Getter() => _values.Count > 0 ? _values[0] + Drained : 0;
                           }

                           [Ward.FunctionalCore]
                           public static class StaticStore
                           {
                               public static readonly List<int> Items = [1];

                               public static int Reset()
                               {
                                   Items.{|WD8105:Clear|}();
                                   return 0;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Owner
                           {
                               private readonly List<int> _items = [1];

                               public List<int> Items => _items;

                               public int Reset()
                               {
                                   _items.{|WD8105:Clear|}();
                                   return 0;
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class Callers
                           {
                               public static int FromStaticStore()
                               {
                                   var items = StaticStore.Items;
                                   if (items.Count == 0)
                                       return 0;

                                   var reset = StaticStore.Reset();
                                   return items[0] + reset;
                               }

                               public static int FromOwner(Owner owner)
                               {
                                   var items = owner.Items;
                                   if (items.Count == 0)
                                       return 0;

                                   var reset = owner.Reset();
                                   return items[0] + reset;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_OwnMemberHandsOutWhatTheObjectHolds_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               private readonly List<int> _items = [1];

                               public List<int> Items => _items;

                               private List<int> Get() => _items;

                               public int Wipe()
                               {
                                   Items.{|WD8105:Clear|}();
                                   Get().{|WD8105:Add|}(1);
                                   return _items.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FreshResultOfAnOwnInstanceMember_Reports()
    {
        // A computed property or instance method can hand out what the object holds. The rule does not look into the
        // member, so a write to the fresh list that these return is reported too. A static member that needs no
        // state hands out no state of the object.
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Fresh
                           {
                               private readonly List<int> _items = [1];

                               public List<int> Computed => new();

                               public List<int> Copy => new(_items);

                               public int Use()
                               {
                                   Computed.{|WD8105:Add|}(1);
                                   Copy.{|WD8105:Add|}(2);
                                   return _items.Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_CollectionSubclassChangesItself_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public sealed class Bag : List<int>
                           {
                               public Bag()
                               {
                                   {|WD8105:Add|}(1);
                               }

                               public int Wipe()
                               {
                                   {|WD8105:Clear|}();
                                   base.{|WD8105:Add|}(2);
                                   {|WD8105:this[0]|} = 0;
                                   return Count;
                               }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Entries : Collection<int>
                           {
                               public Entries(IList<int> items) : base(items) => {|WD8105:ClearItems|}();

                               public int Wipe()
                               {
                                   {|WD8105:ClearItems|}();
                                   {|WD8105:InsertItem|}(0, 1);
                                   return Count;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_CollectionSubclassReadsItself_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Bag : List<int>
                           {
                               public Bag(IEnumerable<int> items) : base(items)
                               {
                               }

                               public int First() => Count > 0 ? this[0] : -1;

                               public bool Has(int value) => Contains(value);

                               public List<int> Doubled()
                               {
                                   var doubled = this.Select(value => value * 2).ToList();
                                   doubled.Add(0);
                                   return doubled;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FieldKeywordWrittenOutsideItsOwnSetter_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Toggle
                           {
                               public int Value { get => {|WD8105:field|} = 1 - field; }

                               public static int Shared => {|WD8105:field|} = 1 - field;

                               public int Calls => {|WD8105:field|}++;

                               public List<int> Cache => {|WD8105:field|} ??= [];

                               public List<int> Log
                               {
                                   get
                                   {
                                       field.{|WD8105:Add|}(1);
                                       return field;
                                   }
                               } = [];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_FieldKeywordInItsOwnAccessors_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Named
                           {
                               public string Name { get; init => field = value.Trim(); } = "";

                               public int Count { get => field; set => field = value; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_DerivedConstructorWritesStateItsBaseBuilt_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public closed class Base
                           {
                               protected readonly List<int> Items;

                               protected Base(List<int> items) => Items = items;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Derived : Base
                           {
                               public Derived(List<int> items) : base(items) => Items.{|WD8105:Clear|}();
                           }

                           public abstract class Open
                           {
                               protected readonly List<int> Values = new();
                           }

                           [Ward.FunctionalCore]
                           public sealed class Filled : Open
                           {
                               public Filled(int first) => Values.{|WD8105:Add|}(first);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_ConstructorHandsValuesToItsBase_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public abstract class Open(List<int> values)
                           {
                               protected readonly List<int> Values = values;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Filled : Open
                           {
                               private readonly List<int> _own = [];

                               public Filled(int first) : base([first]) => _own.Add(first);

                               public int Count => Values.Count + _own.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_CodeThatRunsAfterConstruction_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               private readonly List<int> _items = [1, 2, 3];
                               private readonly Lazy<int> _shrink;
                               private readonly Func<int> _drop;
                               private readonly Func<int> _later;

                               public Box(IEnumerable<int> keys)
                               {
                                   _shrink = new Lazy<int>(() =>
                                   {
                                       _items.{|WD8105:Clear|}();
                                       return 0;
                                   });
                                   _drop = Drop;
                                   keys.ToList().ForEach(key => _items.{|WD8105:Add|}(key));
                                   _later = () => Count();

                                   int Drop()
                                   {
                                       _items.{|WD8105:RemoveAt|}(0);
                                       return 0;
                                   }

                                   int Count()
                                   {
                                       _items.{|WD8105:Add|}(0);
                                       return _items.Count;
                                   }
                               }

                               public int First() => _items.Count > 0 && _shrink.{|WD8105:Value|} + _drop() + _later() == 0 ? _items[0] : -1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_LocalFunctionCalledWhileConstructing_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               private readonly List<int> _items = [];

                               public Box(IEnumerable<int> keys)
                               {
                                   foreach (var key in keys)
                                       Fill(key);

                                   int Fill(int key)
                                   {
                                       _items.Add(key);
                                       return Twice(key);
                                   }

                                   int Twice(int key)
                                   {
                                       _items.Add(key * 2);
                                       return key;
                                   }
                               }

                               public int Count => _items.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_EffectRowWritesAFieldOrItsReceiver_Reports()
    {
        return VerifyAsync("""
                           using System.Buffers.Binary;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed class Packet
                           {
                               private readonly byte[] _header = new byte[4];
                               private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();

                               public int Stamp(int value)
                               {
                                   BinaryPrimitives.{|WD8105:WriteInt32BigEndian|}(_header, value);
                                   return _header[0];
                               }

                               public int Decode(byte[] bytes) => _decoder.{|WD8105:GetChars|}(bytes, 0, bytes.Length, new char[bytes.Length], 0);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8105_EffectRowWritesDuringConstruction_NoReport()
    {
        return VerifyAsync("""
                           using System.Buffers.Binary;

                           [Ward.FunctionalCore]
                           public sealed class Packet
                           {
                               private readonly byte[] _header = new byte[4];

                               public Packet(int value) => BinaryPrimitives.WriteInt32BigEndian(_header, value);

                               public int First => _header[0];
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8105", source + Types, testContext.CancellationToken);
    }
}