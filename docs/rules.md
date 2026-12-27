# Ward rules

<!-- Written by `ward gen` from src/Ward.Cli/Catalog.cs. -->

| ID | Severity | Rule | Was |
| --- | --- | --- | --- |
| [WD1001](rules/WD1001.md) | warning | Do not swallow an exception in a catch-all | AL1309 |
| [WD1002](rules/WD1002.md) | warning | Give a thrown exception a message | new |
| [WD1003](rules/WD1003.md) | warning | Implement the member instead of throwing NotImplementedException | new |
| [WD1004](rules/WD1004.md) | warning | Do not send exception details to the client | AL1310 |
| [WD1101](rules/WD1101.md) | warning | Do not drop a result value | new |
| [WD2001](rules/WD2001.md) | warning | Return Task from an async method | AL1300 |
| [WD2002](rules/WD2002.md) | warning | Await instead of blocking in async code | AL1305 |
| [WD2003](rules/WD2003.md) | warning | Dispose an IAsyncDisposable with await using | AL1304 |
| [WD2004](rules/WD2004.md) | warning | Do not wrap request work in Task.Run | AL1109 |
| [WD2005](rules/WD2005.md) | warning | Keep a void member that a contract requires synchronous | new |
| [WD3001](rules/WD3001.md) | warning | Read the time from TimeProvider | AL1701 |
| [WD3002](rules/WD3002.md) | warning | Do not assign to a primary constructor parameter | AL1000 |
| [WD4001](rules/WD4001.md) | warning | Justify an [ExcludeFromCodeCoverage] that hides branches | AL1506 |
| [WD4002](rules/WD4002.md) | warning | Give a suppression its reason | new |
| [WD5001](rules/WD5001.md) | warning | Pass SQL values as parameters | AL1306 |
| [WD5002](rules/WD5002.md) | warning | Quote an interpolated SQL name, or choose it in code | new |
| [WD6001](rules/WD6001.md) | warning | Compare immutable collections by elements, not reference | new |
| [WD6002](rules/WD6002.md) | warning | Override Equals on a record with an immutable collection | new |
| [WD7001](rules/WD7001.md) | warning | Name the cases of a union instead of catching them all | new |
| [WD7002](rules/WD7002.md) | warning | Give each case of a union a label in a switch statement | new |
| [WD7003](rules/WD7003.md) | warning | Create a union from one of its cases | new |
| [WD7004](rules/WD7004.md) | warning | Declare a closed class case sealed or closed | new |
| [WD7005](rules/WD7005.md) | warning | Match union cases in a switch | new |
| [WD8101](rules/WD8101.md) | error | Return a value in place of void in the functional core | new |
| [WD8102](rules/WD8102.md) | error | Take every input of the functional core as an argument | new |
| [WD8103](rules/WD8103.md) | error | Return every output as part of the result in the functional core | new |
| [WD8104](rules/WD8104.md) | error | Return a changed copy instead of writing through a parameter | new |
| [WD8105](rules/WD8105.md) | error | Keep state as constructed and return a new instance | new |
| [WD8106](rules/WD8106.md) | error | Pass the culture or comparer explicitly | new |
| [WD8107](rules/WD8107.md) | error | Use spans in place of pointers and unsafe code in the functional core | new |
| [WD8201](rules/WD8201.md) | error | Keep fields and primary-constructor parameters immutable in the functional core | new |
| [WD8202](rules/WD8202.md) | error | Use init or get-only properties in the functional core | new |
| [WD8203](rules/WD8203.md) | error | Hold immutable collections in the functional core | new |
| [WD8301](rules/WD8301.md) | error | Return failures as values in the functional core | new |
| [WD8302](rules/WD8302.md) | error | Use total operations in the functional core | new |
| [WD8303](rules/WD8303.md) | error | Represent missing results explicitly in the functional core | new |
| [WD8304](rules/WD8304.md) | error | Create an empty ImmutableArray<T> with [] or ImmutableArray<T>.Empty | new |
| [WD8401](rules/WD8401.md) | error | Declare a core class sealed, static or closed | new |
| [WD8405](rules/WD8405.md) | error | Return a union instead of a flag tuple | new |
| [WD8601](rules/WD8601.md) | error | Work through the static type instead of testing the runtime type | new |
| [WD8701](rules/WD8701.md) | error | Capture a variable that is assigned once, or pass the value in | new |
| [WD8801](rules/WD8801.md) | error | Keep Shell types and locks outside the functional core | new |
| [WD8802](rules/WD8802.md) | error | Keep asynchronous work outside the functional core | new |
| [WD8803](rules/WD8803.md) | error | Keep implementations of core types in the functional core | new |
| [WD8901](rules/WD8901.md) | error | Switch rules off in .editorconfig, not in the source of the functional core | new |

