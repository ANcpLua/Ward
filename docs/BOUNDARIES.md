# Boundaries

What the rules leave to the author, stated so nobody mistakes it for coverage:

- Delegates, interface calls and type parameters hide their target: `Func<…>` values, `IEnumerable<T>`
  implementations and generic arguments are trusted. WD8104 and WD8105 take a delegate call's result as reached
  when an argument is, and leave the delegate's captured variables to the author.
- WD8104 and WD8105 judge a call by what it receives, not by what its body does. A source method, a constructor
  or a computed member of the object that receives reached storage and returns a fresh object is reported when
  the fresh object is written (`Copy(list).Add(1)`, `new Snapshot(list).Items.Add(2)`, `Computed.Add(1)` for
  `Computed => new()`). Write to a local that the member itself fills, or make a member that needs no state
  `static`.
- WD8105 does not follow a static member that hands out static state: `Shared().Clear()` for
  `static List<int> Shared() => Items;` over a `static readonly` list passes WD8105, and so does a static computed
  property over it. WD8203 reports the mutable list where it is declared;
  an immutable collection in its place leaves nothing to change.
- No rule reports a core class that derives from a mutable System collection. WD8203 reads the fields and
  properties of a core type and not its base type, so `sealed class Basket : List<int>` passes and `Add` and `Clear`
  stay open to every caller. WD8105 reports what the class itself changes in the state it inherited, as `Clear()`
  inside `Basket`. Hold an immutable collection in a field instead. Reading the base type would be a new
  form of WD8203.
- WD8302 checks what the member itself does between the test and the use: writes, `ref` aliases, `this = …`, mutating
  calls (`Mutators.cs`) and mutating method groups, `await`, `yield return`, and lambdas or local functions of the
  member that write or mutate. It relies on the other rules for the code the member calls: WD8102, WD8104, WD8105,
  WD8201, WD8202 and WD8203 for core code, WD8801 and WD8802 where Shell or Async code enters, WD8803 for outside types
  that extend core types. A guard holds as long as those rules stay silent: a finding of one of them that the build lets
  pass, because the rule is lowered below `Error` or the finding is suppressed, can leave a guarded use that fails, so
  lowering one of them is a decision about WD8302 too. WD8901 reports such a suppression in source
  for core code; a severity in `.editorconfig` is the consuming project's decision and opens the same gap. Delegates,
  interface and virtual calls on Pure types (`IComparer<T>`, `IEnumerable<T>`, `object.Equals`), type parameters, the
  entries of `ward_pure_apis` and other threads are trusted not to change a subject between the test and the use.
- WD7003 looks at expressions that name a union struct or receive it as their target type. Array elements and
  unassigned fields also hold the empty value when the union's `Value` is an auto-property. A hand-written union
  struct with a computed `Value` defines its own default. For a union read from emitted metadata the rule knows
  the auto-property by the `[CompilerGenerated]` mark on its getter and takes that mark at its word. The compiler
  leaves it off a partial property, so there a partial `Value` with an automatic getter is left to the author.
- WD8304 looks at the expressions in the core that create the default `ImmutableArray<T>`. Array elements
  (`new ImmutableArray<int>[3]`), unassigned fields, the `default` of a struct that holds one, the result of
  `As<TOther>()` when an element is no `TOther` (its row is `total`, since it does not throw), and values from the
  shell still hold the default; test such a value with `IsDefault` or `IsDefaultOrEmpty`.
- For a closed type with an incomplete case list, the compiler requires a catch-all in a switch expression.
  WD7001, WD7002 and WD7005 leave values of that type to the compiler. WD8601 applies the ordinary type-parameter
  checks to a type parameter constrained to it.
- WD8104 and WD8105 do not follow conditions. A local that can hold reached memory on one branch counts as
  reached wherever it is written: `var result = add ? new List<int>(input) : input; if (add) result.Add(42);`
  is reported, although the write only meets the copy. Write to the copy before the two values meet.
