# C# 15 facts the rules build on

Observed with SDK 11.0.100 and 11.0.101, whose compiler is Roslyn 5.12.0, and with the 5.12.0 packages.

| Fact | Consequence |
| --- | --- |
| `public union Pet(Cat, Dog, Bird);` declares a struct: `TypeKind.Struct`, `IsUnion` is true, it implements `System.Runtime.CompilerServices.IUnion`. `ITypeSymbol.UnionCaseTypes` returns its case types with type arguments substituted, also for a hand-written `[Union]` type. It is empty for a closed class and for `Nullable<T>` of a union | Cases of a union come from `UnionCaseTypes`; unwrap `Nullable<T>` first |
| `default(Pet)` and `new Pet()`, including their target-typed forms, hold no case because `Pet.Value` is an `object?` auto-property. A switch expression that names every case then throws `SwitchExpressionException`, and the compiler stays silent. A hand-written `[Union]` struct can compute `Value` from its own fields | WD7003 checks zero initialization of unions with a `Value` auto-property |
| A `null` arm on a union struct compiles and makes the switch complete for the empty value | A `null` arm is ordinary handling, WD7001 leaves it alone |
| `closed` applies to classes and record classes, makes the type abstract (`new` gives CS0144) and keeps its direct subtypes in the same assembly (CS9382 for a direct subtype elsewhere). `GetClosedDerivedTypeInfo(ct).ClosedDerivedTypes` lists them | A closed class is a union where the compiler can list all its cases |
| For `closed class Root<T>` with `Marked<T> : Root<T>` and `Extra<T> : Root<List<T>>`, `GetClosedDerivedTypeInfo(ct)` at `Root<T>` gives `IsComplete` false and lists only `Marked<T>`. It is complete at `Root<int>` with `Marked<int>` and at `Root<List<int>>` with `Marked<List<int>>` and `Extra<int>` | A switch expression over `Root<T>` that names only `Marked<T>` gets CS8509. The compiler requires a catch-all when the list is incomplete |
| A case may itself be `closed`. A switch expression that names the leaf types is complete for the compiler | Nested unions; a case is finished when it is `sealed` or `closed` (WD7004) |
| The compiler checks switch **expressions** over unions and closed classes (CS8509, CS8655 for a missing `null`) | Switch statements are WD7002's job; switch expressions are the compiler's |
| A `_`, `var x` or `object` arm satisfies the compiler and hides every case added later | WD7001 |
| For `T s where T : Wide, Narrow`, with `Wide : Shape` and `Narrow : Polygon`, the compiler accepts a switch expression covering the cases of `Polygon` in either constraint order | A type parameter is a union value when its most derived class constraint is closed and has a complete case list |
| Pattern operations over a union carry `InputType` = the union and `NarrowedType` = the case. For `x is Cat` the type pattern operation is implicit and its syntax is the whole `is` expression | Take spans from syntax for `is` |
| `(object)pet` is a boxing conversion whose operand has the union type. A switch on the boxed value tests the `Pet` wrapper: `case Cat:` is never taken. A closed class behind such a cast is still matched by its subtypes | Look through casts on the governing expression; WD7002 reports every case of a union struct behind one |
| `ISwitchExpressionOperation.IsExhaustive` is false for a complete switch over a closed hierarchy and over a union struct without a `null` arm | Compute coverage from the cases |
| With `LangVersion preview`, a pointer declaration and `unsafe(expr)` compile outside an `unsafe` block. With C# 15 they are errors (CS0214, CS8652) | WD8107 is syntactic and covers both |
| A syntax node action runs once per node, also inside a union body. The driver skips the defining part of a partial constructor | Syntax node actions need no containing-symbol filter; WD8103 walks the semantic model |
| Extension indexers, collection expression arguments `[with(...), ..]` and labeled `break`/`continue` compile and analyze cleanly | Each has a test that pins this |
| Runtime async (`<Features>runtime-async=on</Features>`) changes code generation only; syntax and symbols are the same | WD8802 behaves the same with the feature on; one test pins this |
