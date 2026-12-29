# Ward

Roslyn rules for C# that coding agents write, and `ward`, a command that tells the agent what each
rule wants. The rules catch what agents get wrong and a build does not: a catch-all that drops the
failure, a result value nobody reads, `.Result` inside async code, the system clock as a hidden
input, a `_` arm that hides the next union case from the compiler, a `NotImplementedException` stub, a suppression
without a reason. Each rule has one fix an
agent can apply without guessing intent.

| Package | What it is |
| --- | --- |
| `ANcpLua.Ward` | the analyzers (`WD` rule IDs), referenced by a project |
| `ANcpLua.Ward.Cli` | the .NET tool; the command is `ward` |

Ward started on 2026-12-11 from the rules of ANcpLua.Analyzers that caught real defects, and
absorbed `ANcpLua.Fprog.Analyzers` in 1.0.0 without legacy `FP` shims or IDs; `docs/rules.md` maps
each old `AL` ID to its `WD` ID or says why it did not come along.

## Use

Both packages are on nuget.org. In a repository, the analyzers go in as a package reference and the
command as a local tool, so every agent there runs the same version as `dotnet ward`:

```xml
<PackageReference Include="ANcpLua.Ward" Version="1.0.4" PrivateAssets="all" />
```

```sh
dotnet new tool-manifest      # once, if the repository has no .config/dotnet-tools.json
dotnet tool install ANcpLua.Ward.Cli
dotnet ward brief
```

In a folder without that manifest, `dotnet ward brief` fails ("Could not execute because the specified
command or file was not found"). One command works anywhere, without installing anything (.NET 11 SDK or
later; checked with SDK 11.0.101 on 2026-12-11):

```sh
dnx -y ANcpLua.Ward.Cli brief      # any ward command: dnx -y ANcpLua.Ward.Cli explain WD2002
```

`dotnet tool install --global ANcpLua.Ward.Cli` puts `ward` on the PATH for good. The brief needs no
CLI at all: it is [docs/brief.md](docs/brief.md) here, and `docs/brief.md` inside the ANcpLua.Ward package
a project already references (`~/.nuget/packages/ancplua.ward/<version>/docs/brief.md`).

```text
ward brief                  before writing C#: every rule as one do/don't line
ward rules                  ID, severity, title, the AL ID it replaces
ward explain WD2002         one rule: what it catches, why, bad and good code, the fix steps
dotnet build | ward why     each Ward finding grouped by rule, with its fix once
ward why "<build line>"     the same for lines passed as arguments (stdin is not read then)
ward check [path] [options] rebuild (Debug by default, no incremental skip) and read Roslyn SARIF
                            diagnostics (`why` and `check` take --json and --skip-tests)
```

`ward explain` also takes the old IDs (`ward explain AL1305`). `ward why` and `ward check` exit 1 when
the build has Ward findings, so a script can gate on them; `check` exits 3 or 4 when the build itself
failed (without or with Ward findings) and names the projects with errors. `check` exits 0 only when
Ward ran and found nothing: it says how many projects and files Ward ran on, and exits 5 when the build
succeeded but no project ran Ward (none references `ANcpLua.Ward`, or `<Ward>off</Ward>` / `NoWarn` suppressed `WD0000`).
An incremental build prints no warnings for a project that is up to date, so `dotnet build | ward why` after an unchanged build reads as clean;
`ward check` rebuilds everything for that reason.

`--json` prints structured JSON to stdout (with build status on stderr for `ward check`) for both
`ward why` and `ward check`: exit code, counts, grouped `rules[]` (each containing `findings[]` with
`path`/`line`/`column`/`endLine`/`endColumn`/`severity`/`message`/`project`/`isTest`, where
`endLine`/`endColumn` carry full end spans when provided by SARIF or 4-number build lines, and
otherwise match `line`/`column`), `fix[]` steps, `leaveAlone`, `otherDiagnostics`, and for
`ward check` also `buildSucceeded`, `projectsAnalyzed`, `filesAnalyzed`, `source` (`"sarif"` or
`"console"`), and `buildErrors`. `ward check` captures Roslyn SARIF v2.1 output through a temporary
MSBuild targets file and falls back to parsing console lines when the command already passes
`CustomAfterMicrosoftCommonTargets` (`-p:`, `/p:`, `--property:`, or `/property:`) or writes no
valid `.sarif` file with a `runs` array.