## ANcpLua.Analyzers rules that did not come along

Read from ANcpLua/ANcpLua.Analyzers@b457a07; a rule comes back from there if evidence shows agents need it.

| AL IDs | Reason |
| --- | --- |
| AL1001, AL1002, AL1003, AL1004, AL1006, AL1007, AL1008 | Rare in code agents write, or the compiler has it (CS0020 for an integer constant divided by zero). Span comparison and IXmlSerializable are niche. |
| AL1005, AL1010, AL1011, AL1012, AL1703 | Naming or cosmetic: no defect behind it; off by default in ANcpLua.Analyzers since 3.2. |
| AL1009, AL1301, AL1302, AL1303 | Lock choice: rare in code agents write, and AL1009 was a performance preference (off since 3.2). Can come back if agent code shows `lock (this)`. |
| AL1100, AL1101, AL1102, AL1103, AL1104 | ASP.NET Core form binding: framework-specific; the framework reports most of these at startup. |
| AL1105, AL1106, AL1107, AL1108 | Aspire service defaults: depend on the deployment, which the code does not show (off since 3.2). |
| AL1200, AL1201, AL1202, AL1203, AL1204, AL1205, AL1206, AL1207, AL1208, AL1209, AL1210, AL1211, AL1212, AL1213, AL1214, AL1215, AL1216, AL1217, AL1218, AL1219, AL1220 | Equivalent rewrites onto ANcpLua.Roslyn.Utilities helpers: meaningful only inside Roslyn-author repositories; off since 3.2. |
| AL1307 | `_ = task` states the intent the rule questioned, and CS4014 reports an un-awaited call in async code. |
| AL1308 | Noise in nami: its inspection review (docs/inspection-review.md) kept both findings as correct `Parse` calls on validated input. |
| AL1311, AL1312, AL1314 | Depend on intent the code does not show (when a query runs, who opened the transaction, which rounding mode); off since 3.2. |
| AL1313 | CA2016 owns a call that passes no token; nami's inspection review kept the one finding there (`CancellationToken.None` on purpose). |
| AL1400, AL1401, AL1402, AL1403, AL1404, AL1405 | Attributes of the ANcpLua AOT test convention, not code agents write in general. |
| AL1406 | `dynamic` is rare in current agent-written C#; no finding in the five repositories measured for ANcpLua.Analyzers 3.2. |
| AL1407, AL1408, AL1409 | The .NET SDK's trim and AOT analyzers own these where a project sets `IsAotCompatible`. |
| AL1500 | Exhaustive matching over closed hierarchies: C# 15 checks switch expressions over closed types and unions itself, and WD7001 and WD7002 cover what it leaves open. |
| AL1501, AL1502, AL1503, AL1504, AL1505 | Roslyn-author and DuckDB rules: specific to generator code (AL1504 and AL1505 were already removed before b457a07). |
| AL1600, AL1601, AL1602, AL1603, AL1604, AL1605, AL1606 | MSBuild and docs conventions of the ANcpLua repositories (Version.props, analyzer release files), not code agents write in general. |
| AL1700 | IDE0320 (make anonymous function static) in the .NET SDK's code-style analyzers covers it (present in SDK 11.0.101, checked 2026-12-11). |
| AL1702 | Moving off Newtonsoft.Json is a migration, not a text edit; a banned-symbols list owns it. |
