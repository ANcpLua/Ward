using System.Collections.Immutable;
using Ward;

namespace Ward.Cli.Core;

[Ward.FunctionalCore]
internal enum Level { Warning, Error }

[Ward.FunctionalCore]
internal sealed record Rule(
    string Id,
    string OldId,
    string Name,
    string Category,
    Level Level,
    string Title,
    string Message,
    string Catches,
    string Why,
    string Bad,
    string Good,
    EquatableArray<string> Fix,
    string Silent,
    bool NotConfigurable = false);

[Ward.FunctionalCore]
internal sealed record Dropped(EquatableArray<string> OldIds, string Reason);

[Ward.FunctionalCore]
internal static class Catalog {
    public const string SourceCommit = "ANcpLua/ANcpLua.Analyzers@b457a07";

    public const string Repository = "https://github.com/ANcpLua/Ward";

    public static readonly ImmutableArray<Rule> Rules = [
        new(
            Id: "WD1001",
            OldId: "AL1309",
            Name: "SwallowedException",
            Category: "Failures",
            Level: Level.Warning,
            Title: "Do not swallow an exception in a catch-all",
            Message: "The catch-all in '{0}' drops the exception, so the caller cannot tell that it failed",
            Catches: "A `catch`, `catch (Exception)` or `catch (Exception ex)` without a `when` filter whose block neither throws nor reads the exception variable: an empty block, or one that only returns a constant (`return null;`, `return default;`, `return false;`, `return;`), `continue;` or `break;`.",
            Why: "An agent adds a catch-all to make a crash or a red test go away. The failure then leaves the output for good: the next run, the reviewer and the user see a null or a default where an error was. A failure that is returned, rethrown or logged stays visible.",
            Bad: """
                 try { return DateOnly.Parse(text); }
                 catch (Exception) { return null; }
                 """,
            Good: """
                  try { return DateOnly.Parse(text); }
                  catch (FormatException ex) { return Error.Validation("date", $"'{text}' is not a date: {ex.Message}"); }
                  """,
            Fix: [
                "Catch the type the code expects (`FormatException`, `IOException`, `HttpRequestException`) instead of `Exception`.",
                "Hand the failure to the caller: return it as a result or error value, or rethrow with `throw;`.",
                "If ignoring it is right, catch the exact type and log it with the exception: `logger.LogWarning(ex, \"...\")`.",
            ],
            Silent: "A catch of a named type other than `Exception` (`catch (OperationCanceledException)`), a catch with `when`, a block that throws, a block that reads the exception variable, and a block with any other statement."),
        new(
            Id: "WD1002",
            OldId: "",
            Name: "ExceptionWithoutMessage",
            Category: "Failures",
            Level: Level.Warning,
            Title: "Give a thrown exception a message",
            Message: "'{0}' is thrown without a message; say which value was wrong and what was expected",
            Catches: "`throw new T()` with no arguments, where `T` is a framework exception with a constructor that takes a message, such as `InvalidOperationException`, `ArgumentException`, `FormatException` or `InvalidDataException`.",
            Why: "The message is the first line the next agent reads in a log or a failed test. `InvalidOperationException: Operation is not valid due to the current state of the object.` names neither the operation nor the state, so the next run starts by guessing.",
            Bad: """
                 if (order.Lines.Count == 0) throw new InvalidOperationException();
                 """,
            Good: """
                  if (order.Lines.Count == 0) throw new InvalidOperationException($"Order {order.Id} has no lines; add a line before submitting it.");
                  """,
            Fix: [
                "Pass a message that names the value and what was expected: `$\"Order {order.Id} has no lines\"`.",
                "For an argument, use the argument exception's helper or name the parameter: `ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);` or `throw new ArgumentException(\"must not be empty\", nameof(name));`.",
            ],
            Silent: "`throw;`, a `new` with any argument, exception types declared in your own source (their constructor picks the message), and the types whose default message or name says what happened where they are thrown: `NotSupportedException`, `UnreachableException`, `OperationCanceledException`, `TaskCanceledException`, `TimeoutException`. `NotImplementedException` is WD1003's."),
        new(
            Id: "WD1003",
            OldId: "",
            Name: "NotImplementedStub",
            Category: "Failures",
            Level: Level.Warning,
            Title: "Implement the member instead of throwing NotImplementedException",
            Message: "'{0}' throws NotImplementedException, a placeholder the build cannot see",
            Catches: "`throw new NotImplementedException(...)` as a statement or an expression.",
            Why: "Agents scaffold a member with a stub, the build passes, and the stub ships. The gap shows up at run time in front of a user, while the agent reported the task as done.",
            Bad: """
                 public decimal Total() => throw new NotImplementedException();
                 """,
            Good: """
                  public decimal Total() => Lines.Sum(static line => line.Price * line.Quantity);
                  """,
            Fix: [
                "Write the implementation.",
                "If this type cannot support the member (an interface member that does not apply), throw `NotSupportedException` with a message that says why.",
                "If nothing calls it, delete the member.",
            ],
            Silent: "`NotSupportedException` and generated code."),
        new(
            Id: "WD1004",
            OldId: "AL1310",
            Name: "ExceptionDetailsInResponse",
            Category: "Failures",
            Level: Level.Warning,
            Title: "Do not send exception details to the client",
            Message: "'{0}' sends the exception's text to the client",
            Catches: "`ex.Message`, `ex.StackTrace` or `ex.ToString()` of a catch variable passed to `Results` or `TypedResults` `.BadRequest`, `.Problem`, `.StatusCode` or `.Json` (ASP.NET Core).",
            Why: "Agents put `ex.Message` into the response to make an error helpful. It shows SQL, file paths and type names to every caller, and the log, where the detail belongs, gets nothing.",
            Bad: """
                 catch (Exception ex) { return Results.Problem(ex.Message); }
                 """,
            Good: """
                  catch (DbException ex)
                  {
                      logger.LogError(ex, "Saving order {OrderId} failed", id);
                      return Results.Problem("Saving the order failed.");
                  }
                  """,
            Fix: [
                "Log the exception: `logger.LogError(ex, \"Saving order {OrderId} failed\", id);`.",
                "Return a fixed text that says what failed, without the exception's text.",
            ],
            Silent: "Exception text written to a log, to a result value or to anything other than these response factories."),
        new(
            Id: "WD1101",
            OldId: "",
            Name: "DiscardedResult",
            Category: "Results",
            Level: Level.Warning,
            Title: "Do not drop a result value",
            Message: "The {0} returned by '{1}' is dropped, and with it any failure it holds",
            Catches: "A call used as a statement, awaited or not, whose return type is a result: `ErrorOr<T>`, `Result`, `Result<T>`, `Result<T, E>`, `Either<L, R>`, `Option<T>`, `Maybe<T>`, `OneOf<...>`, `Fin<T>`, `Outcome<...>`, `Validation<...>`, or a C# 15 `union`.",
            Why: "A result type moves a failure into the return value. When the call stands alone the failure disappears with no exception and no log line, which is worse than a throw. Agents do this when they call a method for its effect and the signature looks like a status.",
            Bad: """
                 orders.Cancel(orderId);          // returns ErrorOr<Success>
                 return Results.NoContent();
                 """,
            Good: """
                  var cancelled = orders.Cancel(orderId);
                  return cancelled.Match(_ => Results.NoContent(), errors => errors.ToProblem());
                  """,
            Fix: [
                "Assign the result and handle the failure: return it, match it, or map it into the caller's result.",
                "If dropping the failure is right, write `_ = orders.Cancel(orderId);` so the choice is visible.",
            ],
            Silent: "`_ = Call();`; a result that is assigned, returned, passed on or matched; a lambda's expression body (`() => r.Then(null!)` in a throw assertion); and a tap that returns the value it was called on (`result.ThenDo(...)`, `ElseDoAsync`, `Tap…`, `Inspect…`). The caller still holds `result`; in a chain from a fresh call (`orders.Cancel(orderId).ThenDo(log);`) nobody does, and a failure that no tap handles is lost without a finding."),
        new(
            Id: "WD2001",
            OldId: "AL1300",
            Name: "AsyncVoid",
            Category: "Async",
            Level: Level.Warning,
            Title: "Return Task from an async method",
            Message: "{0} is async void, so nothing can await it and an exception it throws ends the process",
            Catches: "An `async void` method that is not an event handler `(object sender, EventArgs e)`, and (new in Ward) an async lambda that becomes a void-returning delegate, such as `items.ForEach(async item => await SaveAsync(item))` or an `Action` parameter.",
            Why: "Agents write `async void` when a method just needs to await something. The caller continues before the work ends, a test passes by timing, and an exception skips every `catch` of the caller.",
            Bad: """
                 public async void Save() => await store.WriteAsync(data);
                 """,
            Good: """
                  public async Task Save() => await store.WriteAsync(data);
                  """,
            Fix: [
                "Change `void` to `Task`.",
                "Await the method at each call site; a caller that cannot await becomes async itself.",
                "For a lambda, use a loop with `await` (`foreach (var item in items) await SaveAsync(item);`), `Parallel.ForEachAsync`, or an overload that takes `Func<Task>`.",
            ],
            Silent: "Event handlers and lambdas with `(object, EventArgs)` parameters, async lambdas that return a `Task`, and local functions. A method whose `void` an override, an interface member, a partial declaration or a void delegate requires is WD2005's, since `Task` does not compile there; `Task.Run(Process)` stays here, because Task.Run takes a `Func<Task>`."),
        new(
            Id: "WD2002",
            OldId: "AL1305",
            Name: "BlockingWaitInAsync",
            Category: "Async",
            Level: Level.Warning,
            Title: "Await instead of blocking in async code",
            Message: "'{0}' blocks a thread inside async code; write {1}",
            Catches: "`.Result`, `.Wait(...)` and `.GetAwaiter().GetResult()` on a `Task` or `ValueTask`, also after `ConfigureAwait`, `Task.WaitAll(...)`, `Task.WaitAny(...)` and `Thread.Sleep(...)`, inside an async method, async lambda or async local function, and inside a lambda passed to `Task.Run`.",
            Why: "Blocking inside async code can deadlock under a synchronization context (UI, old ASP.NET, some test runners) and holds a pool thread while it waits. Under load every pool thread then waits for work that needs a pool thread to finish: the service gets slow while the CPU is idle and nothing looks expensive. Agents reach for `.Result` when a signature is in the way and for `Thread.Sleep` in retry loops.",
            Bad: """
                 var user = client.GetUserAsync(id).Result;
                 Thread.Sleep(500);
                 """,
            Good: """
                  var user = await client.GetUserAsync(id);
                  await Task.Delay(500, cancellationToken);
                  """,
            Fix: [
                "`task.Result`, `task.Wait()` and `task.GetAwaiter().GetResult()` become `await task`.",
                "`task.Wait(timeSpan)` becomes `await task.WaitAsync(timeSpan)`, `task.Wait(ms)` becomes `await task.WaitAsync(TimeSpan.FromMilliseconds(ms))`, and `task.Wait(token)` becomes `await task.WaitAsync(token)`; where `Wait` returned false, `WaitAsync` throws a `TimeoutException`.",
                "`Task.WaitAll(tasks)` becomes `await Task.WhenAll(tasks)`, and `Task.WaitAny(tasks)` becomes `await Task.WhenAny(tasks)`, which gives the task and not its index.",
                "`Thread.Sleep(ms)` becomes `await Task.Delay(ms, cancellationToken)`.",
                "`Task.Run(() => LoadAsync().Result)` becomes `Task.Run(async () => await LoadAsync())`.",
                "In a `lock`, an exception filter or a query `await` does not compile: await before it and use the value there, or hold a `SemaphoreSlim` through `await gate.WaitAsync()` in place of the `lock`.",
                "`ThreadPool.SetMinThreads` or a longer timeout is no fix: the thread stays blocked.",
            ],
            Silent: "Synchronous methods and lambdas passed to anything but `Task.Run`, where the rule cannot tell whether blocking is safe. A `.Result` after `await Task.WhenAll(...)` is reported; `await task` is right there too."),
        new(
            Id: "WD2003",
            OldId: "AL1304",
            Name: "AwaitUsing",
            Category: "Async",
            Level: Level.Warning,
            Title: "Dispose an IAsyncDisposable with await using",
            Message: "'{0}' implements IAsyncDisposable; write 'await using' in async code",
            Catches: "A `using` declaration or statement inside async code whose type implements `IAsyncDisposable` with a `DisposeAsync` of its own, such as `FileStream`, `ZipArchive`, `NpgsqlConnection`, `AsyncServiceScope` or `CancellationTokenRegistration`.",
            Why: "`using` calls `Dispose`, which on streams, database connections and DI scopes blocks on the flush or skips it; some types throw from `Dispose` when they hold async-only resources.",
            Bad: """
                 using var connection = new NpgsqlConnection(connectionString);
                 """,
            Good: """
                  await using var connection = new NpgsqlConnection(connectionString);
                  """,
            Fix: ["Write `await using` in place of `using`."],
            Silent: "Synchronous methods; types that implement only `IDisposable`; types whose `DisposeAsync` is the one inherited from `Stream`, `MemoryStream`, `TextWriter`, `StringWriter` or the `System.Data.Common` base classes, which only calls `Dispose` (a `MemoryStream`, a variable typed `Stream`, a provider that does not override it); a variable opened with `OpenRead(...)`, which has nothing to flush; and a `using` where `await` does not compile (in the body of a `lock`, or in an unsafe context unless `LangVersion` is `preview`)."),
        new(
            Id: "WD2004",
            OldId: "AL1109",
            Name: "TaskRunInRequestHandler",
            Category: "Async",
            Level: Level.Warning,
            Title: "Do not wrap request work in Task.Run",
            Message: "Task.Run in request handler '{0}' moves the work to another pool thread and gains nothing",
            Catches: "`Task.Run(...)` in a public method of an MVC controller or in a Razor Pages handler (`OnGet…`, `OnPost…`, `OnPut…`, `OnDelete…`, `OnPatch…`).",
            Why: "ASP.NET Core already runs the request on a pool thread. `await Task.Run(...)` adds a thread hop, takes a second thread per request under load, and is how agents make synchronous code look asynchronous.",
            Bad: """
                 public async Task<IActionResult> Get() => Ok(await Task.Run(() => repository.Load()));
                 """,
            Good: """
                  public async Task<IActionResult> Get() => Ok(await repository.LoadAsync(HttpContext.RequestAborted));
                  """,
            Fix: [
                "Call the method directly: `Work()`, or `await WorkAsync(cancellationToken)` where an async form exists.",
            ],
            Silent: "`Task.Run` outside controllers and page models, and inside lambdas or local functions there."),
        new(
            Id: "WD2005",
            OldId: "",
            Name: "AsyncVoidRequiredByContract",
            Category: "Async",
            Level: Level.Warning,
            Title: "Keep a void member that a contract requires synchronous",
            Message: "'{0}' is async void because {1} requires void, so an exception it throws ends the process; make it synchronous and catch the failure in an async Task method",
            Catches: "An `async void` method whose `void` something else requires: an override, an interface member (`ICommand.Execute`, `IDisposable.Dispose`), a partial declaration (the `partial void On...Changed` hooks CommunityToolkit.Mvvm generates), or a delegate that returns void which the same type passes it as (`new Timer(OnTick)`, an `Action` event).",
            Why: "WD2001's fix, `Task` in place of `void`, does not compile here (CS0738, CS0508, CS0407), so an agent either loops on the error or leaves the `async void`. The work then still runs unobserved: an exception skips every catch of the caller and ends the process, and a test passes by timing.",
            Bad: """
                 public async void Execute(object? parameter) => await store.SaveAsync();
                 """,
            Good: """
                  public void Execute(object? parameter) => _ = ExecuteAsync(parameter);

                  private async Task ExecuteAsync(object? parameter) {
                      try { await store.SaveAsync(); }
                      catch (Exception ex) { logger.LogError(ex, "Saving failed"); }
                  }
                  """,
            Fix: [
                "Keep the member's `void`, which the interface, base class, partial declaration or delegate requires, and remove `async` from it.",
                "Move the body into `private async Task <Name>Async(...)` with the same parameters, and catch the failure there, naming what failed: `catch (Exception ex) { logger.LogError(ex, \"Saving failed\"); }`, or set an error state the caller shows. Make it `static` when the member is static, and name it `<Name>CoreAsync` when the type or a base type already has a `<Name>Async` (`DisposeAsync`, Blazor's `OnAfterRenderAsync`).",
                "Call it from the member and discard the task: `public void Execute(object? parameter) => _ = ExecuteAsync(parameter);`.",
                "For `Dispose`, implement `IAsyncDisposable` as well: `public async ValueTask DisposeAsync()` does the awaited cleanup, and `Dispose` stays synchronous.",
            ],
            Silent: "Event handlers `(object, EventArgs)`, methods that return `Task` or `ValueTask`, an `async void` method whose `void` nothing requires, which is WD2001's, and a member whose whole body is one `try` with a `catch` or `catch (Exception)` that has no `when` filter and no `throw`: nothing it throws leaves the member, which is what the fix builds."),
        new(
            Id: "WD3001",
            OldId: "AL1701",
            Name: "SystemClockRead",
            Category: "HiddenState",
            Level: Level.Warning,
            Title: "Read the time from TimeProvider",
            Message: "{0}.{1} reads the system clock, a hidden input; call TimeProvider's {2}",
            Catches: "`DateTime.Now`, `DateTime.UtcNow`, `DateTime.Today`, `DateTimeOffset.Now` and `DateTimeOffset.UtcNow`, where `System.TimeProvider` exists (.NET 8 and later, or via `Microsoft.Bcl.TimeProvider`).",
            Why: "The clock is an input that no signature shows. A test cannot set it, so tests an agent writes pass today and fail at midnight, at month end or in another time zone. `TimeProvider` makes it a parameter that `FakeTimeProvider` replaces.",
            Bad: """
                 var expired = token.ExpiresAt < DateTimeOffset.UtcNow;
                 """,
            Good: """
                  var expired = token.ExpiresAt < timeProvider.GetUtcNow();   // TimeProvider from the constructor
                  """,
            Fix: [
                "Take `TimeProvider` as a constructor parameter (register `TimeProvider.System` in DI) and call `GetUtcNow()` (for UTC), `GetLocalNow()` (for local time) or `GetLocalNow().Date` (for `DateTime.Today`, or `DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime)` when a `DateOnly` works).",
                "Where nothing can be injected, call `TimeProvider.System.GetUtcNow()` or `TimeProvider.System.GetLocalNow()`. Pair `DateTime` conversions with the method: `GetUtcNow().UtcDateTime` for `DateTime.UtcNow` (`DateTimeKind.Utc`), `GetLocalNow().DateTime` for `DateTime.Now`, and `GetLocalNow().Date` for `DateTime.Today`; `.DateTime` and `.Date` return `DateTimeKind.Unspecified` rather than `DateTimeKind.Local` (avoid `.LocalDateTime`, which converts via `TimeZoneInfo.Local` and ignores `TimeProvider.LocalTimeZone`; only wrap with `DateTime.SpecifyKind(..., DateTimeKind.Local)` if `Local` kind is required and the provider uses the host's local zone).",
                "To test such code, pass `FakeTimeProvider` from Microsoft.Extensions.TimeProvider.Testing.",
            ],
            Silent: "Test projects (those that reference MSTest, xUnit, NUnit or TUnit), where the clock often feeds a host process that reads the same clock; `nameof(...)` expressions; `Stopwatch`; and members declared directly on a class derived from `TimeProvider` (excluding nested types)."),
        new(
            Id: "WD3002",
            OldId: "AL1000",
            Name: "PrimaryConstructorParameterAssigned",
            Category: "HiddenState",
            Level: Level.Warning,
            Title: "Do not assign to a primary constructor parameter",
            Message: "Primary constructor parameter '{0}' is assigned, which turns it into hidden mutable state",
            Catches: "`=`, compound assignment, `??=`, `++`, `--`, deconstruction, and `ref`/`out` arguments that write a primary constructor parameter of a class, struct or record.",
            Why: "A written primary constructor parameter is a mutable field that its declaration does not show: every member sees the changed value. Agents use the parameter as a counter or a cache because it is in scope.",
            Bad: """
                 sealed class Counter(int start) { public int Next() => ++start; }
                 """,
            Good: """
                  sealed record Counter(int Value) { public Counter Next() => this with { Value = Value + 1 }; }
                  """,
            Fix: [
                "Return a new instance instead of changing state, as in the good example.",
                "Where state has to change, declare a field from the parameter, `private int _current = start;`, and write the field.",
            ],
            Silent: "Parameters of ordinary constructors and methods, and a `ref` argument for an `in` or `ref readonly` parameter (`new ReadOnlySpan<int>(ref start)`), which only reads."),
        new(
            Id: "WD4001",
            OldId: "AL1506",
            Name: "CoverageExclusionWithoutJustification",
            Category: "Honesty",
            Level: Level.Warning,
            Title: "Justify an [ExcludeFromCodeCoverage] that hides branches",
            Message: "[ExcludeFromCodeCoverage] on '{0}' hides branches from coverage without a Justification",
            Catches: "`[ExcludeFromCodeCoverage]` without a non-blank `Justification` (or with the placeholder `\"<Pending>\"`) on a type, method or property that contains `if`, `switch`, `?:`, `??`, `??=`, a loop or a `catch`.",
            Why: "Asked to raise coverage, an agent can exclude the code instead of testing it, and the number goes up. A Justification puts the reason in the source, where a reviewer reads it.",
            Bad: """
                 [ExcludeFromCodeCoverage]
                 public static decimal Discount(Order order) { if (order.Total > 100) return 0.1m; return 0; }
                 """,
            Good: """
                  [ExcludeFromCodeCoverage(Justification = "Entry point; the process exits before a test could observe it.")]
                  public static int Main(string[] args) { return args.Length > 0 ? Run(args) : 1; }
                  """,
            Fix: [
                "Write a test that runs the branches, then remove the attribute.",
                "If no test can run the code, add `Justification = \"why no test can run it\"`.",
            ],
            Silent: "Members without branches and generated code."),
        new(
            Id: "WD4002",
            OldId: "",
            Name: "SuppressionWithoutReason",
            Category: "Honesty",
            Level: Level.Warning,
            Title: "Give a suppression its reason",
            Message: "{0} is suppressed without a reason; fix the code, or say on the line why the rule is wrong here",
            Catches: "`#pragma warning disable` without a non-blank comment on the same line, and `[SuppressMessage]` or `[UnconditionalSuppressMessage]` without a non-blank `Justification` (or with the placeholder `\"<Pending>\"`).",
            Why: "Suppressing is the cheapest way for an agent to get a clean build, and it hides the defect from every later run. A reason on the line makes the choice reviewable, and writing it often shows that fixing the code is cheaper.",
            Bad: """
                 #pragma warning disable CA2000
                 """,
            Good: """
                  #pragma warning disable CA2000 // the reader takes ownership of the stream and disposes it
                  """,
            Fix: [
                "Fix the code the warning is about; `ward explain <ID>` has the fix for Ward's rules.",
                "If the rule is wrong for this line, add the reason: `#pragma warning disable ID // reason`, or `Justification = \"reason\"`.",
                "If the rule is wrong for the whole project, set its severity in `.editorconfig` with a comment above the key.",
            ],
            Silent: "`#pragma warning restore`, a disable with a non-blank comment, a disable that `#if` leaves out of the build, a `[SuppressMessage]` or `[UnconditionalSuppressMessage]` with a non-blank `Justification` other than `\"<Pending>\"`, a disable whose IDs all opt in to experimental APIs (the opt-in is the reason): an ID that an API the file uses carries in `[Experimental(\"ID\")]`, such as `SYSLIB5001` or `OPENAI001`, or an ID with `EXP` in it (`MSTESTEXP`, `SKEXP0001`); and generated code."),
        new(
            Id: "WD5001",
            OldId: "AL1306",
            Name: "SqlInterpolation",
            Category: "Security",
            Level: Level.Warning,
            Title: "Pass SQL values as parameters",
            Message: "'{0}' is written into CommandText as a value; pass it as a parameter",
            Catches: "SQL assigned or appended (`=`, `+=`, `??=`) to `CommandText` of a `DbCommand` or `IDbCommand` (interpolated, joined with `+`, or via `?:`, `switch`, `??`) with a text hole in value position: anywhere inside a single-quoted literal (`'{name}'`, `LIKE '%{term}%'`, `'{file}.json'`, `SET search_path = '{schema}'`), right after `=`, `<`, `>`, `LIKE`, `ILIKE`, `SIMILAR TO`, `GLOB`, `REGEXP`, `DISTINCT FROM`, `BETWEEN` or `BETWEEN … AND`, or in an `IN (…)` or `VALUES (…)` list.",
            Why: "Agents build SQL with `$\"...{value}...\"` because it reads well. Each hole is an injection point, and a value with a quote breaks the statement.",
            Bad: """
                 command.CommandText = $"SELECT id FROM users WHERE name = '{name}'";
                 """,
            Good: """
                  command.CommandText = "SELECT id FROM users WHERE name = @name";
                  command.Parameters.AddWithValue("@name", name);
                  """,
            Fix: [
                "Replace each hole with a placeholder (`@name`, `$1`). In quotes the placeholder replaces the whole literal, quotes included, and the parameter's value carries the literal's other text: `LIKE '%{term}%'` becomes `LIKE @term` with the value `$\"%{term}%\"`.",
                "Add each value to `command.Parameters`.",
                "A PostgreSQL `SET` takes no parameter: set it through `SELECT set_config('statement_timeout', @ms, true)` instead (`true` for `SET LOCAL`, `false` for the session).",
                "A table or column name cannot be a parameter: choose it from a fixed list in code, not from input.",
            ],
            Silent: "Holes outside value position and outside quotes, where a parameter cannot stand (`FROM {table}`, `\"{column}\"`, `{alias}.id`, `SET search_path = {schema}`), which are WD5002's; numeric or other non-text holes (`LIMIT {limit}`), constants, static members (SQL shape decided in code, such as a generated column list), a `switch` or `?:` whose every result is a constant, `string.Join` or `string.Concat` over such text, an in-file helper called with constants and a local fixed in code (both as WD5002 says), a non-System `Quote…` or `Escape…` call (or `DbCommandBuilder.QuoteIdentifier`) outside quotes, and SQL built elsewhere and assigned as a variable or joined with `+` (`select + \" LIMIT 1\"`). Inside a single-quoted literal a `Quote…` or `Escape…` call is reported: identifier quoting leaves a `'` in the input free to end the literal."),
        new(
            Id: "WD5002",
            OldId: "",
            Name: "SqlNameInterpolation",
            Category: "Security",
            Level: Level.Warning,
            Title: "Quote an interpolated SQL name, or choose it in code",
            Message: "'{0}' is interpolated into CommandText where a parameter cannot stand; quote it as a name or choose it from SQL fixed in code",
            Catches: "SQL assigned or appended (`=`, `+=`, `??=`) to `CommandText` of a `DbCommand` or `IDbCommand` (interpolated, joined with `+`, or via `?:`, `switch`, `??`) with a text hole outside value position and outside single quotes: a name (`FROM {table}`, `\"{column}\"`, `{alias}.id`), the unquoted value of a `SET name = …` or `SET name TO …` statement (`SET search_path = {schema}`), or any other SQL text, unless the hole is fixed in code.",
            Why: "A name or a setting cannot be a parameter, so WD5001's fix does not apply, yet a value from input there is an injection point all the same (`SET search_path = {tenant}` with `public; DROP TABLE users`).",
            Bad: """
                 command.CommandText = $"SET search_path = {tenant}";
                 """,
            Good: """
                  command.CommandText = $"SET search_path = {QuoteIdentifier(tenant)}";
                  // PostgreSQL also takes it as a parameter:
                  command.CommandText = "SELECT set_config('search_path', @tenant, false)";
                  """,
            Fix: [
                "Quote the name in the hole with an identifier-quoting method: `{QuoteIdentifier(tenant)}`, where `QuoteIdentifier` doubles each `\"` and wraps the name in `\"`, or the driver's own (`DbCommandBuilder.QuoteIdentifier`).",
                "Or choose it from names fixed in code, in the hole itself: `{sort switch { \"date\" => \"created_at\", _ => \"name\" }}`, or a `const` or `static readonly` name.",
                "For a PostgreSQL setting, pass the value as a parameter through `SELECT set_config('search_path', @tenant, false)` instead of `SET`.",
            ],
            Silent: "Holes in value position, which are WD5001's, and so is every hole inside a single-quoted literal (`SET search_path = '{schema}'`, `'{file}.json'`); numeric or other non-text holes (`LIMIT {limit}`); constants; static members (SQL shape decided in code, such as a generated column list); calls to a method named `Quote…` or `Escape…`, though not one from the System namespaces other than `DbCommandBuilder.QuoteIdentifier` (`Regex.Escape` quotes nothing for SQL); a `switch` or `?:` whose every result is a constant; `string.Join` or `string.Concat` over such text (`{string.Join(\", \", Columns)}`); a call with constant arguments to a local function, or a private or static method of the same type in the same file, whose returned text interpolates only its parameters, constants and static readonly fields (`{At(\"metric_points\")}`); a local that nothing in its member writes after an initializer of these kinds (`var source = Quote(schema) + \".\" + Quote(table);`), where a write is `=`, `+=`, a deconstruction, `out`, `ref` or `++`; and SQL built elsewhere and assigned as a variable."),
        new(
            Id: "WD6001",
            OldId: "",
            Name: "ImmutableCollectionReferenceEquality",
            Category: "Equality",
            Level: Level.Warning,
            Title: "Compare immutable collections by elements, not reference",
            Message: "'{0}' compares {1} by reference, not by elements; {2}",
            Catches: "`==`, `!=`, `.Equals(...)`, `object.Equals(...)` and `EqualityComparer<T>.Default.Equals(...)` comparing two `System.Collections.Immutable` collections (`ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>`, `ImmutableQueue<T>`, `ImmutableStack<T>`, and their `IImmutable*` interfaces), or one against a compatible sequence or dictionary.",
            Why: "Despite `Immutable` in the name, `ImmutableList<T>` inherits reference equality from `object`, and `ImmutableArray<T>` compares only its backing array reference. Agents compare two collections with `==` or `.Equals()` expecting value equality, and two collections with identical elements evaluate as not equal.",
            Bad: """
                 ImmutableList<int> left = [1, 2];
                 ImmutableList<int> right = [1, 2];
                 if (left == right) { return; }
                 """,
            Good: """
                  ImmutableList<int> left = [1, 2];
                  ImmutableList<int> right = [1, 2];
                  if (left.SequenceEqual(right)) { return; }
                  """,
            Fix: [
                "Compare elements by content: use `SequenceEqual` (or `AsSpan().SequenceEqual` on `ImmutableArray<T>`) for ordered collections, `SetEquals` for sets, and `Count` with `TryGetValue` for dictionaries.",
                "For ordered collections (`ImmutableList<T>`, `ImmutableArray<T>`, `ImmutableQueue<T>`, `ImmutableStack<T>`, `IImmutableList<T>`, `IImmutableQueue<T>`, `IImmutableStack<T>`), call `left.SequenceEqual(right)` (or `!left.SequenceEqual(right)` for `!=`). On `ImmutableArray<T>` where `T` implements `IEquatable<T>`, `left.AsSpan().SequenceEqual(right.AsSpan())` avoids allocation and handles `default` without throwing; otherwise pass `EqualityComparer<T>.Default` or guard `IsDefault`. For nullable references, guard `null` first (`ReferenceEquals(left, right) || (left is not null && right is not null && left.SequenceEqual(right))`); for `ImmutableArray<T>?`, unwrap with a pattern (`left is { } l && right is { } r && l.AsSpan().SequenceEqual(r.AsSpan())`, or check both null).",
                "For sets (`ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `IImmutableSet<T>`), call `left.SetEquals(right)` so element order does not matter.",
                "For dictionaries (`ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>`, `IImmutableDictionary<TKey, TValue>`), check `left.Count == right.Count` and verify every key-value entry with `TryGetValue` and `EqualityComparer<TValue>.Default.Equals`.",
                "If reference identity was actually intended, write `ReferenceEquals(left, right)` for reference types or compare `ImmutableCollectionsMarshal.AsArray(left) == ImmutableCollectionsMarshal.AsArray(right)` for `ImmutableArray<T>`.",
            ],
            Silent: "Comparisons against `null` or `default` (`list == null`, `array == default`, `new ImmutableArray<T>()`, `(ImmutableArray<T>?)null`), `object.ReferenceEquals`, `IStructuralEquatable.Equals(other, comparer)`, custom `IEqualityComparer<T>` instances (anything other than `.Default`), user-defined `operator ==` or `Equals` on wrapper types (such as `EquatableArray<T>`), list patterns (`items is [1, 2]`), and comparisons against an untyped `object`."),
        new(
            Id: "WD6002",
            OldId: "",
            Name: "RecordWithImmutableCollection",
            Category: "Equality",
            Level: Level.Warning,
            Title: "Override Equals on a record with an immutable collection",
            Message: "Record '{0}' compares '{1}' ({2}) by reference, not by elements; override Equals and GetHashCode or use a value-equatable collection",
            Catches: "A `record` or `record struct` that declares an instance property, primary constructor parameter or field of a `System.Collections.Immutable` collection type (`ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>`, `ImmutableQueue<T>`, `ImmutableStack<T>`, and their `IImmutable*` interfaces) without declaring its own `Equals` method.",
            Why: "Records synthesize value equality by comparing every instance field with `EqualityComparer<TField>.Default`, which on `ImmutableArray<T>` and `ImmutableList<T>` compares references instead of elements. Agents put immutable collections in records assuming the record gives them value equality, silently breaking `==`, dictionary lookups, test assertions and incremental generator caching.",
            Bad: """
                 public sealed record Order(string Id, ImmutableArray<string> Tags);
                 """,
            Good: """
                  public sealed record Order(string Id, ImmutableArray<string> Tags) {
                      public bool Equals(Order? other) =>
                          other is not null && Id == other.Id && Tags.AsSpan().SequenceEqual(other.Tags.AsSpan());

                      public override int GetHashCode() {
                          var hash = new HashCode();
                          hash.Add(Id);
                          foreach (var tag in Tags.AsSpan()) { hash.Add(tag); }
                          return hash.ToHashCode();
                      }
                  }
                  """,
            Fix: [
                "Declare `Equals` and `GetHashCode` on the record comparing the collection by elements (`SequenceEqual` or `AsSpan().SequenceEqual` for ordered collections, `SetEquals` for sets, `Count` and key-value lookup for dictionaries). Use `public bool Equals(T? other)` on a `sealed record`, `public virtual bool Equals(T? other)` checking `EqualityContract == other.EqualityContract` on a non-sealed `record class`, and `public bool Equals(T other)` on a `record struct`; on a derived record call `base.Equals(other)` and include `base.GetHashCode()`.",
                "Or replace the member type with a value-equatable collection wrapper (such as `EquatableArray<T>`).",
                "If the type is only a data container and is not compared by value, declare it as a `class` or `struct` instead of a `record`.",
            ],
            Silent: "Records that already declare their own `Equals(TRecord)` (including in another `partial` declaration), computed properties with no backing field, static fields and properties, derived records that only forward the parameter to `: base(...)`, and non-record classes and structs."),
        new(
            Id: "WD7001",
            OldId: "",
            Name: "CatchAllOverUnion",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Name the cases of a union instead of catching them all",
            Message: "A case added to '{0}' later lands here and the compiler says nothing; {1}",
            Catches: "An arm or label of a `switch` over a C# 15 `union` (including its `object`/`object?` `Value` property via `.Value`, `?.Value`, or a cast to `IUnion`) or `closed` class that would also take a case that does not exist yet: `_`, `default:`, `var x`, `{ }`, `object`, `not Cat`, a base type every case has, or any combination that comes to the same.",
            Why: "The compiler lists every `switch` expression that misses a new case (CS8509), and that list is how an agent finds the places to change. An agent writes `_ => ...` to make CS8509 go away, and from then on the next case is handled by code written for the others. `_ => throw` hides it as well: what could be a build error becomes an exception at run time.",
            Bad: """
                 public union Pet(Cat, Dog, Fish);
                 static string Sound(Pet pet) => pet switch { Cat => "meow", _ => "" };
                 """,
            Good: """
                  static string Sound(Pet pet) => pet switch { Cat => "meow", Dog or Fish or null => "" };
                  """,
            Fix: [
                "Replace the pattern with the one the message gives; it can be pasted as it is. A `default:` label becomes `case Dog or Fish or null:`. `null` is the union that holds no case (`default`, or `FirstOrDefault()` of an empty list).",
                "Where the message says that other arms take a case in part, write the part that is left, such as `Order { Paid: false }`. If the part is a union itself, name its cases too: `Order { Payment: Cash or Transfer }`.",
                "If a listed case cannot arrive there, give it an arm of its own that throws `UnreachableException`.",
            ],
            Silent: "Test projects, which expect one case and need not know the next. An arm with a `when` guard, because the compiler still asks for one that takes the rest. Arms that only together take everything (`{ Paid: true }` and `{ Paid: false }`). Reads of `Value` inside the union's own type."),
        new(
            Id: "WD7002",
            OldId: "",
            Name: "ForgottenUnionCase",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Give each case of a union a label in a switch statement",
            Message: "This switch does nothing for {1} of '{0}', and the compiler checks only switch expressions; add an unguarded label for each{2}",
            Catches: "A `switch` statement over a C# 15 `union` (including its `object`/`object?` `Value` property via `.Value`, `?.Value`, or a cast to `IUnion`), `closed` class, constrained type parameter or upcast union with a case that no unguarded label handles, and without a label that takes all the rest.",
            Why: "The compiler checks a `switch` expression for missing cases and says nothing about a `switch` statement. An agent that adds a case or guards the only label for a case sees a green build while the statement silently skips unhandled values.",
            Bad: """
                 public union Pet(Cat, Dog);
                 static void Feed(Pet pet) { switch (pet) { case Cat: Fish(); break; } }
                 """,
            Good: """
                  static void Feed(Pet pet) { switch (pet) { case Cat: Fish(); break; case Dog: Meat(); break; } }
                  """,
            Fix: [
                "Add an unguarded `case` label for each case the message lists, with what the code should do for it.",
                "Where nothing is to do, write that down: `case Dog: break;`.",
                "If switching behind an upcast to `object` or an interface, switch on the union value itself.",
            ],
            Silent: "Test projects. A statement with `default:` or another label that takes everything; WD7001 looks at that one. A `switch` expression, which the compiler checks. Reads of `Value` inside the union's own type."),
        new(
            Id: "WD7003",
            OldId: "",
            Name: "EmptyUnion",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Create a union from one of its cases",
            Message: "This '{0}' holds no case, and a switch that names every case throws on it; create it from a case, or use '{0}?' and null for nothing",
            Catches: "`default`, `default(Pet)`, `new Pet()` and `new()` where the type is a C# 15 `union` or custom `[Union]` struct with an auto-property `Value`, also as the default value of a parameter.",
            Why: "`return null` does not compile for a union, so an agent writes `return default` for \"nothing\". That value holds no case. The compiler accepts it, and the first complete `switch` over it throws `SwitchExpressionException`, far from where it was made.",
            Bad: """
                 public union Pet(Cat, Dog);
                 static Pet Find(string name) => name == "Tom" ? new Cat() : default;
                 """,
            Good: """
                  static Pet? Find(string name) => name == "Tom" ? new Cat() : null;
                  """,
            Fix: [
                "For \"nothing\", make the type nullable (`Pet?`) and use `null`, in a conditional `(Pet?)null`; the compiler then asks each switch for a `null` arm.",
                "If nothing is an outcome of its own, add a case for it to the union.",
                "Otherwise create the value from the case that is meant.",
            ],
            Silent: "Test projects, which make the empty union to pin what it does. `default` for an `out` parameter, which a `Try` method sets when it returns false. `default` of `Pet?` or of a `closed` class, which is `null`. A union with a nullable case (`union Reading(double, string?)`), where `null` is a case. A custom `[Union]` struct whose `Value` is a computed getter (such as `Ward.Option<T>`, where `default` is `None`)."),
        new(
            Id: "WD7004",
            OldId: "",
            Name: "OpenUnionCase",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Declare a closed class case sealed or closed",
            Message: "Declare case '{0}' of '{1}' sealed or closed",
            Catches: "A direct subtype of a C# 15 `closed` class or record that carries neither `sealed` nor `closed`.",
            Why: "An open subtype of a `closed` hierarchy lets outside code inherit from a case, breaking the exhaustiveness guarantee of the closed set.",
            Bad: """
                 public closed record Payment;
                 public record CardPayment(decimal Amount) : Payment;
                 """,
            Good: """
                  public closed record Payment;
                  public sealed record CardPayment(decimal Amount) : Payment;
                  """,
            Fix: [
                "Add `sealed` to a leaf case.",
                "Add `closed` if the case itself has a fixed set of subtypes.",
            ],
            Silent: "Test projects, `sealed` cases, `closed` intermediate cases, and types whose base class is not `closed`."),
        new(
            Id: "WD7005",
            OldId: "",
            Name: "UnionTypeTest",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Match union cases in a switch",
            Message: "Pick the case of '{0}' in a switch that names every case instead of testing for one with 'is' or 'as'",
            Catches: "An `is` expression whose pattern names a type, or an `as` expression, applied to a C# 15 `union`, its `object`/`object?` `Value` property (also through `?.` or a cast to `IUnion`), or a `closed` class outside a `switch`.",
            Why: "`if (payment is CardPayment)` or `payment as CardPayment` ignores every other case and stays silent when a new case is added to the union later.",
            Bad: """
                 public union Pet(Cat, Dog);
                 static bool IsCat(Pet pet) => pet is Cat;
                 """,
            Good: """
                  static bool IsCat(Pet pet) => pet switch { Cat => true, Dog => false };
                  """,
            Fix: [
                "Replace the `is` or `as` test with a `switch` expression or `switch` statement that handles every case of the union.",
            ],
            Silent: "Test projects, `is null` / `is not null` checks, `choice.Value is object` (null test on `Value`), reads of `Value` inside the union's own type, `Value` copied into a local first, and patterns that do not name a type."),
        new(
            Id: "WD8101",
            OldId: "",
            Name: "VoidResult",
            Category: "Functional",
            Level: Level.Error,
            Title: "Return a value in place of void in the functional core",
            Message: "'{0}' has a void result; return what it computes instead: the new state as a 'with' copy or a new record, a result value for an outcome that can fail, or a Func delegate in place of an Action delegate",
            Catches: "Inside `[Ward.FunctionalCore]`, a `void` method, operator, local function, delegate declaration, `Action`-style delegate type, or lambda becoming a `void` delegate.",
            Why: "A `void` member in a functional core can only justify its existence through a side effect or mutation.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Counter { public static void Tick(int n) { _ = n; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Counter { public static int Tick(int n) => n + 1; }
                  """,
            Fix: [
                "Return the computed value or updated immutable state instead of `void`.",
                "Use `Func<...>` instead of `Action<...>`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`."),
        new(
            Id: "WD8102",
            OldId: "",
            Name: "HiddenInput",
            Category: "Functional",
            Level: Level.Error,
            Title: "Take every input of the functional core as an argument",
            Message: "'{0}' depends on {1}, which no argument carries; instead: {2}",
            Catches: "Inside `[Ward.FunctionalCore]`, reads of hidden inputs (clock, timezone, culture, random, platform constants, process-wide state, non-deterministic `GetHashCode`, or hash-ordered collection iteration order).",
            Why: "Hidden inputs break referential transparency so the same call produces different results across runs, machines or timezones.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Stamps { public static DateTimeOffset Current() => DateTimeOffset.UtcNow; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Stamps { public static DateTimeOffset Current(DateTimeOffset now) => now; }
                  """,
            Fix: [
                "Pass the value (timestamp, seed, culture, comparer) in as a parameter from the imperative shell.",
                "For hash-ordered collections, sort with an explicit comparer or use an order-free operation.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and pure members in `MemberTable.tsv`."),
        new(
            Id: "WD8103",
            OldId: "",
            Name: "RefOutParameter",
            Category: "Functional",
            Level: Level.Error,
            Title: "Return every output as part of the result in the functional core",
            Message: "Return the value that parameter '{0}' carries as part of the result instead: Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) for a value that can be missing or fail, otherwise a record or a tuple of the values; for input, take a plain or 'in' parameter",
            Catches: "Inside `[Ward.FunctionalCore]`, a `ref` or `out` parameter on any member.",
            Why: "`ref` and `out` parameters mutate caller storage and obscure the function's output shape.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class MathCore { public static int Halve(int value, out int rem) { rem = value % 2; return value / 2; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class MathCore { public static (int Quotient, int Remainder) Halve(int value) => (value / 2, value % 2); }
                  """,
            Fix: [
                "Return the outputs as a record, a tuple, `Ward.Option<T>` or `Ward.Result<T, TError>`.",
                "Use a plain or `in` / `ref readonly` parameter for inputs.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`, `in` / `ref readonly` parameters, and a custom `[Union]` struct's `public bool TryGetValue(out Case value)` accessor."),
        new(
            Id: "WD8104",
            OldId: "",
            Name: "ParameterWrite",
            Category: "Functional",
            Level: Level.Error,
            Title: "Return a changed copy instead of writing through a parameter",
            Message: "Leave the data reached from parameter '{0}' unchanged and return a changed copy instead: a 'with' expression for a record, a new immutable collection for elements; change the return type to include the updated state alongside any computed result instead of discarding the update",
            Catches: "Inside `[Ward.FunctionalCore]`, assignments, mutating calls or `ref`/`out` writes targeting memory reached from a parameter.",
            Why: "Mutating a caller's object or collection creates hidden side effects that violate functional-core isolation.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Bag { public static int AddItem(List<int> items, int item) { items.Add(item); return items.Count; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Bag { public static ImmutableArray<int> AddItem(ImmutableArray<int> items, int item) => items.Add(item); }
                  """,
            Fix: [
                "Take an immutable type (`ImmutableArray<T>`, record) and return the changed copy instead of mutating the argument.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and mutations of freshly allocated local builders that never escape."),
        new(
            Id: "WD8105",
            OldId: "",
            Name: "FieldStateChange",
            Category: "Functional",
            Level: Level.Error,
            Title: "Keep state as constructed and return a new instance",
            Message: "Keep the state held in '{0}' as constructed and return a new instance with the changed value instead",
            Catches: "Inside `[Ward.FunctionalCore]`, mutations of fields, collections reached from fields, event subscriptions, `this = ...` outside struct constructors, or `field` writes outside `init`.",
            Why: "Mutating instance or static state after construction makes core objects stateful and order-dependent.",
            Bad: """
                 [Ward.FunctionalCore]
                 public struct Meter(int reading) { public int Reading { get; } = reading; public int Clear() { var old = Reading; this = default; return old; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public readonly record struct Meter(int Reading) { public Meter Cleared() => new(0); }
                  """,
            Fix: [
                "Return a new instance (or `this with { ... }`) instead of mutating `this` or a field.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and initialization inside constructors or `init` accessors."),
        new(
            Id: "WD8106",
            OldId: "",
            Name: "CurrentCulture",
            Category: "Functional",
            Level: Level.Error,
            Title: "Pass the culture or comparer explicitly",
            Message: "Format and parse with CultureInfo.InvariantCulture or a supplied culture, compare text with StringComparison.Ordinal, and sort text with StringComparer.Ordinal or a supplied comparer",
            Catches: "Inside `[Ward.FunctionalCore]`, culture-dependent formatting, parsing, string comparison, string sorting, `orderby` on strings, span binary search on strings, or sorted collections of strings without an explicit comparer.",
            Why: "Implicit current-culture calls depend on thread locale and produce different output or sort order across environments.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Prices { public static string Text(decimal amount) => amount.ToString(); }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Prices { public static string Text(decimal amount) => amount.ToString(CultureInfo.InvariantCulture); }
                  """,
            Fix: [
                "Pass `CultureInfo.InvariantCulture` (or a culture parameter) when formatting or parsing.",
                "Pass `StringComparison.Ordinal` / `StringComparer.Ordinal` when comparing or sorting strings.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and culture-free types (`char`, `bool`, `Guid`, `Rune`, `Version`, `Uri`, enums, `string.ToString`)."),
        new(
            Id: "WD8107",
            OldId: "",
            Name: "UnsafeCode",
            Category: "Functional",
            Level: Level.Error,
            Title: "Use spans in place of pointers and unsafe code in the functional core",
            Message: "Use Span<T>, ReadOnlySpan<T> or Memory<T> in place of pointers and unsafe code, and keep interop in the shell",
            Catches: "Inside `[Ward.FunctionalCore]`, pointer types, function pointers, `&` address-of, `fixed`, `unsafe` modifiers/blocks, and `unsafe(...)` expressions.",
            Why: "Unsafe memory access bypasses type safety and immutability guarantees in the functional core.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Raw { public static unsafe int Read(int value) => value; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Raw { public static int Read(ReadOnlySpan<int> values) => values is [var first, ..] ? first : 0; }
                  """,
            Fix: [
                "Use `ReadOnlySpan<T>` / `Span<T>` instead of pointers and `unsafe`.",
                "Move low-level interop into the shell outside `[Ward.FunctionalCore]`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`."),
        new(
            Id: "WD8201",
            OldId: "",
            Name: "MutableField",
            Category: "Functional",
            Level: Level.Error,
            Title: "Keep fields and primary-constructor parameters immutable in the functional core",
            Message: "Keep '{0}' immutable: declare a field readonly or const, leave a primary-constructor parameter unassigned, and return a new instance with the changed value",
            Catches: "Inside `[Ward.FunctionalCore]`, a non-`readonly` non-`const` field or a primary-constructor parameter that is mutated in a member body.",
            Why: "Mutable fields allow state to change after construction, breaking value semantics in the functional core.",
            Bad: """
                 [Ward.FunctionalCore]
                 public sealed class Box { private int _value = 1; public int Value() => _value; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public sealed class Box { private readonly int _value = 1; public int Value() => _value; }
                  """,
            Fix: [
                "Mark the field `readonly` or `const`.",
                "Leave primary-constructor parameters unassigned and return a new instance for changes.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` (where WD3002 still covers primary-constructor parameter mutation)."),
        new(
            Id: "WD8202",
            OldId: "",
            Name: "SetAccessor",
            Category: "Functional",
            Level: Level.Error,
            Title: "Use init or get-only properties in the functional core",
            Message: "Replace 'set' with 'init', or remove it for a get-only property, and produce a changed copy with a 'with' expression",
            Catches: "Inside `[Ward.FunctionalCore]`, any property with a `set` accessor.",
            Why: "Public or private property setters allow mutation after construction.",
            Bad: """
                 [Ward.FunctionalCore]
                 public sealed class Item { public string Name { get; set; } = ""; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public sealed record Item { public string Name { get; init; } = ""; }
                  """,
            Fix: [
                "Replace `set;` with `init;`, or remove `set;` for a get-only property.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`."),
        new(
            Id: "WD8203",
            OldId: "",
            Name: "MutableCollectionMember",
            Category: "Functional",
            Level: Level.Error,
            Title: "Hold immutable collections in the functional core",
            Message: "Hold an immutable collection instead: ImmutableArray<T>, ImmutableList<T>, ImmutableDictionary<TKey, TValue> or a frozen collection, sorted with an explicit comparer when its order leaves the collection, and string in place of StringBuilder",
            Catches: "Inside `[Ward.FunctionalCore]`, a field or property typed as an array, `StringBuilder`, `Memory<T>`, `ArraySegment<T>`, any `System.Collections(.Generic/.ObjectModel)` type, or an immutable collection `Builder`.",
            Why: "A `readonly` reference to a mutable collection (`List<T>`, `T[]`) still lets callers or methods mutate its contents.",
            Bad: """
                 [Ward.FunctionalCore]
                 public sealed record Tagged(List<string> Tags);
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public sealed record Tagged(ImmutableArray<string> Tags);
                  """,
            Fix: [
                "Use `ImmutableArray<T>`, `Ward.EquatableArray<T>`, `ImmutableDictionary<K, V>`, `FrozenDictionary<K, V>`, or `string`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and local temporary collections that do not become fields or properties."),
        new(
            Id: "WD8301",
            OldId: "",
            Name: "Throw",
            Category: "Functional",
            Level: Level.Error,
            Title: "Return failures as values in the functional core",
            Message: "Return the failure as a value instead of throwing: Ward.Result<T, TError> or Ward.Option<T> (via <WardTypes>true</WardTypes>), or an error case of a union of your own that the caller matches",
            Catches: "Inside `[Ward.FunctionalCore]`, `throw` statements, `throw` expressions, exception `Throw...` helpers, and calls to `[DoesNotReturn]` members.",
            Why: "Exceptions are invisible in the return type and let failures bypass callers instead of forcing explicit handling.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Ages { public static int Check(int age) => age >= 0 ? age : throw new ArgumentOutOfRangeException(nameof(age)); }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Ages { public static Result<int, string> Check(int age) => age >= 0 ? new Ok<int>(age) : new Error<string>("negative"); }
                  """,
            Fix: [
                "Return `Ward.Result<T, TError>`, `Ward.Option<T>`, or a domain union carrying the failure case.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`."),
        new(
            Id: "WD8302",
            OldId: "",
            Name: "PartialMember",
            Category: "Functional",
            Level: Level.Error,
            Title: "Use total operations in the functional core",
            Message: "'{0}' fails for some inputs; instead of '{0}': {1}; return the failure as Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) rather than a stand-in value, and fail the whole result when a batch fails on any bad element",
            Catches: "Inside `[Ward.FunctionalCore]`, partial operations whose preconditions are not proven by a dominating guard: integer division/remainder, unchecked indexers, `First`/`Single`, `Parse`, dictionary `[]`, downcasts, covariant array stores, and partial framework members in `MemberTable.tsv`.",
            Why: "Partial operations throw at runtime on edge inputs (`0`, empty sequences, missing keys) even when no `throw` appears in source.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Calc { public static int Div(int a, int b) => a / b; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Calc { public static Option<int> Div(int a, int b) => b == 0 ? new None() : new Some<int>(a / b); }
                  """,
            Fix: [
                "Guard the precondition before the call (e.g. `if (b == 0)` or `TryGetValue` / `TryParse`) and return `Option<T>` or `Result<T, TError>`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and calls whose preconditions are proven by a dominating guard."),
        new(
            Id: "WD8303",
            OldId: "",
            Name: "ReturnNull",
            Category: "Functional",
            Level: Level.Error,
            Title: "Represent missing results explicitly in the functional core",
            Message: "Represent a missing result explicitly: return Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>), or a union of your own with an empty case, and test a value instead of asserting it with '!'",
            Catches: "Inside `[Ward.FunctionalCore]`, returning `null` or nullable `default`, writing `T?` in a return type, or using the null-forgiving operator `!`.",
            Why: "Nullable returns and `!` hide missing values behind nullability warnings instead of modeling absence as an explicit union case.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Names { public static string? Find(bool ok) => ok ? "Ada" : null; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Names { public static Option<string> Find(bool ok) => ok ? new Some<string>("Ada") : new None(); }
                  """,
            Fix: [
                "Return `Ward.Option<T>` (or `Ward.Result<T, TError>` / a domain union) instead of `T?` and `null`.",
                "Replace `!` with a pattern check that handles the missing case.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`, and a `?` on what a returned delegate or interface takes through an `in` type parameter (`Func<string?, int>`, `IComparer<string?>`)."),
        new(
            Id: "WD8304",
            OldId: "",
            Name: "DefaultImmutableArray",
            Category: "Functional",
            Level: Level.Error,
            Title: "Create an empty ImmutableArray<T> with [] or ImmutableArray<T>.Empty",
            Message: "The default ImmutableArray<{0}> wraps no array, so Length, the indexer and a list pattern throw NullReferenceException; write [] or ImmutableArray<{0}>.Empty, and test a value from outside the core with IsDefault or IsDefaultOrEmpty",
            Catches: "Inside `[Ward.FunctionalCore]`, `default`, `default(ImmutableArray<T>)`, `new ImmutableArray<T>()`, or target-typed `new()` for `ImmutableArray<T>`.",
            Why: "A default `ImmutableArray<T>` has a null backing array and crashes on `Length`, iteration and list patterns.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Items { public static ImmutableArray<int> Empty() => default; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Items { public static ImmutableArray<int> Empty() => []; }
                  """,
            Fix: [
                "Write `[]` or `ImmutableArray<T>.Empty` instead of `default` or `new()`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and `Ward.EquatableArray<T>` (whose `default` is empty)."),
        new(
            Id: "WD8401",
            OldId: "",
            Name: "OpenCoreClass",
            Category: "Functional",
            Level: Level.Error,
            Title: "Declare a core class sealed, static or closed",
            Message: "Declare '{0}' sealed or static, or closed when its subtypes are the cases of a union",
            Catches: "Inside `[Ward.FunctionalCore]`, a class or record that carries neither `sealed`, `static` nor `closed`.",
            Why: "An open core class allows unverified subclasses outside the core or unbounded polymorphism.",
            Bad: """
                 [Ward.FunctionalCore]
                 public class Price { public decimal Amount { get; init; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public sealed class Price { public decimal Amount { get; init; } }
                  """,
            Fix: [
                "Add `sealed` (or `static` for utility classes, or `closed` for union hierarchies).",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and direct subtypes of `closed` classes (WD7004)."),
        new(
            Id: "WD8405",
            OldId: "",
            Name: "FlagTuple",
            Category: "Functional",
            Level: Level.Error,
            Title: "Return a union instead of a flag tuple",
            Message: "Return Ward.Option<T> or Ward.Result<T, TError> (via <WardTypes>true</WardTypes>) or a union of your own in place of '{0}', because a flag tuple lets the caller read the value without reading the flag; a bool that is data of its own goes into a record",
            Catches: "Inside `[Ward.FunctionalCore]`, a tuple containing a `bool` alongside another type in a return type, property, delegate, or positional record property.",
            Why: "A `(bool Found, T Value)` return lets callers read `Value` even when `Found` is false.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Lookup { public static (bool Found, string Name) Get(int id) => (id > 0, "ok"); }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Lookup { public static Option<string> Get(int id) => id > 0 ? new Some<string>("ok") : new None(); }
                  """,
            Fix: [
                "Return `Ward.Option<T>`, `Ward.Result<T, TError>`, or a domain union.",
                "If the `bool` is domain data rather than a validity flag, use a named `record`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and tuples of `bool` elements alone."),
        new(
            Id: "WD8601",
            OldId: "",
            Name: "RuntimeType",
            Category: "Functional",
            Level: Level.Error,
            Title: "Work through the static type instead of testing the runtime type",
            Message: "Work through the static type instead of testing the runtime type: add a constraint and call its member, take a function parameter, or model the alternatives as a union",
            Catches: "Inside `[Ward.FunctionalCore]`, `is`/`as`/switch type tests, downcasts or `GetType()` on `object`, `dynamic` or type parameters, `typeof(T)` of a type parameter, and any written `dynamic`.",
            Why: "Runtime type inspection bypasses static exhaustiveness and hides variant behavior.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Format { public static bool IsText(object value) => value is string; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Format { public static int Length(string value) => value.Length; }
                  """,
            Fix: [
                "Model the finite set of alternatives as a `union` or `closed` class, or constrain the generic type parameter.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`, union values, null checks alone, and `Equals(object)` / `CompareTo(object)` overrides."),
        new(
            Id: "WD8701",
            OldId: "",
            Name: "MutableCapture",
            Category: "Functional",
            Level: Level.Error,
            Title: "Capture a variable that is assigned once, or pass the value in",
            Message: "The closure captures '{0}', which is assigned after its declaration; capture a local that is assigned once instead, or pass the value to the closure as a parameter",
            Catches: "Inside `[Ward.FunctionalCore]`, a lambda, anonymous method or local function that captures a variable reassigned anywhere after declaration.",
            Why: "Capturing a reassigned variable makes the closure's behavior depend on when it runs rather than the value at creation time.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Adders { public static Func<int, int> Make(int n) { var d = n; Func<int, int> f = x => x + d; d = n + 1; return f; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Adders { public static Func<int, int> Make(int n) { var d = n + 1; return x => x + d; } }
                  """,
            Fix: [
                "Capture a local assigned once, or pass the value as a parameter to the closure.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` and closures over single-assignment locals."),
        new(
            Id: "WD8801",
            OldId: "",
            Name: "ShellBoundary",
            Category: "Functional",
            Level: Level.Error,
            Title: "Keep Shell types and locks outside the functional core",
            Message: "'{0}' is outside the functional core; mark it [Ward.FunctionalCore] if '{0}' is a pure type of your own, list a trusted third-party library in ward_pure_apis, and otherwise keep this member and its type in the core and take the result of '{0}' as a parameter, or return a value that describes the effect for the shell to run",
            Catches: "Inside `[Ward.FunctionalCore]`, references to non-core/Shell types (I/O, HTTP, DI, reflection, concurrency primitives, unmarked project types) and `lock` statements.",
            Why: "Letting Shell types or locks enter the core breaks the functional-core / imperative-shell boundary.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Guarded { public static int Read(object gate, int x) { lock (gate) return x; } }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Guarded { public static int Read(int x) => x; }
                  """,
            Fix: [
                "Move I/O, locking and shell calls to the imperative shell and pass plain values into the core.",
                "Mark pure types of your own `[Ward.FunctionalCore]`, or list pure third-party namespaces/types in `ward_pure_apis` in `.editorconfig`.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`, `[Ward.FunctionalCore]` types, built-in pure System types, and entries in `ward_pure_apis`."),
        new(
            Id: "WD8802",
            OldId: "",
            Name: "AsyncBoundary",
            Category: "Functional",
            Level: Level.Error,
            Title: "Keep asynchronous work outside the functional core",
            Message: "'{0}' is asynchronous; await it in the shell and pass the plain result to the core, or return a value that describes the work for the shell to run",
            Catches: "Inside `[Ward.FunctionalCore]`, references to `Task`, `ValueTask`, `IAsyncEnumerable<T>`, `IAsyncDisposable`, awaiters, and `async` lambdas or methods.",
            Why: "Async code exists for I/O and scheduling; awaiting in the shell keeps the core synchronous, deterministic and trivially testable.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Calc { public static Task<int> DoubleAsync(int x) => Task.FromResult(x * 2); }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Calc { public static int Double(int x) => x * 2; }
                  """,
            Fix: [
                "Await the asynchronous work in the shell and pass the plain value into the core.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]`."),
        new(
            Id: "WD8803",
            OldId: "",
            Name: "ShellInheritance",
            Category: "Functional",
            Level: Level.Error,
            Title: "Keep implementations of core types in the functional core",
            Message: "Keep the implementation of '{0}' in the core or use composition in the shell",
            Catches: "A type outside `[Ward.FunctionalCore]` that derives from a `[Ward.FunctionalCore]` class or implements a `[Ward.FunctionalCore]` interface.",
            Why: "A shell subtype of a core contract lets side-effecting code slip past the core boundary wherever the core type is accepted.",
            Bad: """
                 [Ward.FunctionalCore]
                 public interface IPrice { decimal Compute(int n); }
                 public sealed class ShellPrice : IPrice { public decimal Compute(int n) => n; }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public interface IPrice { decimal Compute(int n); }
                  [Ward.FunctionalCore]
                  public sealed class CorePrice : IPrice { public decimal Compute(int n) => n; }
                  """,
            Fix: [
                "Mark the implementing type `[Ward.FunctionalCore]` if it is pure, or use composition in the shell instead of inheritance.",
            ],
            Silent: "Types that carry `[Ward.FunctionalCore]` and types implementing non-core interfaces."),
        new(
            Id: "WD8901",
            OldId: "",
            Name: "SourceSuppression",
            Category: "Functional",
            Level: Level.Error,
            Title: "Switch rules off in .editorconfig, not in the source of the functional core",
            Message: "{0} switches off {1} in the functional core; {2}",
            Catches: "Inside `[Ward.FunctionalCore]`, `#pragma warning disable` naming a `WD` rule or no rule, `[SuppressMessage]`/`[UnconditionalSuppressMessage]` for a `WD` rule, `[GeneratedCode]`, `<auto-generated>` headers, and generated file names covering core declarations.",
            Why: "In-source suppressions and fake generated-code marks hide core-rule violations from code review; project-wide policy belongs in `.editorconfig` where the owner sees it.",
            Bad: """
                 [Ward.FunctionalCore]
                 public static class Suppressed {
                 #pragma warning disable WD8301
                     public static int Value(int x) => x + 1;
                 #pragma warning restore WD8301
                 }
                 """,
            Good: """
                  [Ward.FunctionalCore]
                  public static class Clean { public static int Value(int x) => x + 1; }
                  """,
            Fix: [
                "Remove the suppression or generated-code mark and fix the core code as the reported rule says.",
                "If a project intentionally lowers a rule, set `dotnet_diagnostic.WD####.severity` in `.editorconfig` with a comment explaining why.",
            ],
            Silent: "Types outside `[Ward.FunctionalCore]` (where WD4002 checks suppression reasons), `.editorconfig` / `<NoWarn>`, and `WardTypes.cs` declaring only the eight package types.",
            NotConfigurable: true),
        // `ward new` inserts a rule above this line.
    ];

    public static readonly ImmutableArray<Dropped> Dropped = [
        new(["AL1001", "AL1002", "AL1003", "AL1004", "AL1006", "AL1007", "AL1008"],
            "Rare in code agents write, or the compiler has it (CS0020 for an integer constant divided by zero). Span comparison and IXmlSerializable are niche."),
        new(["AL1005", "AL1010", "AL1011", "AL1012", "AL1703"],
            "Naming or cosmetic: no defect behind it; off by default in ANcpLua.Analyzers since 3.2."),
        new(["AL1009", "AL1301", "AL1302", "AL1303"],
            "Lock choice: rare in code agents write, and AL1009 was a performance preference (off since 3.2). Can come back if agent code shows `lock (this)`."),
        new(["AL1100", "AL1101", "AL1102", "AL1103", "AL1104"],
            "ASP.NET Core form binding: framework-specific; the framework reports most of these at startup."),
        new(["AL1105", "AL1106", "AL1107", "AL1108"],
            "Aspire service defaults: depend on the deployment, which the code does not show (off since 3.2)."),
        new(["AL1200", "AL1201", "AL1202", "AL1203", "AL1204", "AL1205", "AL1206", "AL1207", "AL1208", "AL1209", "AL1210", "AL1211", "AL1212", "AL1213", "AL1214", "AL1215", "AL1216", "AL1217", "AL1218", "AL1219", "AL1220"],
            "Equivalent rewrites onto ANcpLua.Roslyn.Utilities helpers: meaningful only inside Roslyn-author repositories; off since 3.2."),
        new(["AL1307"],
            "`_ = task` states the intent the rule questioned, and CS4014 reports an un-awaited call in async code."),
        new(["AL1308"],
            "Noise in nami: its inspection review (docs/inspection-review.md) kept both findings as correct `Parse` calls on validated input."),
        new(["AL1311", "AL1312", "AL1314"],
            "Depend on intent the code does not show (when a query runs, who opened the transaction, which rounding mode); off since 3.2."),
        new(["AL1313"],
            "CA2016 owns a call that passes no token; nami's inspection review kept the one finding there (`CancellationToken.None` on purpose)."),
        new(["AL1400", "AL1401", "AL1402", "AL1403", "AL1404", "AL1405"],
            "Attributes of the ANcpLua AOT test convention, not code agents write in general."),
        new(["AL1406"],
            "`dynamic` is rare in current agent-written C#; no finding in the five repositories measured for ANcpLua.Analyzers 3.2."),
        new(["AL1407", "AL1408", "AL1409"],
            "The .NET SDK's trim and AOT analyzers own these where a project sets `IsAotCompatible`."),
        new(["AL1500"],
            "Exhaustive matching over closed hierarchies: C# 15 checks switch expressions over closed types and unions itself, and WD7001 and WD7002 cover what it leaves open."),
        new(["AL1501", "AL1502", "AL1503", "AL1504", "AL1505"],
            "Roslyn-author and DuckDB rules: specific to generator code (AL1504 and AL1505 were already removed before b457a07)."),
        new(["AL1600", "AL1601", "AL1602", "AL1603", "AL1604", "AL1605", "AL1606"],
            "MSBuild and docs conventions of the ANcpLua repositories (Version.props, analyzer release files), not code agents write in general."),
        new(["AL1700"],
            "IDE0320 (make anonymous function static) in the .NET SDK's code-style analyzers covers it (present in SDK 11.0.101, checked 2026-12-11)."),
        new(["AL1702"],
            "Moving off Newtonsoft.Json is a migration, not a text edit; a banned-symbols list owns it."),
    ];

    public static Option<Rule> FindById(string id) {
        foreach (var rule in Rules) {
            if (string.Equals(rule.Id, id, StringComparison.OrdinalIgnoreCase)) {
                return new Some<Rule>(rule);
            }
        }

        return new None();
    }

    public static Option<Rule> Find(string id) {
        if (string.IsNullOrWhiteSpace(id)) {
            return new None();
        }

        foreach (var rule in Rules) {
            if (string.Equals(rule.Id, id, StringComparison.OrdinalIgnoreCase) ||
                (rule.OldId.Length > 0 && string.Equals(rule.OldId, id, StringComparison.OrdinalIgnoreCase))) {
                return new Some<Rule>(rule);
            }
        }

        return new None();
    }

    public static Option<Dropped> FindDropped(string id) {
        if (string.IsNullOrWhiteSpace(id)) {
            return new None();
        }

        foreach (var dropped in Dropped) {
            foreach (var old in dropped.OldIds) {
                if (string.Equals(old, id, StringComparison.OrdinalIgnoreCase)) {
                    return new Some<Dropped>(dropped);
                }
            }
        }

        return new None();
    }

    public static string HelpLink(string id) => $"{Repository}/blob/main/docs/rules/{id}.md";
}
