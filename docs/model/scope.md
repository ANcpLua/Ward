# Scope

- **Core** is every type annotated `[Ward.FunctionalCore]`, the types nested inside it, and every type of an
  assembly annotated `[assembly: Ward.FunctionalCore]`. The attribute is matched by metadata name
  (`Ward.FunctionalCoreAttribute`), in source and in referenced assemblies. It applies to assemblies, classes,
  structs, interfaces, enums and delegates. `WardAttributesGenerator` emits it into the consuming compilation
  marked `[Microsoft.CodeAnalysis.Embedded]`, and defines that attribute, as `partial`, only where the project's source
  and the other generators' post-initialization output declare none (setting
  `<WardNoAttributes>true</WardNoAttributes>` or defining `WARD_NO_ATTRIBUTES` omits `Ward.FunctionalCoreAttribute`
  from `WardAttributes.g.cs`).
- A **union** is (a) a type whose `ITypeSymbol.IsUnion` is true, or (b) a class or record with the `closed`
  modifier at a constructed type where `GetClosedDerivedTypeInfo(ct).IsComplete` is true. Its **cases** are
  (a) its `ITypeSymbol.UnionCaseTypes`, (b) its direct subtypes. A closed case with a complete case list stands
  for its direct subtypes, also when it is a hand-written union itself.
- A **union value** is an expression whose type is a union, `Nullable<T>` of a union, or a type parameter
  whose most derived class constraint, including constraints inherited through other type parameters, is closed
  and has a complete case list. A union value that a cast or an implicit conversion turned
  into a base type, an interface or `object` at the head of a `switch`, `is` or `as` still counts as that union value.
  For `WD7001`, `WD7002` and `WD7005`, reading an `object`/`object?` `Value` property of an `ITypeSymbol.IsUnion`
  type (or `Nullable<T>` of one)—including through `?.` or a cast/upcast to `IUnion`—also counts as that union
  value, except where code inside the union's own type reads it. Plain `closed` classes, constrained type
  parameters (including `V where V : Link<int>`), bare `IUnion` values, and a `Value` copied into a local first
  are not followed.
- A closed class can be a hand-written union as well. A value of that type is matched by what it holds, so its
  cases are its `UnionCaseTypes`. As a case of another union, and as the constraint of a type parameter, it stands
  for its direct subtypes: a value of `V where V : Link<int>` is one of the subtypes of `Link<int>`.
- Where the rules apply:
  - inside core: `WD8101` to `WD8304`, `WD8401`, `WD8405`, `WD8601` to `WD8802`;
  - on direct subtypes of every closed class (outside test assemblies): `WD7004`;
  - on every union and union value in the compilation (outside test assemblies): `WD7001`, `WD7002`, `WD7003`, `WD7005`;
  - on types outside core: `WD8803`;
  - on suppression switches and generated-code marks in source that reach core code: `WD8901`.
- Where a rule applies decides its category and default severity. The rules that run on every union, `WD7001`–`WD7005`,
  have category `Unions` and severity `Warning`: they report on install in code that
  nobody marked, so a team on C# 15 can adopt them without a functional core and raise them with
  `dotnet_analyzer_diagnostic.category-Unions.severity = error`. The rules that run because of the attribute, the
  core rules, `WD8803` and `WD8901`, have category `Functional` and severity `Error`: the attribute is the opt-in, so a
  finding fails the build with no further setup. `WD8901` is tagged `WellKnownDiagnosticTags.NotConfigurable`, so
  `.editorconfig` (per-rule or `category-Functional`), `<NoWarn>`, and `#pragma` leave its findings in place; only the
  other `Functional` rules can be lowered in `.editorconfig`.
- Only members declared in source count. Compiler-synthesized members (record `Deconstruct`, copy constructors,
  `EqualityContract`, backing fields) are exempt.
