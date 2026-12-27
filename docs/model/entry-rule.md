# Entry rule (WD8801, WD8802)

A Shell value (for WD8802: an Async value) is reported once, where it enters core code.

1. A written name of a Shell type (for WD8802: of an Async type): the rightmost name token (`File` in `System.IO.File.ReadAllText`, `Task` in
   `Task<int>`). Every position counts: member signatures and bodies, base lists, type arguments, `typeof`, casts,
   `new T(…)`, static member access.
2. Direct syntax forms:
   - a `lock` statement (WD8801), reported at the `lock` keyword;
   - an `async` lambda or anonymous method (WD8802), reported at the `async` keyword.
3. A use without a written type name, on an expression that is **unanchored**:
   - a member of such a type (call, property, field, event, method group, extension method, `using static`
     member): the member name;
   - a target-typed `new(…)` that creates such a type: the `new` keyword;
   - an indexer of such a type: the whole element access;
   - an operator or user-defined conversion of such a type: the operator token, the opening parenthesis of an
     explicit cast, or the operand for an implicit conversion;
   - an expression of such a type used as the operand of `foreach`, `using` or `await`, as an argument, as the
     target of a delegate call, as a returned value (`return`, `yield return`, expression-bodied member or
     expression-bodied lambda): that expression;
   - an extension method of such a type that a `foreach`, an `await`, a deconstruction, a positional pattern or
     a clause of a query expression binds without naming it (`GetEnumerator`, `GetAwaiter`, `Deconstruct`,
     `Select`, `Where`): the operand, the deconstructed value, the positional pattern, or the keyword of the
     first such clause of the query.

An expression is **anchored** when it, or a receiver inside it, is already reported by this rule, or when it
reads a parameter, local, field or property whose type syntax carries a reported name. A local is also anchored
when each assignment comes from an anchored expression, including copies, `foreach` elements and pattern bindings.
Each result alternative of a conditional, coalescing or switch expression assigned to a local needs an anchor.
A `using` declaration anchors its resource at the initializer. For
`var r = new StreamReader(path); var copy = r; copy.ReadLine();`, the only report is at `StreamReader`.
The target type of a target-typed `new` also anchors it when that type is written and reported in core.
A collection expression hands its target type on to its elements and is anchored by that type or by an element.
For an array the message names the element type.
An anchored expression adds nothing.
Attribute lists, `using` directives, `nameof` operands and documentation comments lie outside the rule.

WD8601 reports `dynamic`, so a call bound at run time is already marked at its source.
