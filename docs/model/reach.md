# Reached from a parameter, reached from a field, mutating call (WD8104, WD8105)

- A write lands in **memory the caller owns** when the path from the parameter to the written location crosses
  shared storage. The path can start at a reference, span or memory parameter, or at a parameter passed by
  `ref` or `out`. It can also cross a reference, span or memory read from a field, property or element, or
  follow a writable `ref` field or result. Examples are `orders[0].Lines.Add(x)` for `ImmutableArray<Order>`
  and `pair.First.Total = 0` for a tuple or record struct. Replacing `pair.First` or rebinding a `ref` field
  of a by-value parameter changes that parameter's own storage. WD8103 covers direct writes to the named
  `ref` or `out` parameter at its signature.
- An expression is **reached from** a parameter when it is the parameter; a field, property, indexer or element
  read from something reached; `?:`, `??` or a switch expression with a reached branch; a span or memory made from
  something reached by `AsSpan`, `AsMemory`, slicing or an implicit conversion; a wrapper created over something
  reached that shares its storage (`new Collection<T>(list)`, a read-only view of `System.Collections.ObjectModel`
  over its collection, an `ArraySegment<T>`, span or memory constructed over an array, and a
  `StringBuilder.AppendInterpolatedStringHandler` over its builder); something reached after a conversion that keeps
  the reference; or a local that stands for something reached. A local stands for it when
  each of its assignments is such an expression: declared locals, `ref` locals, `foreach` variables, pattern
  variables at any depth, deconstruction variables. Each element of a tuple local is followed on its own, by
  its declared name or its `ItemN` position. Assigning the whole tuple supplies every element. Assigning
  `pair.Items` or its positional alias `pair.Item1` supplies only the first element when `Items` is first.
  A write through a `ref` local bound to that element also supplies its value. For a nested element,
  assignments to its enclosing tuple count as well.
  This also applies around a cycle of assignments. In `pair = (new Cell(), copy.Item1)` the second element
  continues with the first element of `copy`.
- A conversion **keeps the reference** when it is an identity or reference conversion, wraps a struct in
  `Nullable<T>` or unwraps it, or converts a tuple whose selected element is converted that way: in
  `(IList<int> Values, int Kind) chosen = useFixed ? (fixedScores, 0) : (openScores, 1);`, `chosen.Values` is
  the caller's array or list. A boxing, numeric or user-defined conversion hands over a value of its own.
- A call hands on what it received in three cases.
  - A **view** of its receiver: `Slice` of a span, memory or `ArraySegment<T>`, `AsSpan` and `AsMemory`,
    `SortedSet<T>.GetViewBetween`, `GetAlternateLookup` and the `out` result of `TryGetAlternateLookup`, and
    `AsReadOnly`. The result is the receiver's storage: `set.GetViewBetween(0, 10).Clear()` clears `set`.
  - An **element** of its receiver: a call on a reached collection whose result or `out` variable has the
    collection's element type, a reference type or a struct that carries one (`orders.First()`, `orders.Find(…)`,
    `byId.TryGetValue(id, out var order)`), and `LinkedList<T>.Find` and `FindLast`, which hand out a node of the
    list. That element is reached.
  - A **source call**: a method declared in source, a member of a core type from a referenced assembly, or a
    delegate call. It can return what it receives or something held inside it, so its result is reached when its
    receiver or an argument is reached and has a type that can carry a reference (not a `string` and not an
    unmanaged value): `Same(list).Clear()` for `static List<int> Same(List<int> l) => l`. The rule does not look
    into the callee, so a write to a copy that such a call returns is reported as well. A delegate's own target and
    the variables it captured are left to the author.
- A **new object** is fresh: `new`, `with`, an array, a collection expression, an anonymous object, a boxed copy,
  and the result of every other framework call (`values.ToArray()`, `source.ToList()`, `frozen.ToBuilder()`). A
  write to the new object itself, as in `new List<int>(source).Add(1)`, writes nothing the caller owns. What is
  read out of it is what its creation received: constructor arguments, initializer values, elements, the elements
  of a spread, the operand of `with`, and the receiver and arguments of a framework call. So `new[] { list }[0]`,
  `KeyValuePair.Create(1, list).Value`, `new Holder(list).Items` and `lists.ToList()[0]` are reached from `list` or
  `lists`. A member that an object initializer or `with` assigns holds the assigned value, and `with` copies every
  other member from its operand: `(pair with { Items = [] }).Items` is fresh, `(pair with { Tag = 2 }).Items` is
  `pair.Items`. An array or System collection whose elements are unmanaged values, and a `string`, hold no
  reference. A local copy of a struct has its own slots, and a reference or view it carries can still reach the
  source. A writable `ref` result used as a target designates storage reached from its receiver. Tuple
  deconstruction follows the source of each selected element.
