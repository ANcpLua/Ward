Ward rules for C# you write. A build reports each as a warning; `ward explain <ID>` or docs/rules/<ID>.md has bad and good code.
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
  reports: `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now` and `DateTimeOffset.UtcNow`, where `System.TimeProvider` exists (.NET 8 and later).
  instead: Take `TimeProvider` as a constructor parameter (register `TimeProvider.System` in DI) and call `GetUtcNow()` or `GetLocalNow()`.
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
  reports: An arm or label of a `switch` over a C# 15 `union` or `closed` class that would also take a case that does not exist yet: `_`, `default:`, `var x`, `{ }`, `object`, `not Cat`, a base type every case has, or any combination that comes to the same.
  instead: Replace the pattern with the one the message gives; it can be pasted as it is.
- WD7002 Give each case of a union a label in a switch statement
  reports: A `switch` statement over a C# 15 `union` or `closed` class with a case that no label ever takes, and without a label that takes all the rest.
  instead: Add a `case` label for each case the message lists, with what the code should do for it.
- WD7003 Create a union from one of its cases
  reports: `default`, `default(Pet)`, `new Pet()` and `new()` where the type is a C# 15 `union`, also as the default value of a parameter.
  instead: For "nothing", make the type nullable (`Pet?`) and use `null`, in a conditional `(Pet?)null`; the compiler then asks each switch for a `null` arm.
