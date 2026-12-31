Ward rules for C# you write. General and union rules report as warnings, and `[Ward.FunctionalCore]` rules report as errors; `ward explain <ID>` or docs/rules/<ID>.md has bad and good code.
- WD1001 Do not swallow an exception in a catch-all
  reports: A `catch`, `catch (Exception)` or `catch (Exception ex)` without a `when` filter whose block neither throws nor reads the exception variable: an empty block, or one that only returns a constant (`return null;`, `return default;`, `return false;`, `return;`), `continue;` or `break;`.
  instead: Catch the type the code expects (`FormatException`, `IOException`, `HttpRequestException`) instead of `Exception`.
- WD1002 Give a thrown exception a message
  reports: `throw new T()` with no arguments, where `T` is a framework exception with a constructor that takes a message, such as `InvalidOperationException`, `ArgumentException`, `FormatException` or `InvalidDataException`.
  instead: Pass a message that names the value and what was expected: `$"Order {order.Id} has no lines"`.
- WD1003 Implement the member instead of throwing NotImplementedException
  reports: `throw new NotImplementedException(...)` as a statement or an expression.
  instead: Write the implementation.
- WD1004 Do not send exception details to the client
  reports: `ex.Message`, `ex.StackTrace` or `ex.ToString()` of a catch variable passed to `Results` or `TypedResults` `.BadRequest`, `.Problem`, `.StatusCode` or `.Json` (ASP.NET Core).
  instead: Log the exception: `logger.LogError(ex, "Saving order {OrderId} failed", id);`.
- WD1101 Do not drop a result value
  reports: A call used as a statement, awaited or not, whose return type is a result: `ErrorOr<T>`, `Result`, `Result<T>`, `Result<T, E>`, `Either<L, R>`, `Option<T>`, `Maybe<T>`, `OneOf<...>`, `Fin<T>`, `Outcome<...>`, `Validation<...>`, or a C# 15 `union`.
  instead: Assign the result and handle the failure: return it, match it, or map it into the caller's result.
- WD2001 Return Task from an async method
  reports: An `async void` method that is not an event handler `(object sender, EventArgs e)`, and (new in Ward) an async lambda that becomes a void-returning delegate, such as `items.ForEach(async item => await SaveAsync(item))` or an `Action` parameter.
  instead: Change `void` to `Task`.
- WD2002 Await instead of blocking in async code
  reports: `.Result`, `.Wait(...)` and `.GetAwaiter().GetResult()` on a `Task` or `ValueTask`, also after `ConfigureAwait`, `Task.WaitAll(...)`, `Task.WaitAny(...)` and `Thread.Sleep(...)`, inside an async method, async lambda or async local function, and inside a lambda passed to `Task.Run`.
  instead: `task.Result`, `task.Wait()` and `task.GetAwaiter().GetResult()` become `await task`.
- WD2003 Dispose an IAsyncDisposable with await using
  reports: A `using` declaration or statement inside async code whose type implements `IAsyncDisposable` with a `DisposeAsync` of its own, such as `FileStream`, `ZipArchive`, `NpgsqlConnection`, `AsyncServiceScope` or `CancellationTokenRegistration`.
  instead: Write `await using` in place of `using`.
- WD2004 Do not wrap request work in Task.Run
  reports: `Task.Run(...)` in a public method of an MVC controller or in a Razor Pages handler (`OnGet…`, `OnPost…`, `OnPut…`, `OnDelete…`, `OnPatch…`).
  instead: Call the method directly: `Work()`, or `await WorkAsync(cancellationToken)` where an async form exists.
- WD2005 Keep a void member that a contract requires synchronous
  reports: An `async void` method whose `void` something else requires: an override, an interface member (`ICommand.Execute`, `IDisposable.Dispose`), a partial declaration (the `partial void On...Changed` hooks CommunityToolkit.Mvvm generates), or a delegate that returns void which the same type passes it as (`new Timer(OnTick)`, an `Action` event).
  instead: Keep the member's `void`, which the interface, base class, partial declaration or delegate requires, and remove `async` from it.
- WD3001 Read the time from TimeProvider
  reports: `DateTime.Now`, `DateTime.UtcNow`, `DateTime.Today`, `DateTimeOffset.Now` and `DateTimeOffset.UtcNow`, where `System.TimeProvider` exists (.NET 8 and later, or via `Microsoft.Bcl.TimeProvider`).
  instead: Take `TimeProvider` as a constructor parameter (register `TimeProvider.System` in DI) and call `GetUtcNow()` (for UTC), `GetLocalNow()` (for local time) or `GetLocalNow().Date` (for `DateTime.Today`, or `DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime)` when a `DateOnly` works).
