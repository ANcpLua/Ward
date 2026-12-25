namespace Ward.Cli;

/// <summary>Severity a rule has by default; a repository changes it in .editorconfig.</summary>
internal enum Level { Warning, Error }

/// <summary>
/// One rule. Everything Ward says about a rule comes from here: the analyzer's descriptor
/// (src/Ward.Analyzers/Descriptors.g.cs), docs/rules/*.md, docs/rules.md, docs/ward.editorconfig and
/// the CLI's output. `ward gen` writes the files; the analyzer class only finds the code.
/// </summary>
/// <param name="Id">WD + four digits. Bands: 1xxx failures and results, 2xxx async, 3xxx hidden state,
/// 4xxx hiding a problem from the tools, 5xxx security, 6xxx equality, 7xxx unions.</param>
/// <param name="OldId">The ANcpLua.Analyzers ID it came from (as of b457a07), or empty for a rule new in Ward.</param>
/// <param name="Name">PascalCase name; the analyzer class is `{Name}Analyzer` in src/Ward.Analyzers/Rules.</param>
/// <param name="Message">Descriptor message format; one sentence, no period, `{0}`… filled by the analyzer.</param>
/// <param name="Catches">What the rule reports, exactly.</param>
/// <param name="Why">Why it matters when an agent writes the code.</param>
/// <param name="Fix">The edit, as steps; the first is the usual one.</param>
/// <param name="Silent">What it does not report, so a fix does not go further than needed.</param>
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
    string[] Fix,
    string Silent);

/// <summary>An ANcpLua.Analyzers rule that did not come along, with the reason.</summary>
internal sealed record Dropped(string[] OldIds, string Reason);

internal static class Catalog {
    /// <summary>The ANcpLua.Analyzers commit the migration read (2026-12-11).</summary>
    public const string SourceCommit = "ANcpLua/ANcpLua.Analyzers@b457a07";

    public const string Repository = "https://github.com/ANcpLua/Ward";

