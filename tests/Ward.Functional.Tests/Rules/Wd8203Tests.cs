using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8203Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8203_RecordPropertyOfGenericList_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Order
                           {
                               public List<int> {|WD8203:Lines|} { get; init; } = [];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_PositionalRecordParameters_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Basket(string Owner, List<string> {|WD8203:Items|}, int[] {|WD8203:Counts|});
                           """);
    }

    [TestMethod]
    public Task WD8203_PositionalRecordStruct_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly record struct Point(int X, int[] {|WD8203:Rest|});

                           [Ward.FunctionalCore]
                           public record struct MutablePoint(int X, System.Text.StringBuilder {|WD8203:Label|});
                           """);
    }

    [TestMethod]
    public Task WD8203_ReadonlyStructFieldsReportEachDeclarator_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public readonly struct Lookup
                           {
                               private readonly Dictionary<string, int> {|WD8203:byName|};
                               private readonly int[] {|WD8203:first|}, {|WD8203:second|};

                               public Lookup(Dictionary<string, int> byName, int[] first, int[] second)
                               {
                                   this.byName = byName;
                                   this.first = first;
                                   this.second = second;
                               }

                               public int Count => byName.Count + first.Length + second.Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ArrayAndStringBuilderMembers_Reports()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed record Document
                           {
                               public byte[] {|WD8203:Bytes|} { get; init; } = [];
                               public int[][] {|WD8203:Jagged|} { get; init; } = [];
                               public int[,] {|WD8203:Grid|} { get; init; } = new int[1, 1];
                               public StringBuilder {|WD8203:Text|} { get; init; } = new();
                               private readonly string[] {|WD8203:names|} = [];

                               public int NameCount() => names.Length;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ReadOnlyInterfacesAreForbiddenToo_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Views(
                               IEnumerable<int> {|WD8203:Sequence|},
                               IReadOnlyList<int> {|WD8203:List|},
                               IReadOnlyCollection<int> {|WD8203:Collection|},
                               IReadOnlyDictionary<string, int> {|WD8203:Map|},
                               IReadOnlySet<int> {|WD8203:Set|},
                               ISet<int> {|WD8203:MutableSet|});
                           """);
    }

    [TestMethod]
    public Task WD8203_ObjectModelAndNonGenericCollections_Reports()
    {
        return VerifyAsync("""
                           using System.Collections;
                           using System.Collections.Concurrent;
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public sealed record Bag(
                               ReadOnlyCollection<int> {|WD8203:ReadOnly|},
                               ObservableCollection<int> {|WD8203:Observable|},
                               ConcurrentDictionary<string, int> Concurrent,
                               ConcurrentBag<int> Unordered,
                               ArrayList {|WD8203:Untyped|},
                               IEnumerable {|WD8203:NonGeneric|},
                               Hashtable {|WD8203:Table|});
                           """);
    }

    [TestMethod]
    public Task WD8203_NullableAnnotationDoesNotChangeType_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Optional(List<int>? {|WD8203:Maybe|}, int[]? {|WD8203:MaybeArray|})
                           {
                               public KeyValuePair<string, int>? {|WD8203:Pair|} { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedForbiddenTypeAsTypeArgumentDoesNotCount_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Nested(
                               ImmutableArray<List<int>> Lists,
                               ImmutableArray<int[]> Arrays,
                               (int Id, List<string> Tags) Tuple,
                               System.Func<IEnumerable<int>> Factory);
                           """);
    }

    [TestMethod]
    public Task WD8203_OtherSystemCollectionsNamespaces_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Specialized;

                           [Ward.FunctionalCore]
                           public sealed record Headers(NameValueCollection Values, BitVector32 Bits);
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedStaticAndConstMembersCount_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Catalog
                           {
                               public static readonly IReadOnlyList<string> {|WD8203:Known|} = ["a", "b"];
                               private const List<int>? {|WD8203:Nothing|} = null;
                               public static int[] {|WD8203:Defaults|} { get; } = [1, 2];

                               public static int Size() => Known.Count + Defaults.Length + (Nothing?.Count ?? 0);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedComputedPropertiesCount_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed record Totals(ImmutableArray<int> Values)
                           {
                               public IEnumerable<int> {|WD8203:Positive|} => Values.Where(value => value > 0);

                               public int[] {|WD8203:Copy|}
                               {
                                   get { return Values.ToArray(); }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedIndexerReportsAtThisKeyword_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public sealed record Matrix(ImmutableArray<ImmutableArray<int>> Rows)
                           {
                               public int[] {|WD8203:this|}[int row] => Rows[row].ToArray();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ExplicitInterfaceProperty_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public interface IHasTags
                           {
                               IReadOnlyList<string> Tags { get; }
                           }

                           [Ward.FunctionalCore]
                           public sealed record Tagged(string Name) : IHasTags
                           {
                               IReadOnlyList<string> IHasTags.{|WD8203:Tags|} => [Name];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ReadonlyRefStructField_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly ref struct Window
                           {
                               public readonly int[] {|WD8203:Data|};

                               public Window(int[] data) => Data = data;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_TypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Model
                           {
                               public sealed record Line(string Sku, int[] {|WD8203:Sizes|});

                               public sealed class Inner
                               {
                                   public readonly record struct Cell(System.Collections.Generic.HashSet<int> {|WD8203:Marks|});
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_AssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public sealed record Anywhere(System.Collections.Generic.List<int> {|WD8203:Items|});
                           """);
    }

    [TestMethod]
    public Task WD8203_BackingFieldOfAutoPropertyReportsOnce_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public record Shape
                           {
                               public int[] {|WD8203:Corners|} { get; init; } = [];
                           }

                           [Ward.FunctionalCore]
                           public sealed record Square(int Side) : Shape;
                           """);
    }

    [TestMethod]
    public Task WD8203_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed record Order(List<int> Lines, int[] Counts)
                           {
                               public System.Text.StringBuilder Text { get; init; } = new();
                           }

                           public readonly struct Lookup(Dictionary<string, int> map)
                           {
                               public readonly IReadOnlyList<int> Keys = [];
                               public int Size => map.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_PlainClassAndMutableStructInCore_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Service
                           {
                               private readonly List<int> {|WD8203:items|} = [];
                               public int[] {|WD8203:Values|} { get; } = [];

                               public int Count() => items.Count + Values.Length;
                           }

                           [Ward.FunctionalCore]
                           public struct Buffer
                           {
                               public List<int> {|WD8203:Items|} { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ClassKeepsTheCallersList_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed class Cart(List<int> items)
                           {
                               public List<int> {|WD8203:Items|} { get; } = items;
                               public IReadOnlyList<int> {|WD8203:View|} => Items;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_StaticFieldsAndPropertiesOfStaticClass_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Registry
                           {
                               public static readonly List<int> {|WD8203:Shared|} = new();
                               public static readonly Dictionary<string, int> {|WD8203:Prices|} = new();
                               private static readonly string[] {|WD8203:Names|} = ["a", "b"];
                               private static readonly StringBuilder {|WD8203:Log|} = new();
                               public static IEnumerable<int> {|WD8203:Evens|} => [2, 4];

                               public static int SharedCount() => Shared.Count + Names.Length + Log.Length;
                               public static int Price(string name) => Prices.TryGetValue(name, out var price) ? price : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_StaticMemberHandsOutStaticState_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Registry
                           {
                               private static readonly List<int> {|WD8203:Items|} = [1, 2, 3];

                               private static List<int> Shared() => Items;

                               public static int Reset()
                               {
                                   Shared().Clear();
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_InterfaceAndInstanceMembersOfClasses_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.ObjectModel;

                           [Ward.FunctionalCore]
                           public interface IShop
                           {
                               List<int> {|WD8203:Items|} { get; }
                               static readonly int[] {|WD8203:Sizes|} = [1, 2];
                           }

                           [Ward.FunctionalCore]
                           public sealed class Shop
                           {
                               private readonly HashSet<string> {|WD8203:seen|} = [];
                               private readonly Memory<byte> {|WD8203:buffer|} = new byte[4];
                               private readonly ReadOnlyCollection<int> {|WD8203:view|} = new([1]);
                               public Queue<int> {|WD8203:Pending|} { get; } = new();

                               public int Count() => seen.Count + buffer.Length + view.Count + Pending.Count;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ImmutableMembersOfClassesAndStaticClasses_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Registry
                           {
                               public static readonly ImmutableArray<int> Shared = [];
                               public static readonly ImmutableDictionary<string, int> Prices = ImmutableDictionary<string, int>.Empty;
                               private static readonly FrozenSet<string> Names = FrozenSet<string>.Empty;
                               private const string Title = "registry";

                               public static int Size() => Shared.Length + Prices.Count + Names.Count + Title.Length;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Cart(ImmutableArray<int> items)
                           {
                               public ImmutableArray<int> Items { get; } = items;
                               public ImmutableSortedSet<string> Tags { get; } = ImmutableSortedSet.Create<string>(System.StringComparer.Ordinal);
                               public int Count => Items.Length;
                           }

                           [Ward.FunctionalCore]
                           public interface ICart
                           {
                               ImmutableArray<int> Items { get; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ImmutableAndFrozenCollections_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Snapshot(
                               ImmutableArray<int> Values,
                               ImmutableList<string> Names,
                               ImmutableDictionary<string, int> Map,
                               IImmutableSet<int> Set,
                               FrozenSet<int> Frozen,
                               FrozenDictionary<string, ImmutableArray<int>> Index,
                               string Text,
                               System.ReadOnlyMemory<int> Memory)
                           {
                               public ImmutableHashSet<int>? Optional { get; init; }
                               private readonly ImmutableQueue<int> queue = ImmutableQueue<int>.Empty;

                               public bool HasQueue() => !queue.IsEmpty;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_CollectionsInMethodsLocalsAndParameters_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed record Report(ImmutableArray<string> Lines)
                           {
                               public string Render()
                               {
                                   var builder = new StringBuilder();
                                   var seen = new HashSet<string>();
                                   foreach (var line in Lines)
                                   {
                                       if (seen.Add(line))
                                           builder.AppendLine(line);
                                   }

                                   return builder.ToString();
                               }

                               public static Report From(IEnumerable<string> lines, int[] skip) => new([.. lines]);

                               public List<string> ToList() => [.. Lines];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedPrimaryConstructorParameterOfReadonlyStructIsNotAMember_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly struct Sum(int[] values)
                           {
                               public int Total => System.Linq.Enumerable.Sum(values);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedExplicitMemberForPositionalParameterReportsAtMember_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Batch(List<int> Items)
                           {
                               public List<int> {|WD8203:Items|} { get; } = Items;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_RecordSynthesizedMembersAndInheritedMembers_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Money(decimal Amount, string Currency);

                           [Ward.FunctionalCore]
                           public sealed record Derived(int Id) : Parent;

                           [Ward.FunctionalCore]
                           public abstract record Parent
                           {
                               public System.Collections.Immutable.ImmutableArray<int> Codes { get; init; } = [];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_GenericRecordsAndRecordsInGenericTypes_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Box<T>(List<T> {|WD8203:Items|}, T Single)
                           {
                               public Dictionary<string, T>? {|WD8203:ByKey|} { get; init; }
                           }

                           [Ward.FunctionalCore]
                           public sealed class Outer<T>
                           {
                               public readonly record struct Inner(ISet<T> {|WD8203:Marks|}, T Value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_SystemArrayIsAnArray_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Raw
                           {
                               public System.Array {|WD8203:Values|} { get; init; } = new int[0];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_PointerAndFunctionPointerSignatures_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public readonly unsafe struct Native
                           {
                               public readonly KeyValuePair<int, int>* Pair;
                               public readonly delegate*<List<int>, int> Count;
                               public readonly delegate*<int, int> Plain;
                               public readonly int* Raw;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedPartialPropertyReportsBothParts_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed partial record Order
                           {
                               public partial List<int> {|WD8203:Lines|} { get; }
                           }

                           public sealed partial record Order
                           {
                               public partial List<int> {|WD8203:Lines|} => [];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_AutoGeneratedFile_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public sealed record Generated(int[] Values, System.Collections.Generic.List<int> Items);
                           """);
    }

    [TestMethod]
    public Task WD8203_GeneratedCodeAttribute_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           [System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                           public sealed record Generated(int[] Values)
                           {
                               public System.Text.StringBuilder Text { get; init; } = new();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedDerivedPositionalParameterReportsOnlyAtBase_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public record Base(int[] {|WD8203:Items|});

                           [Ward.FunctionalCore]
                           public sealed record Derived(int[] Items, int Extra) : Base(Items);
                           """);
    }

    [TestMethod]
    public Task WD8203_PlainTypesNestedInRecord_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Container(int Id)
                           {
                               public sealed class Cache
                               {
                                   private readonly List<int> {|WD8203:items|} = [];
                                   public int Count => items.Count;
                               }

                               public struct Scratch
                               {
                                   public int[] {|WD8203:Buffer|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_AliasGlobalQualifiedCommentedAndVerbatimNames_Reports()
    {
        return VerifyAsync("""
                           using Ints = System.Collections.Generic.List<int>;
                           using Bytes = byte[];

                           [Ward.FunctionalCore]
                           public sealed record Spans(Ints {|WD8203:Aliased|}, Bytes {|WD8203:Raw|})
                           {
                               public global::System.Collections.Generic.Dictionary<int, int> /* map */ {|WD8203:Map|} { get; init; } = [];
                               public int[]
                                   {|WD8203:@class|} { get; init; } = [];
                               public System.Collections.Generic.IList<int?>? {|WD8203:Maybe|} { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_LargeTupleAndNestedEnumeratorTypes_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Wide(
                               (int A, int B, int C, int D, int E, int F, int G, List<int> H) Tuple,
                               List<int>.Enumerator {|WD8203:Cursor|});
                           """);
    }

    [TestMethod]
    public Task WD8203_ImmutableBuilderButNotEnumerator_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Building(
                               ImmutableArray<int>.Builder {|WD8203:Builder|},
                               ImmutableDictionary<string, int>.Enumerator Cursor);
                           """);
    }

    [TestMethod]
    public Task WD8203_AbstractVirtualOverrideAndRequiredProperties_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public abstract record Base
                           {
                               public abstract IReadOnlyList<int> {|WD8203:Items|} { get; }
                               public virtual int[] {|WD8203:Extra|} => [];
                               public required List<string> {|WD8203:Names|} { get; init; }
                           }

                           [Ward.FunctionalCore]
                           public sealed record Derived : Base
                           {
                               public override IReadOnlyList<int> {|WD8203:Items|} => [];
                               public new int[] {|WD8203:Extra|} => [1];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedNonCollectionTypesFromGenericNamespaceCount_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public readonly record struct Ordering(
                               IEqualityComparer<string> {|WD8203:Equality|},
                               IComparer<int> {|WD8203:Order|},
                               IAsyncEnumerable<int> {|WD8203:Stream|});
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedEventIsNotAFieldOrProperty_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Notifier(string Name)
                           {
                               public event System.Action<int[]>? Changed;

                               public event System.Action<System.Collections.Generic.List<int>> Added
                               {
                                   add { }
                                   remove { }
                               }

                               public bool HasListeners() => Changed is not null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_FieldKeywordPropertyReportsOnce_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Keyed
                           {
                               public List<int> {|WD8203:Items|}
                               {
                                   get => field;
                                   init => field = value;
                               } = [];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_PositionalParamsAndDefaultParameters_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Args(
                               string Name,
                               [property: System.CLSCompliant(false)] List<int>? {|WD8203:Items|} = null,
                               params int[] {|WD8203:Values|});
                           """);
    }

    [TestMethod]
    public Task WD8203_RecordDeclaringPrintMembersWithStringBuilder_NoReport()
    {
        return VerifyAsync("""
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed record Named(string Name)
                           {
                               private bool PrintMembers(StringBuilder builder)
                               {
                                   builder.Append(Name);
                                   return true;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_DecidedExtensionPropertyInCoreClassCounts_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Order(int Id);

                           [Ward.FunctionalCore]
                           public static class OrderExtensions
                           {
                               extension(Order order)
                               {
                                   public List<int> {|WD8203:Ids|} => [order.Id];
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ForbiddenTypeArgumentOfContainingType_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           public sealed class Outer<T>
                           {
                               public sealed class Inner;
                           }

                           [Ward.FunctionalCore]
                           public sealed record Holder(Outer<List<int>>.Inner Value, Outer<int>.Inner Plain);
                           """);
    }

    [TestMethod]
    public Task WD8203_LookalikeNamespacesAndTypeNames_NoReport()
    {
        return VerifyAsync("""
                           namespace MyApp.System.Collections.Generic
                           {
                               public sealed record List<T>(T Head);
                           }

                           namespace Domain.Collections
                           {
                               public sealed record Bag(int Count);
                           }

                           namespace Domain.Text
                           {
                               public sealed record StringBuilder(string Value);
                           }

                           namespace Domain
                           {
                               [Ward.FunctionalCore]
                               public sealed record Holder(
                                   MyApp.System.Collections.Generic.List<int> Items,
                                   Collections.Bag Bag,
                                   Text.StringBuilder Builder);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_TypicalFunctionalCoreShapes_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public abstract record Option<T>
                           {
                               private Option() { }

                               public sealed record Some(T Value) : Option<T>;

                               public sealed record None : Option<T>;
                           }

                           [Ward.FunctionalCore]
                           public sealed record Pipeline<T>(
                               Func<T, ImmutableList<T>> Expand,
                               Lazy<ImmutableArray<T>> Cache,
                               (int Count, ImmutableHashSet<string> Keys) Summary,
                               int? Limit,
                               IComparable<T>? Order)
                           {
                               public static readonly Pipeline<T>? Empty = null;
                               public ImmutableArray<T> Seed { get; init; } = [];
                               public int Total => Seed.Length;
                           }

                           [Ward.FunctionalCore]
                           public readonly ref struct Cursor(ReadOnlySpan<char> text, int position)
                           {
                               public readonly ReadOnlySpan<char> Text = text;
                               public int Position { get; } = position;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ExternStaticAndIndexerShapesInReadonlyStruct_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public readonly struct Odd
                           {
                               public static extern int[] {|WD8203:External|} { get; }
                               public static List<int> {|WD8203:Shared|} = [];
                               public IReadOnlyList<int> {|WD8203:this|}[int index] => [index];
                               public readonly ImmutableHolder Holder;
                           }

                           public sealed class ImmutableHolder;
                           """);
    }

    [TestMethod]
    public Task WD8203_ForbiddenTypeOnlyAsTypeArgument_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Parser<T>(Func<string, IEnumerable<(T Value, string Remainder)>> Run);

                           [Ward.FunctionalCore]
                           public sealed record Lookup(
                               ImmutableArray<KeyValuePair<string, int>> Entries,
                               ImmutableDictionary<string, ImmutableArray<int>> ByKey,
                               Lazy<IReadOnlyList<string>> Names);

                           [Ward.FunctionalCore]
                           public sealed record Rule<T>(string Name, Func<IEnumerable<T>, bool> Holds, Comparison<T> Order);
                           """);
    }

    [TestMethod]
    public Task WD8203_ListedOwnTypeWithAllowedTypeArguments_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Outer(
                               List<ImmutableArray<int>> {|WD8203:Lists|},
                               IEnumerable<Func<int, string>> {|WD8203:Steps|},
                               IReadOnlyDictionary<string, ImmutableList<int>> {|WD8203:ByKey|},
                               ImmutableArray<int>[] {|WD8203:Rows|});
                           """);
    }

    [TestMethod]
    public Task WD8203_NullableOfListedValueTypeIsUnwrapped_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public readonly struct Window
                           {
                               public readonly System.Nullable<KeyValuePair<int, int>> {|WD8203:Pair|};
                               public readonly List<int>.Enumerator? {|WD8203:Cursor|};
                               public HashSet<int>.Enumerator? {|WD8203:Keys|} { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_NullableUnwrapStopsAtOneLevel_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public sealed record Wrapped(
                               ImmutableArray<int[]>? Rows,
                               (List<int> Items, int Count)? Pair,
                               Lazy<StringBuilder> Text,
                               Func<int[]> Make);
                           """);
    }

    [TestMethod]
    public Task WD8203_MemoryAndArraySegmentInRecordsAndReadonlyStructs_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed record Slice(Memory<int> {|WD8203:Memory|}, ArraySegment<int> {|WD8203:Segment|})
                           {
                               public ImmutableList<int>.Builder {|WD8203:Builder|} { get; init; } = ImmutableList.CreateBuilder<int>();
                           }

                           [Ward.FunctionalCore]
                           public readonly struct Page
                           {
                               public readonly ArraySegment<int>? {|WD8203:Segment|};
                               public Memory<int> {|WD8203:Data|} { get; init; }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8203_ReadOnlyMemoryAndReadOnlySpan_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed record Slice(ReadOnlyMemory<int> Memory);

                           [Ward.FunctionalCore]
                           public readonly ref struct Page(ReadOnlySpan<int> values)
                           {
                               public ReadOnlySpan<int> Values { get; } = values;
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8203", source, testContext.CancellationToken);
    }
}