- WD3002 Do not assign to a primary constructor parameter
  reports: `=`, compound assignment, `??=`, `++`, `--`, deconstruction, and `ref`/`out` arguments that write a primary constructor parameter of a class, struct or record.
  instead: Return a new instance instead of changing state, as in the good example.
- WD4001 Justify an [ExcludeFromCodeCoverage] that hides branches
  reports: `[ExcludeFromCodeCoverage]` without a non-blank `Justification` (or with the placeholder `"<Pending>"`) on a type, method or property that contains `if`, `switch`, `?:`, `??`, `??=`, a loop or a `catch`.
  instead: Write a test that runs the branches, then remove the attribute.
- WD4002 Give a suppression its reason
  reports: `#pragma warning disable` without a non-blank comment on the same line, and `[SuppressMessage]` or `[UnconditionalSuppressMessage]` without a non-blank `Justification` (or with the placeholder `"<Pending>"`).
  instead: Fix the code the warning is about; `ward explain <ID>` has the fix for Ward's rules.
- WD5001 Pass SQL values as parameters
  reports: SQL assigned or appended (`=`, `+=`, `??=`) to `CommandText` of a `DbCommand` or `IDbCommand` (interpolated, joined with `+`, or via `?:`, `switch`, `??`) with a text hole in value position: anywhere inside a single-quoted literal (`'{name}'`, `LIKE '%{term}%'`, `'{file}.json'`, `SET search_path = '{schema}'`), right after `=`, `<`, `>`, `LIKE`, `ILIKE`, `SIMILAR TO`, `GLOB`, `REGEXP`, `DISTINCT FROM`, `BETWEEN` or `BETWEEN … AND`, or in an `IN (…)` or `VALUES (…)` list.
  instead: Replace each hole with a placeholder (`@name`, `$1`).
- WD5002 Quote an interpolated SQL name, or choose it in code
  reports: SQL assigned or appended (`=`, `+=`, `??=`) to `CommandText` of a `DbCommand` or `IDbCommand` (interpolated, joined with `+`, or via `?:`, `switch`, `??`) with a text hole outside value position and outside single quotes: a name (`FROM {table}`, `"{column}"`, `{alias}.id`), the unquoted value of a `SET name = …` or `SET name TO …` statement (`SET search_path = {schema}`), or any other SQL text, unless the hole is fixed in code.
  instead: Quote the name in the hole with an identifier-quoting method: `{QuoteIdentifier(tenant)}`, where `QuoteIdentifier` doubles each `"` and wraps the name in `"`, or the driver's own (`DbCommandBuilder.QuoteIdentifier`).
- WD6001 Compare immutable collections by elements, not reference
  reports: `==`, `!=`, `.Equals(...)`, `object.Equals(...)` and `EqualityComparer<T>.Default.Equals(...)` comparing two `System.Collections.Immutable` collections (`ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>`, `ImmutableQueue<T>`, `ImmutableStack<T>`, and their `IImmutable*` interfaces), or one against a compatible sequence or dictionary.
  instead: Compare elements by content: use `SequenceEqual` (or `AsSpan().SequenceEqual` on `ImmutableArray<T>`) for ordered collections, `SetEquals` for sets, and `Count` with `TryGetValue` for dictionaries.
- WD6002 Override Equals on a record with an immutable collection
  reports: A `record` or `record struct` that declares an instance property, primary constructor parameter or field of a `System.Collections.Immutable` collection type (`ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>`, `ImmutableQueue<T>`, `ImmutableStack<T>`, and their `IImmutable*` interfaces) without declaring its own `Equals` method.
  instead: Declare `Equals` and `GetHashCode` on the record comparing the collection by elements (`SequenceEqual` or `AsSpan().SequenceEqual` for ordered collections, `SetEquals` for sets, `Count` and key-value lookup for dictionaries).
- WD7001 Name the cases of a union instead of catching them all
  reports: An arm or label of a `switch` over a C# 15 `union` (including its `object`/`object?` `Value` property via `.Value`, `?.Value`, or a cast to `IUnion`) or `closed` class that would also take a case that does not exist yet: `_`, `default:`, `var x`, `{ }`, `object`, `not Cat`, a base type every case has, or any combination that comes to the same.
  instead: Replace the pattern with the one the message gives; it can be pasted as it is.
