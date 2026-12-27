# Purity classes

Every type a core member touches falls into exactly one class, tested in this order.

| Class | Types | Used from core |
| --- | --- | --- |
| **Core** | see Scope | free; the rules check it |
| **Async** | every type in `System.Threading.Tasks` and below; `IAsyncEnumerable<T>`, `IAsyncEnumerator<T>`, `IAsyncDisposable`; `System.Linq.AsyncEnumerable`; the types of `System.Runtime.CompilerServices` whose name contains `Await` or `Async` | WD8802 |
| **Pure** | the list below, plus the entries of `ward_pure_apis` | free, except the members of the member table (below) and the forms of WD8106 |
| **Shell** | everything else: other platform types, third-party types, source types outside core | WD8801 |

Pure list:

- every type in `System.Collections`, `System.Collections.Generic`, `System.Collections.ObjectModel`,
  `System.Collections.Immutable`, `System.Collections.Frozen`, `System.Numerics`, `System.Globalization`,
  `System.Buffers.Binary`, `System.Buffers.Text`, `System.Diagnostics.CodeAnalysis`, and `System.Text` with every
  namespace below it except `System.Text.Json` and `System.Text.RegularExpressions`, which are Shell with everything
  below them: serialization is the shell's job, and a regular expression can read the current culture;
- namespace `System` itself, except `Activator`, `AppContext`, `AppDomain`, `Console`, `Environment`, `GC`,
  `Random`, `TimeProvider`, `OperatingSystem`, `WeakReference`, `WeakReference<T>`, `Progress<T>`, `IProgress<T>`,
  `IServiceProvider`, `IObservable<T>`, `IObserver<T>`, `IAsyncResult`, `AsyncCallback`, `MarshalByRefObject`;
- in `System.Linq`: `Enumerable`, `ImmutableArrayExtensions`, `IGrouping<,>`, `ILookup<,>`, `Lookup<,>`,
  `IOrderedEnumerable<>`;
- in `System.Runtime.CompilerServices`: `ITuple`, `IUnion`, `FormattableStringFactory`,
  `DefaultInterpolatedStringHandler`;
- in `System.Buffers`: `SearchValues`, `SearchValues<T>`.

`ward_pure_apis` is an analyzer config key (`.globalconfig` or `.editorconfig`): a comma-separated list of full
namespace or type names that count as Pure, each namespace with everything below it. It is the door for trusted
libraries: `ward_pure_apis = NodaTime, LanguageExt`. Read it per syntax tree, with the global options as fallback.

The list lives in one file, `src/Ward.Analyzers/Functional/Purity.cs`, and this section mirrors it.

## The member table

A Pure type is trusted as a whole, except for the members in the member table.
`src/Ward.Analyzers/Functional/MemberTable.tsv` holds one row per member, sorted by documentation-comment id in
ordinal order, with four tab-separated columns: id, classes, precondition, instead; a `hidden` row that states when it
reads no hidden input has a fifth, hidden unless. The build writes the file into a UTF-8 string literal of the
analyzer DLL, so the DLL carries the table as data and reads no resource.

- **Candidate**: a public or protected method, constructor, property, indexer, operator or field of a Pure type in
  the reference pack of the pinned SDK, with at least one signal: (1) its XML documentation names an exception other
  than `ArgumentNullException` and `ObjectDisposedException`; (2) its type has a method `X` and a method `TryX`;
  (3) the hand lists of WD8102, WD8302 or WD8106 named it before the table replaced them; (4)
  `scripts/member_hand_candidates.tsv` names it, with the rule that added it, for holes in the documentation such as
  `ImmutableArray<T>.RemoveAt`; (5) it mirrors a member of `System.Linq.Enumerable` with one of the signals 1 to 4: a
  static method of another Pure type with the same name, a first parameter generic over the element type of the
  `IEnumerable<T>` that the `Enumerable` member takes first (`ImmutableArray<T>`, `ImmutableArray<T>.Builder`,
  `ReadOnlySpan<T>`), and the same other parameters, with type parameters compared by their order of appearance. As
  of the 11.0.100 reference pack, `ImmutableArrayExtensions.ToDictionary` documents no exception, while
  `Enumerable.ToDictionary` documents `ArgumentException` for a repeated key; signal 5 makes its four overloads
  candidates, and every other mirror it finds already had a signal; (6) it belongs to a generic Pure type that exposes
  a static `IsSupported` property (or is a generic static method of a Pure type taking or returning an uninstantiated
  generic form of it), excluding `IsSupported` itself and compiler-named C# 14 extension grouping members (`<G>$...`,
  covered by their static implementation accessors such as `Vector.get_E<T>`, resolved via
  `AssociatedExtensionImplementation`). On the
  11.0.100 reference pack, `System.Numerics.Vector<T>` is the only generic Pure type that declares `IsSupported`, and signal 6 adds 94 previously
  undocumented generic `Vector` / `Vector<T>` candidates (measured to throw `NotSupportedException` for unsupported
  element types across `MemberTableRuntimeTests.VectorSignal6Candidates_Measure` — which sweeps 90+ candidates via reflection plus extension properties, shift operators and `CreateHarmonicSequence` — and the targeted `Review013_Measure` / `LegacyAfter014_Measure` tests). `scripts/member_candidates.py` lists
  the candidates; two runs over one SDK write the same bytes.