`--skip-tests` drops the findings of test projects: a project whose file uses `MSTest.Sdk`, sets
`IsTestProject` or `IsTestingPlatformApplication` to `true`, or references a test framework package
(MSTest, xUnit, NUnit, TUnit, Microsoft.NET.Test.Sdk). `ward check` records each compiled project's
path alongside its SARIF file, while `ward why` (and console fallback) reads the `[...proj]` at
the end of each build line; a test framework that a `Directory.Build.props` adds is not seen.

## Rules

See [docs/rules.md](docs/rules.md). Bands 1–7 (`WD1001`–`WD7005`) are warnings by default and apply
across the compilation (the union rules `WD7001`–`WD7005` and `WD3001` skip test assemblies, and
`WD3001` also requires `System.TimeProvider` to exist in the compilation). Band 8 (`WD8101`–`WD8901`,
category `Functional`) is opt-in and defaults to `Error` on code marked `[Ward.FunctionalCore]` or
`[assembly: Ward.FunctionalCore]`, with `WD8803` checking non-core types that extend or implement
a core type and `WD8901` checking source suppressions and generated-code marks reaching core
declarations ([docs/model/scope.md](docs/model/scope.md)). A repository adjusts severities of
configurable rules in `.editorconfig` (`dotnet_diagnostic.WD2002.severity = none`, with a comment
that says why); `WD8901` is tagged `NotConfigurable` and cannot be lowered or disabled via
`.editorconfig`, `<NoWarn>`, or `#pragma` ([docs/rules/WD8901.md](docs/rules/WD8901.md)).

### Functional core (`[Ward.FunctionalCore]` and `<WardTypes>`)

`ANcpLua.Ward` generates `[Ward.FunctionalCore]` (`WardAttributesGenerator`, marked with Roslyn's
`[Microsoft.CodeAnalysis.Embedded]` so projects with `InternalsVisibleTo` stay warning-free). It defines
`EmbeddedAttribute` only where the project's source and the other generators' post-initialization output
declare none; 1.0.1 and 1.0.2 always did, which broke the build with CS0260 beside a generator that declares it
without `partial` (seen with MapsterExtensions.Generator 3.1.0, 2026-12-27). `<WardNoAttributes>true</WardNoAttributes>` (or defining
`WARD_NO_ATTRIBUTES`) omits `[Ward.FunctionalCore]` from `WardAttributes.g.cs`; the check for
`EmbeddedAttribute` still runs unless `<Ward>off</Ward>` removes the analyzer/generator.

To also compile Ward's eight `public` functional-core types (`Ward.Option<T>`, `Ward.Some<T>`,
`Ward.None`, `Ward.Result<T, TError>`, `Ward.Ok<T>`, `Ward.Error<TError>`,
`Ward.EquatableArray<T>`, and its static collection-builder companion `Ward.EquatableArray`), set
`<WardTypes>true</WardTypes>` (or define `WARD_TYPES`) **only in the single owning domain
`.csproj`** — never in `Directory.Build.props` across referencing projects, which triggers `CS0436`.

To mark trusted third-party pure namespaces or types for `WD8801`, set `ward_pure_apis` in
`.editorconfig` (for example `ward_pure_apis = System.Text.RegularExpressions`). See
[docs/BOUNDARIES.md](docs/BOUNDARIES.md) and [docs/model/purity.md](docs/model/purity.md) for the
functional-core model.

`<Ward>off</Ward>` (since 0.1.2; checked 2026-12-12 with WD1001 on SDK 11.0.101) in a project or
`Directory.Build.props` turns all of Ward off while the package stays installed: the analyzer leaves
the compilation, `WardTypes.cs` is omitted (1.0.0+), and the attribute generator leaves the
compilation (1.0.1+; 1.0.0 omitted `WardAttributes.cs`).
ANcpLua.NET.Sdk installs Ward in every C# project, so this switch is how a repository says no.