- WD7002 Give each case of a union a label in a switch statement
  reports: A `switch` statement over a C# 15 `union` (including its `object`/`object?` `Value` property via `.Value`, `?.Value`, or a cast to `IUnion`), `closed` class, constrained type parameter or upcast union with a case that no unguarded label handles, and without a label that takes all the rest.
  instead: Add an unguarded `case` label for each case the message lists, with what the code should do for it.
- WD7003 Create a union from one of its cases
  reports: `default`, `default(Pet)`, `new Pet()` and `new()` where the type is a C# 15 `union` or custom `[Union]` struct with an auto-property `Value`, also as the default value of a parameter.
  instead: For "nothing", make the type nullable (`Pet?`) and use `null`, in a conditional `(Pet?)null`; the compiler then asks each switch for a `null` arm.
- WD7004 Declare a closed class case sealed or closed
  reports: A direct subtype of a C# 15 `closed` class or record that carries neither `sealed` nor `closed`.
  instead: Add `sealed` to a leaf case.
- WD7005 Match union cases in a switch
  reports: An `is` expression whose pattern names a type, or an `as` expression, applied to a C# 15 `union`, its `object`/`object?` `Value` property (also through `?.` or a cast to `IUnion`), or a `closed` class outside a `switch`.
  instead: Replace the `is` or `as` test with a `switch` expression or `switch` statement that handles every case of the union.
- WD8101 Return a value in place of void in the functional core
  reports: Inside `[Ward.FunctionalCore]`, a `void` method, operator, local function, delegate declaration, `Action`-style delegate type, or lambda becoming a `void` delegate.
  instead: Return the computed value or updated immutable state instead of `void`.
- WD8102 Take every input of the functional core as an argument
  reports: Inside `[Ward.FunctionalCore]`, reads of hidden inputs (clock, timezone, culture, random, platform constants, process-wide state, non-deterministic `GetHashCode`, or hash-ordered collection iteration order).
  instead: Pass the value (timestamp, seed, culture, comparer) in as a parameter from the imperative shell.
- WD8103 Return every output as part of the result in the functional core
  reports: Inside `[Ward.FunctionalCore]`, a `ref` or `out` parameter on any member.
  instead: Return the outputs as a record, a tuple, `Ward.Option<T>` or `Ward.Result<T, TError>`.
- WD8104 Return a changed copy instead of writing through a parameter
  reports: Inside `[Ward.FunctionalCore]`, assignments, mutating calls or `ref`/`out` writes targeting memory reached from a parameter.
  instead: Take an immutable type (`ImmutableArray<T>`, record) and return the changed copy instead of mutating the argument.