- **Reached from a field** uses the same steps with an instance field of `this`, a static field or a source
  property of either kind with a backing field. Outside its construction the object itself counts as well: a
  computed property or instance method called on `this` can hand out what the object holds (`Items.Clear()` with
  `Items => _items`), a mutating call on the object itself and a write to a slot that a System base type declares
  change state it inherited (`Clear()` or `this[0] = 0` in a class deriving from `List<T>`, `ClearItems()` in one
  deriving from `Collection<T>`), and the `field` keyword writes the backing field of its property, which outside
  the property's own `set` accessor (WD8202) and `init` accessor changes state after construction
  (`get => field ??= []`). A static member that needs no state of the object hands none out (`Make().Add(1)` for
  `static List<int> Make() => []`). Direct writes to a field's own storage are covered by the field-declaration and
  static-state rules.
- **Construction**: the instance constructors and the field and property initializers of the type that declares a
  field, and for a static field its static constructor and static initializers, cover the code that runs while
  they run. A lambda or anonymous method can run later, as the one a `Lazy<T>` keeps, so a write in it changes
  state after construction; so does a write in a local function that is used as a delegate or called from such
  code. A local function that the constructor calls directly, and uses in no other way, runs during construction.
  During construction an own field or automatic property holds what the construction stored there: the values
  that constructor assigns to it, its initializer, the `out` result of an element call
  (`byId.TryGetValue(1, out _items)`), and in a struct the value assigned to all of `this` (`this = other`, a
  deconstruction into `this`, `out this`), which fills every field from that value. A computed property or
  instance method called on `this` reaches what the construction stored in the own fields. A write through them
  reaches what those values reach. Storage the construction created is its own and reported by neither rule. A
  parameter's storage is the caller's, so `_items = items; _items.Clear();` and `this = other; Items.Clear();` are
  WD8104. Storage read from another field or a static member was there before, so a static constructor that clears
  `Alias = Store.Items` is WD8105. A field that a base type declares, and the storage a class inherits from a
  System base type, were filled by the base constructor, so a derived constructor that writes through them changes
  state after construction (WD8105); hand the values to the base constructor instead. A value that the
  construction stores elsewhere counts as created by it: one that a chained constructor (`: this(…)`) assigns, and
  an initializer in another file of a partial type.
- A **mutating call** writes its receiver: an instance method, or an extension method of
  `System.Collections.Generic.CollectionExtensions`, bound to `System.Array`, `StringBuilder`, `Span<T>`, or a
  `System.Collections*` type outside `.Immutable` and `.Frozen` (their nested `Builder` types count), whose name is
  in the shared table of mutating members in `src/Ward.Analyzers/Functional/Mutators.cs`. `MoveNext` and `Reset`
  of a System enumerator, a type that implements `IEnumerator` or a nested `Enumerator` type, write the
  enumerator. The static writers of `System.Array`, `System.Buffer` and `System.MemoryExtensions` (`Sort`,
  `Reverse`, `Clear`, `Fill`, `Copy`, `BlockCopy`, …), `CollectionsMarshal.SetCount`, and every `CopyTo` or
  `TryCopyTo` write their destination argument. A member whose row in the member table has `effect(target)`
  ([docs/model/purity.md](purity.md#the-member-table)) writes what the row names: its receiver for `this` and the
  argument of each named parameter passed by value, as `BinaryPrimitives.WriteInt32LittleEndian(destination, value)`
  writes `destination`, `Decoder.GetChars` its decoder and its `chars` array, and `LinkedList<T>.AddFirst(node)` the
  list and the node. A getter with such a row writes its receiver when it is read, as `Lazy<T>.Value` creates the
  value once.
- The record member `PrintMembers(StringBuilder)` appends to its parameter by contract and is exempt from WD8104.