- WD8104 and WD8105 combine assignments across the whole block. Giving a local a fresh value anywhere prevents
  it from standing for reached memory, even for an earlier read. In `var a = input; var b = a; a = new Cell(); b.X++;`
  the write passes. The same boundary applies per tuple element. After `var p = (Items: input, Other: input);`,
  assigning a new list to `p.Item1` anywhere in the block leaves writes through `p.Items` silent, while writes
  through `p.Other` still report. Give each fresh value a local of its own when the distinction matters.
- During construction, WD8104 and WD8105 follow an own field to the values that the constructor and the field's
  initializer store in it. A value that a chained constructor (`: this(…)`) stores, or an initializer in another
  file of a partial type, counts as created by the construction, so a write through it passes.
- WD8302 accepts the guards its fragment can prove (`src/Ward.Analyzers/Functional/PartialUseGuards.cs`). A condition outside the
  fragment is no guard, so the use is reported: `i * 2 < n`, a `&` in place of `&&`, a call such as `IsValid(i)`,
  `Count()` in place of `Count`, a test on a pattern variable or on another local that holds the same value, a test
  that relates the index to a variable other than a subject (the two indices of a two-pointer loop), an element of
  an element (`grid[r][c]`), a `for` loop that steps by a variable, and the counter of a `while` loop, which has no
  known fact. A path condition of more than 1024 atoms is no guard either. A search position has its range where the use reads the call, a local assigned once by
  it or by such a local, or a `for` variable that starts there: a pattern variable, a field, a local written again,
  a search of another expression such as `text.AsSpan().IndexOf(':')` against `text`, a write to the collection
  between the search and the use, also inside the arguments of either, and `IndexOf` of a list or an immutable
  collection leave `r` without an upper bound. A sequence search that compares by culture, takes a non-constant needle
  or takes a `SearchValues<string>` still gets only `r <= n`, so after
  `var at = text.IndexOf("://", StringComparison.InvariantCulture);` the use `text.Substring(at + 3)` under `at >= 0`
  reports (a culture can ignore characters in the needle and match above `n - 3`); test `at + 3 <= text.Length` as
  well, or use an ordinal comparison. Rewrite such a test in the fragment, or use a total alternative. The rule reads `+`
  and `-` as mathematical integers, so a test that holds because its arithmetic overflows, such as
  `k + 1 <= c.Length` for `k = int.MaxValue` or `d - int.MinValue < 0` for `d = 0`, is at the numeric limit below.
