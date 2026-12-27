# Ward

Roslyn analyzers for C# that coding agents write (package `ANcpLua.Ward`, rule IDs `WD`), and the
`ward` command that gives an agent each rule's fix (package `ANcpLua.Ward.Cli`). README.md is for
people who use it; this file is for agents who change it.

## Architecture

```text
src/Ward.Cli/Catalog.cs            every rule's text (Ward.Cli.Core): ID, old AL ID, title, message, what it catches,
                                   why it matters for agents, bad and good code, fix steps, what it leaves alone
src/Ward.Cli/Core/                 pure core ([Ward.FunctionalCore] per type): Text, TestProjectRules,
                                   BuildAnalysis, GeneratorCore, ScaffoldCore
src/Ward.Cli/Program.cs, Sarif.cs, JsonOutput.cs, Generator.cs, Scaffold.cs, TestProjects.cs   imperative shell: args, console/JSON output, SARIF capture, fs, dotnet build, XML load
src/Ward.Analyzers/WardAnalyzer.cs, Syntax.cs   base analyzer (skips generated code, concurrent) and pure syntax helpers (`Ward.SyntaxFacts`)
src/Ward.Analyzers/Rules/          one analyzer per rule, `WD####NameAnalyzer.cs`; finds the code, nothing else
src/Ward.Analyzers/AsyncVoid.cs, SqlHoles.cs, ImmutableCollections.cs   detection two rules share: WD2001/WD2005 split async void by
                                   whether something requires the `void`, WD5001/WD5002 split SQL holes by position,
                                   WD6001/WD6002 share System.Collections.Immutable type lookup
src/Ward.Analyzers/UnionCases.cs   what a pattern over a union takes, asked by WD7001 and WD7002, plus union helpers for WD7003
src/Ward.Analyzers/Functional/     functional-core engine (purity, reach, guards, union model, `MemberTable.tsv`)
src/Ward.Analyzers/Descriptors.g.cs   generated: one DiagnosticDescriptor per rule, plus WD0000 (below)
src/Ward.Analyzers/WardProbeAnalyzer.cs  WD0000, not a rule: "Ward ran on X (N files)" when WardCheck=true
src/Ward.Analyzers/WardAttributesGenerator.cs   incremental generator emitting [Embedded] [Ward.FunctionalCore], and a partial EmbeddedAttribute where source and post-init output declare none
src/Ward.Analyzers/buildTransitive/   `ANcpLua.Ward.props` (WardCheck + `<Ward>off</Ward>`), `ANcpLua.Ward.targets`,
                                   `sources/WardTypes.cs` (opt-in via `<WardTypes>true</WardTypes>`)