- WD8105 Keep state as constructed and return a new instance
  reports: Inside `[Ward.FunctionalCore]`, mutations of fields, collections reached from fields, event subscriptions, `this = ...` outside struct constructors, or `field` writes outside `init`.
  instead: Return a new instance (or `this with { ...
- WD8106 Pass the culture or comparer explicitly
  reports: Inside `[Ward.FunctionalCore]`, culture-dependent formatting, parsing, string comparison, string sorting, `orderby` on strings, span binary search on strings, or sorted collections of strings without an explicit comparer.
  instead: Pass `CultureInfo.InvariantCulture` (or a culture parameter) when formatting or parsing.
- WD8107 Use spans in place of pointers and unsafe code in the functional core
  reports: Inside `[Ward.FunctionalCore]`, pointer types, function pointers, `&` address-of, `fixed`, `unsafe` modifiers/blocks, and `unsafe(...)` expressions.
  instead: Use `ReadOnlySpan<T>` / `Span<T>` instead of pointers and `unsafe`.
- WD8201 Keep fields and primary-constructor parameters immutable in the functional core
  reports: Inside `[Ward.FunctionalCore]`, a non-`readonly` non-`const` field or a primary-constructor parameter that is mutated in a member body.
  instead: Mark the field `readonly` or `const`.
- WD8202 Use init or get-only properties in the functional core
  reports: Inside `[Ward.FunctionalCore]`, any property with a `set` accessor.
  instead: Replace `set;` with `init;`, or remove `set;` for a get-only property.
- WD8203 Hold immutable collections in the functional core
  reports: Inside `[Ward.FunctionalCore]`, a field or property typed as an array, `StringBuilder`, `Memory<T>`, `ArraySegment<T>`, any `System.Collections(.Generic/.ObjectModel)` type, or an immutable collection `Builder`.
  instead: Use `ImmutableArray<T>`, `Ward.EquatableArray<T>`, `ImmutableDictionary<K, V>`, `FrozenDictionary<K, V>`, or `string`.
- WD8301 Return failures as values in the functional core
  reports: Inside `[Ward.FunctionalCore]`, `throw` statements, `throw` expressions, exception `Throw...` helpers, and calls to `[DoesNotReturn]` members.
  instead: Return `Ward.Result<T, TError>`, `Ward.Option<T>`, or a domain union carrying the failure case.
- WD8302 Use total operations in the functional core
  reports: Inside `[Ward.FunctionalCore]`, partial operations whose preconditions are not proven by a dominating guard: integer division/remainder, unchecked indexers, `First`/`Single`, `Parse`, dictionary `[]`, downcasts, covariant array stores, and partial framework members in `MemberTable.tsv`.
  instead: Guard the precondition before the call (e.g.
- WD8303 Represent missing results explicitly in the functional core
  reports: Inside `[Ward.FunctionalCore]`, returning `null` or nullable `default`, writing `T?` in a return type, or using the null-forgiving operator `!`.
  instead: Return `Ward.Option<T>` (or `Ward.Result<T, TError>` / a domain union) instead of `T?` and `null`.
- WD8304 Create an empty ImmutableArray<T> with [] or ImmutableArray<T>.Empty
  reports: Inside `[Ward.FunctionalCore]`, `default`, `default(ImmutableArray<T>)`, `new ImmutableArray<T>()`, or target-typed `new()` for `ImmutableArray<T>`.
  instead: Write `[]` or `ImmutableArray<T>.Empty` instead of `default` or `new()`.
- WD8401 Declare a core class sealed, static or closed
  reports: Inside `[Ward.FunctionalCore]`, a class or record that carries neither `sealed`, `static` nor `closed`.
  instead: Add `sealed` (or `static` for utility classes, or `closed` for union hierarchies).
- WD8405 Return a union instead of a flag tuple
  reports: Inside `[Ward.FunctionalCore]`, a tuple containing a `bool` alongside another type in a return type, property, delegate, or positional record property.
  instead: Return `Ward.Option<T>`, `Ward.Result<T, TError>`, or a domain union.
- WD8601 Work through the static type instead of testing the runtime type
  reports: Inside `[Ward.FunctionalCore]`, `is`/`as`/switch type tests, downcasts or `GetType()` on `object`, `dynamic` or type parameters, `typeof(T)` of a type parameter, and any written `dynamic`.
  instead: Model the finite set of alternatives as a `union` or `closed` class, or constrain the generic type parameter.
- WD8701 Capture a variable that is assigned once, or pass the value in
  reports: Inside `[Ward.FunctionalCore]`, a lambda, anonymous method or local function that captures a variable reassigned anywhere after declaration.
  instead: Capture a local assigned once, or pass the value as a parameter to the closure.
- WD8801 Keep Shell types and locks outside the functional core
  reports: Inside `[Ward.FunctionalCore]`, references to non-core/Shell types (I/O, HTTP, DI, reflection, concurrency primitives, unmarked project types) and `lock` statements.
  instead: Move I/O, locking and shell calls to the imperative shell and pass plain values into the core.
- WD8802 Keep asynchronous work outside the functional core
  reports: Inside `[Ward.FunctionalCore]`, references to `Task`, `ValueTask`, `IAsyncEnumerable<T>`, `IAsyncDisposable`, awaiters, and `async` lambdas or methods.
  instead: Await the asynchronous work in the shell and pass the plain value into the core.
- WD8803 Keep implementations of core types in the functional core
  reports: A type outside `[Ward.FunctionalCore]` that derives from a `[Ward.FunctionalCore]` class or implements a `[Ward.FunctionalCore]` interface.
  instead: Mark the implementing type `[Ward.FunctionalCore]` if it is pure, or use composition in the shell instead of inheritance.
- WD8901 Switch rules off in .editorconfig, not in the source of the functional core
  reports: Inside `[Ward.FunctionalCore]`, `#pragma warning disable` naming a `WD` rule or no rule, `[SuppressMessage]`/`[UnconditionalSuppressMessage]` for a `WD` rule, `[GeneratedCode]`, `<auto-generated>` headers, and generated file names covering core declarations.
  instead: Remove the suppression or generated-code mark and fix the core code as the reported rule says.