- **Classes**, one or more per row:

  | Class | Meaning | Reported by |
  | --- | --- | --- |
  | `total` | a result for every argument the nullable annotations allow, which depends on the arguments and the receiver | nothing |
  | `partial` | fails for arguments of ordinary size: empty or short input, a missing or duplicate key, an index or count out of range, malformed text, a zero divisor, an invalid combination | WD8302 |
  | `limit` | fails at the edge of a numeric or representable range (Boundaries) | nothing |
  | `hidden(kind)` | the result depends on something that is not an argument: `clock`, `timezone` (the local zone), `culture` (the current culture), `platform` (byte order, pointer size, vector width, the machine's time-zone, culture or encoding data), `hash` (a per-process seed or object identity), `random`, `global` (other process-wide state) | WD8102 |
  | `effect(target)` | changes something the caller can observe besides the result, one class per target: `this` for the receiver of an instance member, a parameter name for the argument passed for it, `global` for process-wide state, written in that order with the parameters in signature order | WD8104 and WD8105 for `this` and a parameter passed by value, when the target is reached from a parameter or a field ([docs/model/reach.md](reach.md)); a `ref` or `out` argument is reported as that form. WD8102 for `global` |

- **Precondition**: on a `partial` row, the condition under which the member does not fail. Its variables are the
  parameter names, `value` for a setter, and `n`: the size of the receiver of an instance member, or of the first
  argument of a static member or constructor. It compares sums of variables and number literals (`==`, `!=`, `<`,
  `<=`, `>`, `>=`), states facts (below), which name parameters, type parameters or `this`, the receiver of an
  instance member, and joins both with `!`, `&&`, `||` and parentheses; `HasValue` alone is the precondition of
  `Nullable<T>.Value`. Examples: `min <= max` for `Math.Clamp`, `count >= 0` for `Enumerable.Range`,
  `startIndex >= 0 && length >= 0 && startIndex + length <= n` for `string.Substring(int, int)`,
  `comparable(TSource) && (nullable(TSource) || n > 0)` for `Enumerable.Min<TSource>`, `format(format)` for
  `int.ToString(string, IFormatProvider)`, `distinct(key)` for `Dictionary<TKey, TValue>.Add`, `replacing(this)` for
  `Encoding.GetString(byte[])`, `empty(this)` for `ImmutableSortedDictionary<TKey, TValue>.WithComparers`. A member
  whose failure depends on what neither a comparison nor a fact states, such as the text that `int.Parse` reads or the
  lengths of the two arrays of `Array.Sort(keys, items)`, has no precondition and reports at every use.
- **Facts**: the analyzer decides a fact at analysis time from the use: its type arguments, the nullable state of an
  argument, the value of a constant argument, or the static member that the receiver or an argument reads. A fact
  that the use does not prove is unknown, also under `!`, so it
  excuses no use. `MemberFacts.cs`, `FormatFacts.cs` and `DistinctKeys.cs` in `src/Ward.Analyzers/Functional/`
  decide them.

  | Fact | Holds when |
  | --- | --- |
  | `comparable(T)` | `Comparer<T>.Default` compares two values of the type argument for the type parameter `T` without failing: the type converts implicitly to `IComparable<T>` (its own interface, a constraint, or `IComparable<Base>` through the contravariance of `IComparable<in T>`) or, unless it is a type parameter, to `IComparable`; an enum; `Nullable<U>` or a `ValueTuple` whose type arguments are comparable, since these compare their parts with the default comparer; a `Tuple` whose parts also convert to `IComparable`, since it compares them through `Comparer<object>`. An interface, `object`, `dynamic`, `System.Enum` and `System.ValueType` can hold values of unrelated types and are not comparable |
  | `nullable(T)` | `default(T)` is null: the type argument is a reference type or `Nullable<U>`, so `Min` and `MinBy` give null for an empty source |
  | `floating(T)` | the type argument for `T` is `float` or `double`, whose division by zero gives an infinity or NaN and throws nothing, as in `floating(T) \|\| right != 0` for `Vector.Divide<T>(Vector<T>, T)`. Measured on 2026-12-05 with SDK 11.0.100 in `MemberTableRuntimeTests.VectorDivision_FloatingPointByZeroThrowsNothing`: `Vector<float>` and `Vector<double>` divided by a zero scalar or a zero vector gave infinities and NaN, while `Vector<int>` threw `DivideByZeroException` |
  | `comparer(p)` | the argument for `p` is a comparer that orders the values itself: a constant other than null, a new object, or not null by its nullable flow state, and not `Comparer<T>.Default`, which needs comparable values. The non-generic `Comparer.Default` and `Comparer.DefaultInvariant` are static fields (not properties), so they count as comparers here: `Comparer.Default` reports at its own `hidden(culture)` row and `Comparer.DefaultInvariant` reads no culture |
  | `vector(T)` | the type argument for `T` is one that `Vector<T>` supports: an integral type, `nint`, `nuint`, `float` or `double`. Any other, such as `decimal` or `char`, throws `NotSupportedException` at every operation (measured 2026-12-05 with SDK 11.0.100 in `MemberTableRuntimeTests.Review013_Measure` and `LegacyAfter014_Measure` across `Vector<T>.IsSupported` and the 24 generic `Vector` / `Vector<T>` rows), as in `vector(T) && (floating(T) \|\| right != 0)` for `Vector.Divide<T>(Vector<T>, T)` |
  | `real(T)` | the type argument for `T` is no `Complex<U>` with parts other than `double`: `double.CreateChecked` from a `Complex<float>` or `Complex<Half>` with an imaginary part throws `OverflowException`, while `Complex` and `Complex<double>` give NaN (measured 2026-12-05 with SDK 11.0.100 in `MemberTableRuntimeTests.DoubleFromComplex_Measure`). A type parameter counts as real: which pair a call converts is a matter of its type arguments, which are trusted ([Boundaries](../BOUNDARIES.md)) |
  | `culturefree(p)` | the argument for `p` is `Comparer<T>.Default` of a type whose default order reads no culture: the numeric types (also `Half`, `Int128`, `UInt128`, `BigInteger`, `BFloat16`, `Decimal32`, `Decimal64`, `Decimal128` and `NFloat`), `bool`, `char`, enums, `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `DateOnly`, `TimeOnly`, `Rune`, and `Nullable<T>` and `ValueTuple` of these. Used in the hidden-unless of the ten untyped `Array` and `ArrayList` `Sort` and `BinarySearch` overloads, `comparer(comparer) \|\| culturefree(comparer)`, since `comparer` leaves `Comparer<T>.Default` out. Measured on 2026-12-05 with SDK 11.0.100 in `MemberTableRuntimeTests.DefaultComparer_MeasureCurrentCulture` and `LegacyAfter014_Measure`: `Comparer<string>.Default` ordered "ä" before "z" under de-DE and after it under sv-SE, and the default comparers of `int`, `char`, `DateTime`, `(int, char)` and `DayOfWeek?` gave the same order under both |
  | `nullvalue(p)` | the argument for `p` is null at run time, which passes the element type check of every array: the `null` constant through any conversion, `default` of the parameter's own type (null, or a value of a value type, whose array admits no derived array), or `default(Nullable<U>)` boxed to a reference-type parameter. A `default(int)` boxed to `object` is a value. Used with `exact` on `Array.Fill` and on the setter of `ArraySegment<T>` (measured 2026-12-05 with SDK 11.0.100 in `MemberTableRuntimeTests.Review014_Measure` and `LegacyAfter014_Measure`) |
  | `exact(p)` | the array (or the array backing the `ArraySegment<T>`) that `p` (or `this`) receives is exactly the parameter's element array type at run time: its element type admits no array of a derived element type (a value type, a sealed class, `Enum`, a type parameter constrained to value types or to `Enum`), or the argument is the `null` constant, an array created in place, a local that holds, from its initializer, an array it creates with exactly that type, or a readonly field whose initializer and plain assignments in every file of its type create arrays of exactly that type and to which nothing takes a reference; or for `ArraySegment<T>` it is (directly or through a single-assignment, unaliased local) `default`, `new ArraySegment<T>()`, `ArraySegment<T>.Empty`, or constructed or implicitly converted from such an exact array (`src/Ward.Analyzers/Functional/PartialUseGuards.cs`). A writable `Span<T>` or `Memory<T>` over an array or `ArraySegment<T>` of a derived element type throws `ArrayTypeMismatchException` (measured 2026-12-05 with SDK 11.0.100 in `MemberTableRuntimeTests.WritableSpanOverACovariantArray_Measure` and `ArraySegmentForms_Measure`) |
  | `nonempty(p)` | the argument for `p` is a constant text that is not empty, also when it becomes a span, as the search text of `Replace` |
  | `format(p)` | the argument for `p` is a constant format, or an array of constant formats written in place, and a sample of the member's type accepts it: `sample.ToString(format, CultureInfo.InvariantCulture)` succeeds at analysis time. Samples exist for the integral types, `float`, `double`, `decimal`, `BigInteger`, `Complex`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid` and enums. A standard format with a precision of more than three digits is not run, since its output grows with the precision. As measured on 2026-12-01, a format that `DateTime` or `DateTimeOffset` accepts in `ToString` keeps `TryParseExact` from throwing |
  | `composite(p)` | the argument for `p` is a constant composite format, and `string.Format` with it succeeds at analysis time on samples of the arguments after it, passed one by one or as an array written in place. `string`, `bool` and `char` ignore an item's format; a value of a type without a sample needs an item without a format. A date, or a value whose static type can hold one, needs the invariant culture as provider, since the calendar of another provider can reject it. An index, alignment or precision of more than three digits is not run |
  | `invariant(p)` | the argument for `p` is `CultureInfo.InvariantCulture`. `NumberFormatInfo.InvariantInfo` and `DateTimeFormatInfo.InvariantInfo` answer for one kind of formatting each and let the other fall back to the current culture (measured 2026-12-01: `day.ToString("yyyy", NumberFormatInfo.InvariantInfo)` throws for `DateTime.MaxValue` under ar-SA), so they do not count |
  | `distinct(key)` | on an `Add(key, value)`: the use is an element of a collection initializer that creates the type declaring `Add` and gives it no entries (no arguments, a capacity, a key comparer), or a link of a chain of `Add` calls that starts at `Empty` or at a `Create` without entries, and its constant key differs from every key added before it there. A derived type can add entries or set a comparer in its constructor |
  | `distinct(source, keySelector, comparer)` | the source is an array or a collection expression without spreads, or a collection initializer of a System collection that gives it no entries, and the keys of its elements are pairwise distinct constants. Without a selector, the key is the first element of a tuple or the key of a `KeyValuePair`, written in place; a selector is a lambda that returns its parameter or one member of it. Selector and comparer are optional |
  | `samevalue(keySelector[, elementSelector][, keyComparer][, valueComparer])` | on `ImmutableDictionary.ToImmutableDictionary` and `ImmutableSortedDictionary.ToImmutableSortedDictionary`, which throw `ArgumentException` on a repeated key only when the value comparer says the new value differs from the stored one (measured 2026-12-04 with SDK 11.0.100): the value comparer is absent, `null`, `EqualityComparer<TValue>.Default` over a known reflexive value type (`string`, `bool`, `char`, integral types, `float`, `double`, `Half`, `decimal`, `Guid`, `Int128`, `UInt128`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `DateOnly`, `TimeOnly`, `Rune`, enums, `Nullable<U>` or `ValueTuple` of them), or `StringComparer.Ordinal` / `OrdinalIgnoreCase` for `string`; and either the element selector returns a constant, `default` (including `null` for any reference or nullable type, which passes regardless of whether `TValue` is reflexive), `string.Empty` or a tuple of them, or the key selector is a single-return lambda returning its parameter or an immutable path (read-only fields, `ValueTuple` fields, `KeyValuePair.Key`/`Value`, `string.Length`, or non-overridable get/init-only auto-properties, including `sealed` overrides or properties on `sealed` types) without representation-changing conversions, and either both comparers are `StringComparer.OrdinalIgnoreCase` with the element selector returning the same `string` path, or the key type has canonical equality (excluding `decimal`, floating-point types, `DateTime` and `DateTimeOffset`), the key comparer is exact (default without text in a sorted dictionary, or `StringComparer.Ordinal` for `string`), and the element selector is a pure deterministic expression over that same key path and constants |
  | `zonefree(p)`, `zoned(p)`, `dated(p)` | facts about a constant date and time format, used in hidden-unless conditions (`src/Ward.Analyzers/Functional/FormatFacts.cs`) |
  | `address(p[, kind])` | `p` is a constant ASCII URI string starting with no slash or backslash, also behind leading whitespace, which `Uri` drops, that parses cleanly with `kind` (`UriKind.Absolute` on `Uri.TryCreate(string, in UriCreationOptions, out Uri)`, or the constant defined `UriKind` argument on `Uri.TryCreate(string, UriKind, out Uri)` and `Uri.IsWellFormedUriString(string, UriKind)`) and, when absolute, is neither a file nor UNC path and uses a built-in scheme (`http`, `https`, `ws`, `wss`, `ftp`, `mailto`); matches the `Uri` rule under Constant members below |
  | `replacing(p)` | the value for `p`, or the receiver for `this`, is `Encoding.UTF8`, `Encoding.Unicode`, `Encoding.BigEndianUnicode`, `Encoding.UTF32`, `Encoding.ASCII` or `Encoding.Latin1`, read at the call. These instances replace invalid bytes, unpaired surrogates and characters they cannot encode, and they are read-only, so setting a fallback on them throws `InvalidOperationException` and their fallbacks stay as they are; `Encoding.RegisterProvider` leaves them unchanged. Measured on 2026-12-01 with SDK 11.0.100: no exception in 1,028,202 calls on each, through `GetString`, `GetChars`, `GetCharCount`, `GetBytes` and `GetByteCount` over arrays and through the `EncodingExtensions` sequence forms, with 85,817 byte arrays (every one- and two-byte sequence, 20,000 random ones) and 85,550 char arrays (every UTF-16 code unit, 20,000 random ones heavy in surrogates), and none in 3,089,412 `Encoding.Convert` calls between them; `new UTF8Encoding(false, true)` threw on 507,324 of the same calls. The span overloads `GetString` and `GetCharCount` over `ReadOnlySpan<byte>` and `GetByteCount` over `ReadOnlySpan<char>` behaved the same on a second corpus measured that day (85,793 byte spans, 85,537 char spans, built the same way): no exception on the six, and with `new UTF8Encoding(false, true)` 65,898 `DecoderFallbackException`s in each of the two decoders and 19,069 `EncoderFallbackException`s in `GetByteCount`. `TryGetBytes` and `TryGetChars` give false for a short destination and threw no exception on the six in 256,608 and 257,376 calls each, measured the same day over the same kinds of input with destinations of 0, 1 and enough elements, while `new UTF8Encoding(false, true)` threw in 35,446 and 166,221 of them. The `IBufferWriter` forms of `EncodingExtensions.GetBytes` and `GetChars` threw no exception on the six in 342,656 calls each, measured on 2026-12-04 on linux-x64 and on osx-arm64 over 85,536 char arrays and 85,792 byte arrays built the same way, each as a span and as a sequence, while `new UTF8Encoding(false, true)` threw in 164,754 of them. An encoding created with `new`, returned by `GetEncoding` or held in a variable, field or parameter can carry an exception fallback, so the fact is unknown there |
  | `empty(p)` | the value for `p`, or the receiver for `this`, is the static `Empty` of a type in `System.Collections.Immutable` or `System.Collections.Frozen`, read at the call, as in `ImmutableSortedDictionary<string, int>.Empty.WithComparers(StringComparer.Ordinal)`, the form WD8106 leads to. It holds no elements, so a member whose failure needs elements has nothing to fail on. Measured on 2026-12-01 with SDK 11.0.100: `WithComparers` of `ImmutableDictionary` and `ImmutableSortedDictionary` on `Empty`, with one or two comparers, ordinal ones, comparers that throw on every call, and a null key comparer over `object` keys, returned an empty dictionary and called no comparer; on `{ "a": 1, "A": 2 }` with `StringComparer.OrdinalIgnoreCase` both threw `ArgumentException`. A collection held in a variable, field or parameter, or returned by a call such as `Empty.Add(…)`, can hold elements, so the fact is unknown there |

  `distinct` compares keys with the dictionary's key comparer when it is known: none, a null constant,
  `EqualityComparer<T>.Default`, `Comparer<T>.Default`, `StringComparer.Ordinal` or `StringComparer.OrdinalIgnoreCase`.
  A sorted dictionary orders text by the current culture by default, so its default comparer decides no text keys. A
  constant of another runtime type than the key, such as an `int` literal for a `long` key, is not compared.
- **Hidden unless**: on a `hidden` row, the condition under which the member reads none of its hidden inputs, in the
  grammar of the precondition. WD8102 decides it the way WD8302 decides a precondition.
- **Constant members**: `src/Ward.Analyzers/Functional/ConstantMembers.cs` lists the constructors and parsers that
  the analyzer runs at analysis time, each with why it is pure: the `DateTime` and `DateTimeOffset` constructors from
  components, `TimeSpan.Parse` and `ParseExact`, the `Uri` constructors, `Guid` and `Version` from text, and `Parse`
  of the numeric types with a provider. When every argument of a use is a compile-time constant, the invariant culture
  or `TimeSpan.Zero`, and the call succeeds at analysis time, the use is a constant: neither WD8302 nor WD8102 reads
  its row. A `Uri` counts with an ASCII address that starts with no slash or backslash, also behind leading whitespace, and, when absolute, has the
  scheme `http`, `https`, `ws`, `wss`, `ftp` or `mailto` and is no file or UNC path; such an address reads neither the
  platform's path rules nor a registered parser. The analyzer calls each member directly and uses no reflection.
- **Instead**: on every row with `partial`, `hidden` or `effect(target)`, what the message tells the reader to write. On a
  `partial` row it names a test or a form that tells a missing value apart, such as a list pattern, ahead of a
  `…OrDefault` sibling, which it names for a nullable element type. It suggests no stand-in for a missing result, such
  as `GetValueOrDefault(fallback)`, since a caller cannot tell one from a real result ([Boundaries](../BOUNDARIES.md)). On the encoding
  rows with a `replacing` precondition (`replacing(this)`, `replacing(encoding)`, and both encodings of
  `Encoding.Convert`), it leads with validating the input and returning the failure before converting with a static
  encoding, and names calling the static encoding without the check as the second way for code that wants the
  replacement character.
- **Lookup**: a use finds its row by `ISymbol.GetDocumentationCommentId()` of the member's original definition, an
  extension method by its static form. A property whose getter and setter differ has one row per accessor
  (`M:T.get_X`, `M:T.set_X(…)`) in place of its `P:` row. A read looks up the getter, a write the setter, a compound
  assignment, `??=`, `++` and `--` both; each lookup tries the accessor's id first and the property's id second. An
  override that declares one accessor takes the other from the property it overrides. The analyzer computes ids from
  symbols and resolves no table id back to a symbol, since Roslyn resolves some `P:` ids to nothing
  (`P:System.Text.StringBuilder.Chars(System.Int32)`).
- **Uses**: WD8302 and WD8102 read the table for calls, method groups, constructors (target-typed `new` included),
  property and indexer accessors, fields, user-defined operators and conversions, the span conversion of an array to
  `Span<T>` as the target's `op_Implicit(T[])`, which the compiler calls for it, and the `Add` calls of a collection
  initializer. A constant operator or conversion runs no member and has no row to read, and neither has a use of a
  constant member that succeeds at analysis time. WD8104 and WD8105 read the `effect(target)` classes of calls and
  getters; WD8102 reads `effect(global)` on every use above.
- **Gate**: `python3 -B scripts/member_table.py`, run by CI and `publish.yml`, regenerates the candidates from the pinned
  SDK and fails, naming the member, when a candidate has no row, a row has no candidate, a settable property has both
  its `P:` row and accessor rows or a row for one accessor, a row breaks the format (classes, the grammar
  of the precondition and of hidden unless, the parameter and type parameter names they use, the targets of
  `effect(target)` and their order, instead), a `partial` row's
  precondition uses `comparer(...)` on a parameter of the non-generic type `System.Collections.IComparer` (since
  `comparer(...)` excludes only `Comparer<T>.Default` and treats the static fields `Comparer.Default` and
  `Comparer.DefaultInvariant` as comparers), or an entry of
  `ConstantMembers.cs` has no `partial` row. After raising the SDK pin it lists the members to classify.