- WD8302 guards a positional write as it guards the read, by the index and the size of the collection
  (`src/Ward.Analyzers/Functional/PartialUseGuards.cs`). A list that is read-only behind its static type is no
  matter of the index: an in-range write threw `NotSupportedException` through `IList<T>` over a
  `ReadOnlyCollection<T>`, an `ImmutableArray<T>`, an `ImmutableList<T>` and the `Keys` of a
  `SortedList<TKey, TValue>`, through `Collection<T>` over a `ReadOnlyCollection<T>` and through `ArrayList.ReadOnly`,
  and an in-range write of an item with the key of another item to a `KeyedCollection<TKey, TItem>` threw
  `ArgumentException` (measured 2026-12-04 with SDK 11.0.100). The member table's rows for the setters of `IList<T>`,
  `IList`, `Collection<T>` and `ArrayList` carry no precondition for that reason, and the positional form decides
  before them, so a guarded write through one of these types passes. A plain positional write to an array, a `Span<T>`,
  `List<T>`, `ImmutableArray<T>.Builder`, `ImmutableList<T>.Builder`, `BitArray`, `StringCollection` or `StringBuilder`
  leaves a prior size test on an array, `Span<T>`, or one of those six direct-size collections standing (so after `list[0] = a`, `list[1] = b`
  stays guarded under `list.Count >= 2`, measured 2026-12-04 with SDK 11.0.100); interfaces (`IList<T>`, `IList`,
  `IReadOnlyList<T>`), virtual/eventing setters (`Collection<T>`, `ObservableCollection<T>`, `KeyedCollection<TKey, TItem>`,
  `ArrayList`), `OrderedDictionary`, shadowed subclass indexers or `Count`/`Length`, keyed indexers, user-defined
  compound operators or conversions, dynamic compound assignments, `++` and `--`, string concatenation or interpolation
  that can run a user `ToString()`, `Deconstruct` calls, `ref`/`out` element arguments and
  dynamic getters still invalidate the guard (measured 2026-12-04: `ObservableCollection<int>` and a `Collection<int>`
  subclass can clear themselves inside an in-range `set_Item`). This holds for a deconstruction too, whose stores run
  one after the other: to write several elements of such a collection, copy into an array or `List<T>`. The size of an array is known without a test only where a local holds it from its creation
  (`new T[size]`, an array initializer, a collection expression without a spread). A `stackalloc` span, an array in a
  field and an array from a call need a test of their own size: after `var slots = values.ToArray();`, test
  `slots.Length`, since a test on `values` says nothing about `slots`. A write into a multidimensional array or into
  an element of an element reports with or without a test, as the read does. Which arrays are of exactly their static type
  is defined in `src/Ward.Analyzers/Functional/PartialUseGuards.cs` (`exact(...)` in [The member table](model/purity.md#the-member-table)): an array created in place, and a local or a
  readonly field that receives only arrays created with exactly that type. A write into an `object[]`, an interface
  array or an array of a class that is not sealed from a parameter, a call, a field that is not readonly or receives
  another value, or a field of a referenced assembly reports also where that array happens to be exact, as after
  `var copy = values.ToArray();`. Create the array in the member instead, as `object[] copy = [.. values];`. The same
  holds for a writable `Span<T>` or `Memory<T>` over such an array and for a store through `ArraySegment<T>`
  (`exact(...)`, [The member table](model/purity.md#the-member-table)).
- WD8303 relies on nullable annotations.
- WD8405 reads the result types that a member writes, the values its caller receives. A flag tuple that a field,
  a parameter or a local holds, or that `var` or a lambda without a written return type infers, is left to the
  author. So are `bool?` next to a value, whose element type is `Nullable<bool>`, and `System.Tuple<…>`, a class that
  C# does not treat as a tuple type.
- Totality stops at the numeric limit. An operation that fails only at the edge of a numeric or representable range is
  left to the author: `decimal` and `checked` arithmetic, `Math.Abs(int.MinValue)`, `int.MinValue / -1`, a sum that
  overflows, a date beyond year 9999, an array longer than `Array.MaxLength`. Reporting these would flag every
  `decimal` sum in money code. The member table gives such members the class `limit`, which no rule reports
  (`Math.Abs(int)`, `DateTime.AddDays`, `Enumerable.Sum`, `StringBuilder.Append` past its default `maxCapacity` of
  `int.MaxValue`). C# counts the arithmetic and the conversions of `decimal` and the explicit conversions of `nint` and
  `nuint` as predefined, so they carry no operator method and the table's `decimal`, `IntPtr` and `UIntPtr` `op_Explicit`
  rows reach no C# expression: `(int)amount` passes, although it throws outside the `int` range.
- A member of a Pure type without a signal in the reference pack has no row in the member table and is trusted, as is
  every member of a type named in `ward_pure_apis`. Such a member can fail: as of the 11.0.100 reference pack,
  `new DateOnly(year, month, day)` documents no exception and has no row. A gap of this kind closes with a row in
  `scripts/member_hand_candidates.tsv`, as the span overloads of `Encoding.GetString`, `GetCharCount` and
  `GetByteCount` got theirs on 2026-12-01; candidate signals 5 and 6 closed two such gaps on 2026-12-05
  ([The member table](model/purity.md#the-member-table)).
- A `Length` or `Count` that a System type declares is read as a size, so it is taken to be at least 0, also when the
  receiver is a source type that implements it, such as `IReadOnlyCollection<T>.Count` over a class whose `Count`
  returns -1 (read in `PartialUseGuards.IsSize` on 2026-12-05). Such a type breaks the contract of the interface;
  `Count` and `Length` that a source type declares itself are no sizes, so they carry no fact.
- A `stackalloc` span with a negative size is not reported. Measured on 2026-12-05 with SDK 11.0.100 (.NET 11.0.0,
  osx-arm64): `Span<int> s = stackalloc int[n];` with `n = -1` threw no exception the code could catch; the process
  ended with "Stack overflow". Roslyn 5.12.0 gives `stackalloc` no operation of its own (`OperationKind.None`), so the
  array size form of WD8302, which reads `IArrayCreationOperation`, does not see it. Test the size before the
  `stackalloc`, or create an array.
- WD8302 takes a readonly field whose initializer and assignments in its own type all create an array of exactly its
  declared type to hold such an array (`src/Ward.Analyzers/Functional/PartialUseGuards.cs`). Reflection
  (`FieldInfo.SetValue`), `[UnsafeAccessor]` and `Unsafe.AsRef` write a readonly field from outside its type, and a
  covariant array stored there that way throws `ArrayTypeMismatchException` on a write that WD8302 leaves silent.
- A fact decides what it reads at the call. A format, key or comparer that arrives in a variable, a key computed by
  an expression, a selector other than a lambda that returns its parameter or one member of it, a comparer outside the
  known ones, and a source with a spread leave the fact unknown, so the use reports: `value.ToString(format, provider)`,
  `names.ToDictionary(name => name, …)` over a parameter, `pairs.ToDictionary(pair => pair.Key + "x", …)`.
  `Array.Sort(keys, items)` and `span.Sort(keys, items)` fail when the arrays differ in length, which no fact states,
  and report at every use, as do the non-generic `Array.Sort(Array)` and `ArrayList.Sort()`, whose element type the
  call does not show. `SingleOrDefault` reports, since two matches throw. No fact reads the state of a builder:
  `builder.MoveToImmutable()` reports also after as many `Add` calls as the capacity. `replacing` reads the receiver as
  the call writes it: `Encoding.UTF8.GetString(bytes)` stays silent, while `var utf8 = Encoding.UTF8;
  utf8.GetString(bytes)`, an encoding from a field or parameter, `new UTF8Encoding()` (whose default fallback also
  replaces) and `Encoding.GetEncoding(name)` report. The overloads of `Encoding` with an index and a count or a
  destination span keep reporting with any encoding, since their precondition would name the size of an argument
  other than the first, and so do the pointer overloads, next to WD8107. `TryGetBytes` and `TryGetChars` answer a
  short destination with false, so `Encoding.UTF8.TryGetBytes(chars, bytes, out var written)` stays silent. `empty` reads the receiver the same way:
  `ImmutableSortedDictionary<string, int>.Empty.WithComparers(comparer)` stays silent, while a local that holds
  `Empty` reports.
- `comparer` relies on nullable annotations, as WD8303 does. In code without them, a comparer other than a
  constant or a new object proves nothing, so `list.Sort(comparer)` over a type without `IComparable` reports there;
  over a comparable type the comparer is not needed. A type parameter counts as comparable by its
  `IComparable<T>` constraint; the code that supplies the type argument is trusted, as for every type parameter.
- WD8102 knows a hash-ordered collection by its static type. Behind an interface such as `IImmutableSet<T>`,
  `IReadOnlySet<T>` or `IReadOnlyDictionary<TKey, TValue>` it is unknown, so the rule reports the conversion to the
  interface, also when the code that receives it tests membership alone: `Has(names)` for
  `bool Has(IReadOnlySet<string> set)`. Type such a parameter as the collection. A `foreach` reports whatever its body
  does with the elements, a sum included; `Sum` itself is order-free. The rule judges a key by its type and trusts the
  comparers: an equality comparer passed to the collection can hash by a seed, and a comparer that treats distinct
  strings as equal (`StringComparer.OrdinalIgnoreCase`, a culture) keeps the first of them in hash order, in a sort or
  in `Min` and `Max`. A record struct from a referenced assembly counts as varying, since the compiler imports no
  private fields from metadata.
- WD8106 reads the key type of a sorted collection where it is created. A key typed `object`, an interface or a type
  parameter can hold strings and is not read, nor is the non-generic `System.Collections.SortedList`, whose default
  comparer also compares strings by the current culture. Setting `KeyComparer` on a builder that `CreateBuilder`
  made without a comparer leaves the report at `CreateBuilder`; pass the comparer there.
- A provider decides the culture of a call that takes one, and WD8102 takes it at its word: `double.Parse(text,
  DateTimeFormatInfo.InvariantInfo)` passes, although that provider leaves numbers to the current culture.
- Format and constant facts are decided by the runtime that runs the compiler, .NET 11 with the pinned SDK, and a
  sample stands for every value of its type: whether a format is valid does not depend on the value, apart from the
  edge of a representable range (the numeric limit above). `DateOnly`, `TimeOnly`, `Half`, `Int128`, `UInt128`,
  `nint`, `nuint` and the types of `System.Numerics` other than `BigInteger` and `Complex` have no sample, so their
  format rows report at every use; as of the 11.0.100 reference pack, `DateOnly.ToString(format)` and `DateOnly.TryParseExact` have no
  row. `ParseExact` keeps reporting with a valid constant format, since it throws on text that does not match.
- Only the rows with a hidden-unless condition (`src/Ward.Analyzers/Functional/MemberTable.tsv`,
  `src/Ward.Analyzers/Functional/MemberFacts.cs`, `src/Ward.Analyzers/Functional/FormatFacts.cs`, and
  [The member table](model/purity.md#the-member-table)) can stay silent on a `hidden` member; every other `hidden` row reports at
  every use, among them `DateTime.ToString(format)`, `ParseExact`, the `CultureInfo` lookups by name, and the
  base-`Uri` overloads of `Uri.TryCreate`.
- Results of transcendental floating-point functions (`Math.Sin`, `Math.Exp`, `Math.Pow`, …) can differ in their
  last bits between platforms. The member table gives them no `hidden` class, it records their failures at most, and
  no rule reports the difference.
- The member table rests on measurement as of 2026-11-30: two independent classification passes per member, runs
  of the disputed members in processes with other time zones and cultures, and a reflection sweep that called every
  row with edge inputs in three such processes. The sweep could not call 494 rows whose parameters are spans,
  pointers or byref-like types; those rows rest on the two passes. Three blind samples, each measured afresh, found
  a wrong class or precondition in 3 of 120 rows (2.5 %), 4 of 100 (4 %) and 3 of 100 (3.0 %), 10 of 320 in all;
  each pattern behind an error was then corrected across the table. On 2026-12-04 an audit checked all 3,740 rows
  again with a probe each on SDK 11.0.100 (linux-x64, ICU 74.2, invariant culture, UTC) and its differences were
  measured again on osx-arm64 (the table has since grown from 3,740 rows to 3,860 rows). Seventeen proposed changes
  stay out, and these uses pass for that reason. Five describe an indexer that the positional or the dictionary form
  decides before the table: `((IList)new int[2, 1])[0]` and `ArrayList.Adapter(new int[2, 1])[0]` threw
  `ArgumentException` with a `Count` of 2, and the second key without `IComparable` written through the indexer of a
  `SortedDictionary<TKey, TValue>`, a `SortedList<TKey, TValue>` or the builder of an
  `ImmutableSortedDictionary<TKey, TValue>` threw, so a read through a non-generic list that a test on `Count` guards
  and such a write pass. Two would report every `TSelf.CreateSaturating(value)` and `TSelf.CreateTruncating(value)`
  through `INumberBase<TSelf>`: 22 of the 576 pairs of System number types threw `NotSupportedException`, all among
  `BigInteger`, `NFloat`, `BFloat16`, `Decimal32`, `Decimal64` and `Decimal128`, and none of the 432 pairs with a
  source from `byte` to `Complex`; which pair a call converts is a matter of its type arguments, which are trusted.
  Five would report every `GetInterfaces`, `GetGenericArguments`, `FindInterfaces`, `GetMember` and `TypeHandle` of a
  `Type`, also `typeof(Order).GetInterfaces()`, which cannot fail: they threw on the modified type of a field, and all
  but `GetGenericArguments` on a signature type from `Type.MakeGenericMethodParameter`. One would report `SetItems`
  of an `ImmutableSortedDictionary<TKey, TValue>` by its key type, also on a dictionary created with a comparer that
  orders the keys, where it cannot fail and whose "instead" column names it as the way out. Four the audit itself rated low.
  Two proposed `Decimal64` explicit conversions to `IntPtr` and `UIntPtr` stay out because both measured machines are
  64-bit (`IntPtr.Size == 8`). The two rows of `new string(sbyte*)` keep `hidden(platform)` although linux-x64 and
  osx-arm64 both decoded the bytes as UTF-8, like `Encoding.UTF8`: no Windows machine, where the system code page could
  apply, was measured, and WD8107 reports the pointer in the core in any case. A remaining error reports correct code
  or leaves a failing use silent; correct its row, and `python3 -B scripts/member_table.py` checks the format. The active
  table invariants and runtime probes are verified by `scripts/member_table.py` and
  `tests/Ward.Functional.Tests/Shared/MemberTableRuntimeTests.cs`.
- A value returned in place of a failure, such as `-1`, `0m` or `""`, looks like any other value. No rule tells
  it from a real result.
- WD8901 reports switches in source. `[assembly: SuppressMessage("…", "WD8901")]` or `[module: …]` without a target
  switches WD8901 off for the whole compilation, its own finding included, since the compiler applies such a
  suppression to findings without a location as well (`WD8901_AssemblySuppressionOfItselfSilencesTheRule_NoReport`).
  CI checks `src/` for single-line `SuppressMessage` (including `UnconditionalSuppressMessage`) and `#pragma warning disable` suppressions of `WD8901` (`.github/workflows/ci.yml` and `.github/workflows/publish.yml`).
- The consuming project's switches live in `.editorconfig`, `.globalconfig`, the project file and `Directory.Build.*`: a
  severity, `<NoWarn>`, `<WarningsNotAsErrors>`, `<TreatWarningsAsErrors>`, and the analyzers a project references, a
  `DiagnosticSuppressor` among them. WD8901 reads none of these files; review them after an agent has worked on the repository.
- Removing `[Ward.FunctionalCore]` from a type takes it out of the core, and the core rules with it. Mark the project
  that owns the domain with `[assembly: Ward.FunctionalCore]` when no per-type attribute should exist to remove;
  the per-type attribute is the form for a project that mixes core and shell types.
- The analyzers other than WD8901 skip generated code (`GeneratedCodeAnalysisFlags.None`); WD8901 reports the marks of
  generated code over a declaration that carries `[Ward.FunctionalCore]` ([WD8901](rules/WD8901.md)). What stays a
  boundary: a file with
  `generated_code = true` in `.editorconfig` or `.globalconfig` (the consuming project's switch), marks over code
  without `[Ward.FunctionalCore]` in the marked declaration part (the generated part of a partial type whose attribute
  stands in the hand-written part, and everything under `[assembly: Ward.FunctionalCore]` alone), and the package's
  `WardTypes.cs` (exempt from the header check only when it declares only its eight types, and not counted as a user
  core type for `[assembly:]` or `[module:]` `[GeneratedCode]`). A `[GeneratedCode]` on a backing field, primary
  constructor, parameter, return value, local function, lambda, foreign target or stopped by a multi-part type removes
  no findings (Roslyn 5.12.0) and is not reported.
- A record's copy constructor is protected by the language (CS8878), so a record union can be copied by a subtype
  that WD7004 reports in its own project.