    public static readonly Rule[] Rules = [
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
            Catches: "A call used as a statement, awaited or not, whose return type is a result: `ErrorOr<T>`, `Result`, `Result<T>`, `Result<T, E>`, `Either<L, R>`, `Option<T>`, `Maybe<T>`, `OneOf<...>`, `Fin<T>`, `Validation<...>`, or a C# 15 `union`.",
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
            Silent: "`_ = Call();`; a result that is assigned, returned, passed on or matched; a lambda's expression body (`() => r.Then(null!)` in a throw assertion); and a tap that returns the value it was called on (`result.ThenDo(...)`, `ElseDoAsync`, `Tap…`, `Inspect…`), which the caller still holds."),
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
                "`task.Wait(time)` and `task.Wait(token)` become `await task.WaitAsync(time)` and `await task.WaitAsync(token)`; where `Wait` returned false, `WaitAsync` throws a `TimeoutException`.",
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
            Silent: "Synchronous methods; types that implement only `IDisposable`; types whose `DisposeAsync` is the one inherited from `Stream`, `MemoryStream`, `TextWriter`, `StringWriter` or the `System.Data.Common` base classes, which only calls `Dispose` (a `MemoryStream`, a variable typed `Stream`, a provider that does not override it); a variable opened with `OpenRead(...)`, which has nothing to flush; and a `using` in the body of a `lock` or in an unsafe context, where `await` does not compile."),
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
            Message: "{0}.{1} reads the system clock, a hidden input; call TimeProvider's {2}()",
            Catches: "`DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now` and `DateTimeOffset.UtcNow`, where `System.TimeProvider` exists (.NET 8 and later).",
            Why: "The clock is an input that no signature shows. A test cannot set it, so tests an agent writes pass today and fail at midnight, at month end or in another time zone. `TimeProvider` makes it a parameter that `FakeTimeProvider` replaces.",
            Bad: """
                 var expired = token.ExpiresAt < DateTimeOffset.UtcNow;
                 """,
            Good: """
                  var expired = token.ExpiresAt < timeProvider.GetUtcNow();   // TimeProvider from the constructor
                  """,
            Fix: [
                "Take `TimeProvider` as a constructor parameter (register `TimeProvider.System` in DI) and call `GetUtcNow()` or `GetLocalNow()`.",
                "Where nothing can be injected, call `TimeProvider.System.GetUtcNow()`. Both return `DateTimeOffset`; take `.UtcDateTime` where a `DateTime` is needed.",
                "To test such code, pass `FakeTimeProvider` from Microsoft.Extensions.TimeProvider.Testing.",
            ],
            Silent: "Test projects (those that reference MSTest, xUnit, NUnit or TUnit), where the clock often feeds a host process that reads the same clock; `DateTime.Today`; `Stopwatch`; and code inside a class derived from `TimeProvider`."),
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
            Silent: "Parameters of ordinary constructors and methods."),
        new(
            Id: "WD4001",
            OldId: "AL1506",
            Name: "CoverageExclusionWithoutJustification",
            Category: "Honesty",
            Level: Level.Warning,
            Title: "Justify an [ExcludeFromCodeCoverage] that hides branches",
            Message: "[ExcludeFromCodeCoverage] on '{0}' hides branches from coverage without a Justification",
            Catches: "`[ExcludeFromCodeCoverage]` without `Justification` on a type, method or property that contains `if`, `switch`, a loop or a `catch`.",
            Why: "Asked to raise coverage, an agent can exclude the code instead of testing it, and the number goes up. A Justification puts the reason in the source, where a reviewer reads it.",
            Bad: """
                 [ExcludeFromCodeCoverage]
                 public static decimal Discount(Order order) { if (order.Total > 100) return 0.1m; return 0; }
                 """,
            Good: """
                  [ExcludeFromCodeCoverage(Justification = "Entry point; the process exits before a test could observe it.")]
                  public static int Main(string[] args) { ... }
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
            Catches: "`#pragma warning disable` without a comment on the same line, and `[SuppressMessage]` or `[UnconditionalSuppressMessage]` without `Justification`.",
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
            Silent: "`#pragma warning restore`, a disable with a comment, a disable whose IDs all opt in to experimental APIs (the opt-in is the reason): an ID that an API the file uses carries in `[Experimental(\"ID\")]`, such as `SYSLIB5001` or `OPENAI001`, or an ID with `EXP` in it (`MSTESTEXP`, `SKEXP0001`); and generated code."),
        new(
            Id: "WD5001",
            OldId: "AL1306",
            Name: "SqlInterpolation",
            Category: "Security",
            Level: Level.Warning,
            Title: "Pass SQL values as parameters",
            Message: "'{0}' is written into CommandText as a value; pass it as a parameter",
            Catches: "SQL assigned to `CommandText` of a `DbCommand` or `IDbCommand`, as an interpolated string, with `+` or as a result of `?:` or `switch`, with a string hole in value position: anywhere inside a single-quoted literal (`'{name}'`, `LIKE '%{term}%'`, `'{file}.json'`, `SET search_path = '{schema}'`), right after `=`, `<`, `>`, `LIKE`, `BETWEEN` or `BETWEEN … AND`, or in an `IN (…)` or `VALUES (…)` list.",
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
            Silent: "Holes outside value position and outside quotes, where a parameter cannot stand (`FROM {table}`, `\"{column}\"`, `{alias}.id`, `SET search_path = {schema}`), which are WD5002's; holes that are not strings (`LIMIT {limit}`), constants, static members (SQL shape decided in code, such as a generated column list), a `switch` or `?:` whose every result is a constant, `string.Join` over such text, an in-file helper called with constants and a local fixed in code (both as WD5002 says), a `Quote…` or `Escape…` call outside quotes, and SQL built elsewhere and assigned as a variable or joined with `+` (`select + \" LIMIT 1\"`). Inside a single-quoted literal a `Quote…` or `Escape…` call is reported: identifier quoting leaves a `'` in the input free to end the literal."),
        new(
            Id: "WD5002",
            OldId: "",
            Name: "SqlNameInterpolation",
            Category: "Security",
            Level: Level.Warning,
            Title: "Quote an interpolated SQL name, or choose it in code",
            Message: "'{0}' is interpolated into CommandText where a parameter cannot stand; quote it as a name or choose it from SQL fixed in code",
            Catches: "An interpolated string assigned to `CommandText` of a `DbCommand` or `IDbCommand` with a string hole outside value position and outside single quotes: a name (`FROM {table}`, `\"{column}\"`, `{alias}.id`), the unquoted value of a `SET name = …` or `SET name TO …` statement (`SET search_path = {schema}`), or any other SQL text, unless the hole is fixed in code.",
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
            Silent: "Holes in value position, which are WD5001's, and so is every hole inside a single-quoted literal (`SET search_path = '{schema}'`, `'{file}.json'`); holes that are not strings (`LIMIT {limit}`); constants; static members (SQL shape decided in code, such as a generated column list); calls to a method named `Quote…` or `Escape…`, though not one from the System namespaces other than `DbCommandBuilder.QuoteIdentifier` (`Regex.Escape` quotes nothing for SQL); a `switch` or `?:` whose every result is a constant; `string.Join` or `string.Concat` over such text (`{string.Join(\", \", Columns)}`); a call with constant arguments to a local function, or a private or static method of the same type in the same file, whose returned text interpolates only its parameters, constants and static readonly fields (`{At(\"metric_points\")}`); a local that nothing in its member writes after an initializer of these kinds (`var source = Quote(schema) + \".\" + Quote(table);`), where a write is `=`, `+=`, a deconstruction, `out`, `ref` or `++`; and SQL built elsewhere and assigned as a variable."),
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
            Catches: "An arm or label of a `switch` over a C# 15 `union` or `closed` class that would also take a case that does not exist yet: `_`, `default:`, `var x`, `{ }`, `object`, `not Cat`, a base type every case has, or any combination that comes to the same.",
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
            Silent: "Test projects, which expect one case and need not know the next. An arm with a `when` guard, because the compiler still asks for one that takes the rest. `pet is Cat`, which asks for one case and means one. Not looked at, although a new case can go unnoticed there: a tuple of two unions (`(a, b) switch { ..., _ => ... }`), a union inside a case (`Order { Payment: _ }`), and arms that only together take everything (`{ Paid: true }` and `{ Paid: false }`)."),
        new(
            Id: "WD7002",
            OldId: "",
            Name: "ForgottenUnionCase",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Give each case of a union a label in a switch statement",
            Message: "This switch does nothing for {1} of '{0}', and the compiler checks only switch expressions; add a label for each",
            Catches: "A `switch` statement over a C# 15 `union` or `closed` class with a case that no label ever takes, and without a label that takes all the rest.",
            Why: "The compiler checks a `switch` expression for missing cases and says nothing about a `switch` statement. An agent that adds a case and builds sees a green build while the statement skips the new case.",
            Bad: """
                 public union Pet(Cat, Dog);
                 static void Feed(Pet pet) { switch (pet) { case Cat: Fish(); break; } }
                 """,
            Good: """
                  static void Feed(Pet pet) { switch (pet) { case Cat: Fish(); break; case Dog: Meat(); break; } }
                  """,
            Fix: [
                "Add a `case` label for each case the message lists, with what the code should do for it.",
                "Where nothing is to do, write that down: `case Dog: break;`.",
            ],
            Silent: "Test projects. A case that some label names, also in part or behind a `when` guard: it was thought of. A label for whatever comes, such as `case { } when stopping:`, names no case. A statement with `default:` or another label that takes everything; WD7001 looks at that one. A `switch` expression, which the compiler checks."),
        new(
            Id: "WD7003",
            OldId: "",
            Name: "EmptyUnion",
            Category: "Unions",
            Level: Level.Warning,
            Title: "Create a union from one of its cases",
            Message: "This '{0}' holds no case, and a switch that names every case throws on it; create it from a case, or use '{0}?' and null for nothing",
            Catches: "`default`, `default(Pet)`, `new Pet()` and `new()` where the type is a C# 15 `union`, also as the default value of a parameter.",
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
            Silent: "Test projects, which make the empty union to pin what it does. `default` for an `out` parameter, which a `Try` method sets when it returns false. `default` of `Pet?` or of a `closed` class, which is `null`. A union with a nullable case (`union Reading(double, string?)`), where `null` is a case. A struct with a `[Union]` attribute of its own, which can give its zero value a meaning."),
        // `ward new` inserts a rule above this line.
    ];

    public static readonly Dropped[] Dropped = [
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

    public static Rule? Find(string id) {
        foreach (var rule in Rules) {
            if (string.Equals(rule.Id, id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rule.OldId, id, StringComparison.OrdinalIgnoreCase)) {
                return rule;
            }
        }

        return null;
    }

    public static Dropped? FindDropped(string id) {
        foreach (var dropped in Dropped) {
            foreach (var old in dropped.OldIds) {
                if (string.Equals(old, id, StringComparison.OrdinalIgnoreCase)) {
                    return dropped;
                }
            }
        }

        return null;
    }

    public static string HelpLink(string id) => $"{Repository}/blob/main/docs/rules/{id}.md";
}