scripts/member_table.py, member_candidates.py, member_hand_candidates.tsv   member-table verifier against the pinned SDK
docs/rules.md, docs/rules/WD####.md   generated: index with the AL mapping, one page per rule
docs/brief.md                      generated: `ward brief` as a file, packed into ANcpLua.Ward for agents without the CLI
docs/ward.editorconfig             generated: every rule at its default severity, with its fix line
docs/BOUNDARIES.md, docs/model/    functional-core purity, reach, scope, entry-rule and C# 15 specifications
tests/Ward.Tests/                  MSTest on Microsoft.Testing.Platform: rules compiled in memory, fuzzing, `ward` CLI
tests/Ward.Functional.Tests/       MSTest suite covering Band 7–8 functional-core & union edge cases and package sources
```

The catalog is the one place a rule's words live, so the build message, the rule page and
`ward explain` cannot disagree. It sits in the CLI and not in the analyzer so the analyzer DLL holds
constant descriptors (RS1017 wants constant IDs) and none of the long text. ID bands: 1xxx failures and results, 2xxx async, 3xxx hidden state, 4xxx hiding a problem from the tools,
5xxx security, 6xxx equality, 7xxx unions, 8xxx opt-in functional core (`[Ward.FunctionalCore]`).

Each descriptor's message ends with `(ward explain WD####)`, and the .NET 11 SDK prints the help link
after it (seen in a build on 2026-12-11), so an agent reading a build line finds the fix either way.
`ward why` strips both when it groups lines.

`ward check` passes `-p:WardCheck=true`, and the probe reports WD0000 once per project, so a clean
check says how many projects and files Ward saw. It also injects a temporary `BeforeTargets="CoreCompile"`
targets file via `CustomAfterMicrosoftCommonTargets` (`Sarif.cs`) to read Roslyn SARIF v2.1 output and
`.project` sidecars directly (falling back to console line parsing when the caller passes
`CustomAfterMicrosoftCommonTargets` on the command line (`-p:`, `/p:`, `--property:`, or `/property:`)
or no valid `.sarif` file with a `runs` array is produced); both `why` and `check` accept
`--json` (`JsonOutput.cs`). The second feedback agent (2026-12-11) had to plant a
violation to tell "no findings" from "analyzer not loaded". Since 0.1.1 a successful build without a
WD0000 probe diagnostic exits 5, because a script that reads only the exit code took 0.1.0's exit 0 for clean.

RS2008 (release tracking) does not look at `Descriptors.g.cs`, which is marked auto-generated, so the
project has no AnalyzerReleases files; the catalog and the GitHub release notes are the release record.

The analyzers compile against Microsoft.CodeAnalysis.CSharp 5.12.0, the compiler inside .NET SDK 11.0.101
(`csc.deps.json`, 2026-12-11). A newer pin would fail to load in that compiler with CS9057. They do not
use ANcpLua.Roslyn.Utilities, so the package ships one DLL.

## Add a rule

1. `dotnet run --project src/Ward.Cli -- new <PascalName> --band <1-9>` adds a catalog entry with the
   next free ID and writes `src/Ward.Analyzers/Rules/WD####<Name>Analyzer.cs` (bands `1-8` are currently defined).
2. Fill every `TODO` of the entry. The message is one sentence without a period (RS1032) and names the
   value at fault through `{0}`; the fix steps are edits an agent can make without knowing intent the
   code does not show. A rule whose fix needs that intent stays out: ANcpLua.Analyzers 3.2 measured
   such rules as noise (commit d7b58e2 there, 2026-12-11).
3. `dotnet run --project src/Ward.Cli -- gen`, then write the analyzer against `Descriptors.WD####`.
4. Add the rule's plainest case to `s_truePositives` in `tests/Ward.Tests/RuleRegistrationTests.cs`
   (`EachRuleReportsItsTruePositive` fails for a catalog rule without one), add a compile-verified
   harness for its `Bad` and `Good` snippets in `tests/Ward.Tests/CatalogExamplesTests.cs`
   (`EveryCatalogRuleHasAnExampleHarness` fails for a catalog rule without one), and add a test for
   each kind of code the rule's `Silent` text leaves alone.
5. Run the fuzz test for a minute with a seed nobody used, since the suite's own run is short and fixed:
   `WARD_FUZZ_SECONDS=60 WARD_FUZZ_SEED=$RANDOM WARD_FUZZ_OUT=<scratch folder> dotnet artifacts/bin/Ward.Tests/release/Ward.Tests.dll --filter 'FullyQualifiedName~FuzzTests'`.
   What it finds becomes a row of `WhatWasFound_StaysFixed`.
6. Build, and try the rule on real code: a scratch copy of a repository that references the package
   (see "Agent feedback").

To drop a rule, delete its catalog entry, its analyzer file, its `s_truePositives` entry in
`tests/Ward.Tests/RuleRegistrationTests.cs`, its `s_harnesses` entry in
`tests/Ward.Tests/CatalogExamplesTests.cs`, and any rule-specific tests; then run `gen`, and name in
the commit message the last commit that has it. Rules are self-contained, so one comes back from git
whole. Alexander's standing rule since 2026-12-11: a rule that isn't meaningful, cohesive or useful
is deleted that way.

## Gate

```bash
heavy dotnet build Ward.slnx -c Release          # warnings are errors in Release (ANcpLua.NET.Sdk)
python3 -B scripts/member_table.py               # member table matches the pinned SDK's reference pack
dotnet artifacts/bin/Ward.Cli/release/ward.dll gen --check   # exit 1 on drift, or an analyzer file without a catalog entry
dotnet tool restore
dotnet tool run ref -- effects artifacts/bin/Ward.Cli/release/ward.dll --type 'Ward.Cli.Core.*' --pure
dotnet tool run ref -- effects artifacts/bin/Ward.Analyzers/release/Ward.Analyzers.dll --pure \
  --type 'Ward.SyntaxFacts' --type 'Ward.AsyncVoid' --type 'Ward.SqlHoles' \
  --type 'Ward.ImmutableCollections' --type 'Ward.UnionCases' --type 'Ward.Descriptors'
dotnet tool run ref -- check src/Ward.Analyzers/Ward.Analyzers.csproj --forbid-package 'Microsoft.CodeAnalysis.Workspaces*'
dotnet tool run ref -- reflection artifacts/bin/Ward.Analyzers/release/Ward.Analyzers.dll --fail-on-findings
! git grep -n -E 'SuppressMessage\([^)]*"WD8901|pragma warning disable[^\n]*WD8901' -- 'src/'
heavy dotnet test --solution Ward.slnx -c Release --no-build
```

The build takes ANcpLua.NET.Sdk, MSTest.Sdk and the .NET SDK at the versions in `global.json`;
`Directory.Build.props` names ANcpLua.NET.Sdk once. `Ward.Cli` dogfoods `Ward.Analyzers` directly from
source (`OutputItemType="Analyzer"`, with `WardAttributesGenerator` emitting `[Ward.FunctionalCore]`)
along with `WardTypes.cs`; `Ward.Cli.Core`
types carry `[Ward.FunctionalCore]` and are held pure by both Ward's Band 8 build rules and
`ref effects --type 'Ward.Cli.Core.*' --pure`. The six shared `Ward.Analyzers` helper/descriptor types
(`Ward.SyntaxFacts`, `Ward.AsyncVoid`, `Ward.SqlHoles`, `Ward.ImmutableCollections`, `Ward.UnionCases`,
`Ward.Descriptors`) are held pure by `ref effects --pure`.
`heavy` (~/.local/bin) makes heavy steps on this Mac take turns; exit 75 means retry. Both `ci.yml` and
`publish.yml` run the full gate (Release build with warnings as errors, `member_table.py`, `gen --check`,
`dotnet tool restore`, both `ref effects --pure` checks, `ref check`, `ref reflection`, the `WD8901` guard,
and tests) before `publish.yml` packs.

## Tests

`tests/Ward.Tests` came in 0.1.1, after a debunk of 0.1.0 on 2026-12-11 found what neither the build nor
`gen --check` shows: WD2001's and WD2003's fixes did not compile in some places they were reported
(CS0738, CS1996), `ward why "<line>"` waited on an open stdin, `ward check` exited 0 when Ward never ran,
and an emptied or unregistered analyzer passed the gate. The suite:

- Rules: `Compiler` compiles a case against the test host's .NET runtime, fails the test when the case
  itself does not compile, and runs every `[DiagnosticAnalyzer]` type in Ward.Analyzers.dll. For a rule
  with a mechanical fix (WD2001 methods, WD2002 in-place cases, WD2003, WD2005) a test applies the fix
  and compiles the result (WD2002's 5 non-in-place cases assert `Fixes.Apply` returns null); for WD2002
  it checks no WD2002 finding remains, and for WD2005 it checks neither WD2001 nor WD2005 remains.
- A rule's fix must compile where the rule reports. Where it does not, the code is still reported, under a
  rule whose fix does (WD2005 beside WD2001, WD5002 beside WD5001): a skipped finding hides the bug, which
  is why 0.1.1's first cut, which skipped them, was reverted the same day.
- Registration and catalog examples: the DLL's analyzers support exactly the catalog's IDs plus WD0000,
  each through the class named `{Id}{Name}Analyzer`, each rule reports its true positive, and
  `CatalogExamplesTests` compiles and analyzes every rule's `Bad` and `Good` snippet directly from
  `Catalog.Rules`.
- Any code: `FuzzTests` changes the C# of the other tests at random, keeps what compiles as new material, and
  checks what holds for every input: no rule throws or hangs, two runs agree, a message is one line and names
  something, the fix WD2001 to WD2003 give compiles, and comments or parentheses change no finding. Its first
  minute on 2026-12-23 found both SQL rules blind to a string in parentheses and messages of two lines. It has
  no coverage feedback: SharpFuzz's driver, libfuzzer-dotnet, has releases for Linux and Windows and none for macOS
  (v2025.05.02, read 2026-12-23); worth another look when this test stops finding anything in a new rule.
- CLI: `ward` from the test output as a child process (`WardCli`). The `check` tests build a scratch
  project with `dotnet build`, which takes about a second each.

Each test that came with a 0.1.1 or 0.1.3 fix was checked by reverting that fix and seeing the test fail;
the commit messages of 0.1.1 and of issue 1's fixes in 0.1.3 list the reverts and what failed.

## Agent feedback

The tests hold what a rule must and must not report; whether a finding helps an agent is judged by agents
that build real code with it. Copy a project to a scratch folder outside `~/RiderProjects`, reference the
packed prerelease from a local source, and run an agent on the Anthropic API key:

```bash
VITALS_ANTHROPIC_KEY=anthropic-ref-optimize claude-opus --effort medium "<prompt>"
```

Ask it to build, read the findings through `ward check` and `ward explain`, fix one or two, and say
which findings helped, which misled, and what `ward` should say differently. Each run costs money on that
key, so make it one focused run per question: the two on 2026-12-11 cost $0.45 and $0.46 at effort medium
(`--output-format json` reports `total_cost_usd`).

Before an agent run, measure: build scratch clones with the analyzer DLL attached through
`-p:CustomAfterMicrosoftCommonTargets=<file with an Analyzer item>` and count findings per rule. On
2026-12-11 that took 0.0.1-pre's 143 findings in ErrorOrX, nami, ancplua-fprog and RefTrace to 31 in
0.0.3-pre (commit messages have the per-rule reasons).

## Release

A pushed tag publishes. `.github/workflows/publish.yml` runs on `v*`: the full gate (Release build with
warnings as errors, `member_table.py`, `gen --check`, `dotnet tool restore`, `ref effects --pure` on `ward.dll` and
`Ward.Analyzers.dll`, `ref check`, `ref reflection`, the `WD8901` guard, and the tests), pack of both packages with the tag's version, push to nuget.org through trusted
publishing (`NuGet/login` as ANcpLua; nuget.org's policy names this repository and `publish.yml` with no
environment, so the file keeps its name), and the GitHub release with both `.nupkg` files, a prerelease
when the tag has a `-`. 0.1.0 was the first version on nuget.org (2026-12-11); 0.0.1-pre to 0.0.3-pre
exist only as GitHub prereleases.

1. Gate on `main` and push; `ci.yml` runs the same full gate on every push to `main`.
2. `git tag -a vX.Y.Z -m "..."` and `git push origin vX.Y.Z`.
3. Watch the run (`gh run watch`), then the flat-container index of both packages
   (`https://api.nuget.org/v3-flatcontainer/ancplua.ward/index.json` and `…/ancplua.ward.cli/index.json`). nuget.org
   listed 1.0.3 46 minutes after the push (2026-12-27).

What a release sets off: the job `doorbell` in `publish.yml` rings Renovate in ANcpLua.NET.Sdk, whose pull request
raises Ward there and merges itself; that push publishes a new SDK, and the SDK's `release-train.yml` rings the
repositories in its variable `TRAIN_CONSUMERS` and writes a scorecard into the run summary. Two things need a hand:
a new finding or a build break in a consumer keeps its Renovate pull request red (push the fix to
that branch; on 2026-12-27 Ward 1.0.2's WD7005 did so in nami and Paperless), and packages built with the new SDK
(RefTrace, dotcov, ErrorOrX) publish by their own procedure, not by the pull request. A pushed package is not a listed
one: nuget.org answered 404 for 1.0.3 for 46 minutes after the push, and the doorbell gave up at 10 minutes (90 since that day).
If it fails, ring by hand once both packages are listed:
`gh workflow run release-train.yml -R ANcpLua/ANcpLua.NET.Sdk -f mode=full -f packages=ANcpLua.Ward@X.Y.Z,ANcpLua.Ward.Cli@X.Y.Z`.

1.0.0 is the unified release that absorbed `ANcpLua.Fprog.Analyzers`. The tag sets a release's version;
`VersionPrefix` in `Directory.Build.props` counts for local builds, whose `-local` keeps a local pack from
having a published version's number.

`main` takes commits directly after the gate, pushed at once; the only pull requests here are Renovate's.
