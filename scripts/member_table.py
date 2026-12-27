"""Check the member table against the candidates of the pinned SDK (docs/model/purity.md).

The table is src/Ward.Analyzers/Functional/MemberTable.tsv. The build compiles it into the analyzer DLL. This
script regenerates the candidates with member_candidates.py and fails, naming each member, when

- a candidate has no row, or a row has no candidate;
- a settable property has both its P: row and accessor rows, or a row for only one of its accessors;
- a row is malformed: unsorted or repeated ids, unknown classes, a precondition outside the grammar below or on a
  row without `partial`, a fifth column (hidden unless: the condition under which a hidden member reads none of its
  hidden inputs) outside the grammar or on a row without `hidden`, an unknown variable or fact argument in either
  condition, an `effect(target)` whose target is neither `this` of an instance member, a parameter of the member nor
  `global`, or whose targets are repeated or out of order (`this`, the parameters in signature order, `global`), a
  reported row (partial, hidden, effect) without an instead, a total or limit row with one;
- a member of Functional/ConstantMembers.cs has no row with `partial`.

Precondition grammar (MemberTable.cs parses the same):
    or    := and ('||' and)*
    and   := unary ('&&' unary)*
    unary := '!' unary | '(' or ')' | 'HasValue' | fact | cmp
    fact  := FACT '(' name (',' name)* ')'
    cmp   := sum ('==' | '!=' | '<' | '<=' | '>' | '>=') sum
    sum   := term (('+' | '-') term)*
    term  := '-'? (variable | literal)
A variable is a parameter name of the member, `value` for a setter, or `n`: the size of the receiver of an instance
member, or of the first argument of a static member or constructor. A fact is decided at analysis time
(docs/model/purity.md, "The member table"): `comparable(T)`, `nullable(T)`, `floating(T)`, `vector(T)` and `real(T)` name a type parameter of the member or of its type; `comparer`,
`culturefree`, `nullvalue`, `nonempty`, `format`, `composite`, `invariant`, `zonefree`, `zoned` and `dated` name one parameter; `distinct` names the parameter
that holds the key or the pairs, then optionally the key selector and the key comparer; `samevalue` names the key
selector, optionally the element selector, the key comparer and the value comparer; `replacing`, `empty` and `exact` name one
parameter, or `this` for the receiver of an instance member; `address` names the URI text parameter and optionally the `UriKind` parameter.

Usage:  python3 scripts/member_table.py           check, print the problems, exit 1 on any
"""
import re
import sys
from pathlib import Path

import member_candidates as candidates_script

ROOT = Path(__file__).resolve().parents[1]
TABLE = ROOT / "src" / "Ward.Analyzers" / "Functional" / "MemberTable.tsv"
CONSTANT_MEMBERS = ROOT / "src" / "Ward.Analyzers" / "Functional" / "ConstantMembers.cs"
# The facts of the precondition grammar: name -> (what the arguments name, fewest, most arguments).
FACTS = {"comparable": ("type", 1, 1), "nullable": ("type", 1, 1), "floating": ("type", 1, 1), "comparer": ("parameter", 1, 1),
         "culturefree": ("parameter", 1, 1), "exact": ("value", 1, 1), "nullvalue": ("parameter", 1, 1), "vector": ("type", 1, 1), "real": ("type", 1, 1), "nonempty": ("parameter", 1, 1),
         "format": ("parameter", 1, 1), "composite": ("parameter", 1, 1), "invariant": ("parameter", 1, 1),
         "distinct": ("parameter", 1, 3), "samevalue": ("parameter", 1, 4), "zonefree": ("parameter", 1, 1), "zoned": ("parameter", 1, 1),
         "dated": ("parameter", 1, 1), "replacing": ("value", 1, 1), "empty": ("value", 1, 1),
         "address": ("parameter", 1, 2)}
KINDS = ("clock", "timezone", "culture", "platform", "hash", "random", "global")
REPORTED = ("partial", "hidden", "effect")
TOKEN = re.compile(r"\s*(\|\||&&|==|!=|<=|>=|<|>|!|\(|\)|,|\+|-|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?|[A-Za-z_][A-Za-z_0-9]*)")
LITERAL = re.compile(r"\d+(?:\.\d+)?(?:[eE][+-]?\d+)?")


def read_table(path=TABLE):
    """Return [(line number, [id, classes, precondition, instead(, hidden unless)])] for the rows, skipping # lines."""
    rows = []
    for number, line in enumerate(path.read_text(encoding="utf-8").split("\n"), start=1):
        if line and not line.startswith("#"):
            rows.append((number, line.split("\t")))
    return rows


def class_problem(text):
    """None when the classes are written in their canonical form, else the reason."""
    parts = text.split(",")
    order = []
    for part in parts:
        if part.startswith("hidden(") and part.endswith(")") and part[7:-1] in KINDS:
            order.append((3, KINDS.index(part[7:-1])))
        elif part in ("total", "partial", "limit"):
            order.append((("total", "partial", "limit").index(part), 0))
        elif part.startswith("effect(") and part.endswith(")") and part[7:-1]:
            order.append((4, len(order)))
        else:
            return f"unknown class {part!r}"
    if order != sorted(set(order)):
        return "classes repeated or out of order (total, partial, limit, hidden(kind)..., effect(target)...)"
    if "total" in parts and len(parts) > 1:
        return "total stands alone"
    if "partial" in parts and "limit" in parts:
        return "partial includes the limit failures; write partial alone"
    return None


class Precondition:
    """Parses a precondition and lists the variables it names."""

    def __init__(self, text):
        self.items, self.index, self.variables, self.facts = self.tokens(text), 0, set(), []
        self.disjunction()
        if self.peek() is not None:
            raise ValueError(f"unexpected {self.peek()!r}")

    @staticmethod
    def tokens(text):
        items, position, text = [], 0, text.strip()
        while position < len(text):
            match = TOKEN.match(text, position)
            if not match:
                raise ValueError(f"unexpected text {text[position:position + 10]!r}")
            items.append(match.group(1))
            position = match.end()
        return items

    def peek(self):
        return self.items[self.index] if self.index < len(self.items) else None

    def take(self, expected=None):
        item = self.peek()
        if item is None or expected is not None and item != expected:
            raise ValueError(f"expected {expected or 'more'}, got {item!r}")
        self.index += 1
        return item

    def disjunction(self):
        self.conjunction()
        while self.peek() == "||":
            self.take()
            self.conjunction()

    def conjunction(self):
        self.unary()
        while self.peek() == "&&":
            self.take()
            self.unary()

    def unary(self):
        if self.peek() == "!":
            self.take()
            self.unary()
        elif self.peek() == "(":
            self.take()
            self.disjunction()
            self.take(")")
        elif self.peek() == "HasValue":
            self.take()
            self.variables.add("HasValue")
        elif self.peek() in FACTS and self.index + 1 < len(self.items) and self.items[self.index + 1] == "(":
            name = self.take()
            self.take("(")
            arguments = [self.take()]
            while self.peek() == ",":
                self.take()
                arguments.append(self.take())
            self.take(")")
            if not all(re.fullmatch(r"[A-Za-z_][A-Za-z_0-9]*", argument) for argument in arguments):
                raise ValueError(f"{name} takes names, got {', '.join(arguments)}")
            self.facts.append((name, arguments))
        else:
            self.sum()
            if self.peek() not in ("==", "!=", "<", "<=", ">", ">="):
                raise ValueError(f"expected a comparison, got {self.peek()!r}")
            self.take()
            self.sum()

    def sum(self):
        self.term()
        while self.peek() in ("+", "-"):
            self.take()
            self.term()

    def term(self):
        if self.peek() == "-":
            self.take()
        item = self.take()
        if LITERAL.fullmatch(item):
            return
        if not re.fullmatch(r"[A-Za-z_][A-Za-z_0-9]*", item):
            raise ValueError(f"expected a variable or a literal, got {item!r}")
        self.variables.add(item)


def accessor_ids(member):
    """The documentation-comment ids Roslyn gives the getter and setter of a property."""
    owner, name = member.id[2:].split("(", 1)[0].rsplit(".", 1)
    types = [kind for _, kind in member.parameters]
    getter = f"M:{owner}.get_{name}" + (f"({','.join(types)})" if types else "")
    setter = f"M:{owner}.set_{name}({','.join(types + [member.returns])})"
    return getter, setter


def effect_targets(classes):
    """The targets of the effect classes of a row, in their order."""
    return [part[7:-1] for part in classes.split(",") if part.startswith("effect(")]


def effect_problems(targets, parameters, instance):
    """The targets of one row's effect classes that do not fit the member, or are repeated or out of order."""
    problems = []
    rank = {"this": 0, **{name: 1 + index for index, name in enumerate(parameters)}, "global": len(parameters) + 1}
    for target in targets:
        if target == "this" and not instance:
            problems.append("effect(this) on a member without a receiver")
        elif target not in rank:
            problems.append(f"effect({target}) names no parameter of the member, nor this or global")
    known = [rank[target] for target in targets if target in rank]
    if known != sorted(set(known)):
        problems.append("effect targets repeated or out of order (this, the parameters in signature order, global)")
    return problems


def fact_problems(facts, parameters, type_parameters, instance):
    """The facts of one precondition whose arity or argument names do not fit the member."""
    problems = []
    for name, arguments in facts:
        kind, fewest, most = FACTS[name]
        if not fewest <= len(arguments) <= most:
            problems.append(f"{name} takes {fewest} to {most} arguments, got {len(arguments)}")
        known = type_parameters if kind == "type" else parameters + (["this"] if kind == "value" and instance else [])
        unknown = [argument for argument in arguments if argument not in known]
        if unknown:
            what = ("type parameter of the member or its type" if kind == "type"
                    else "parameter of the member, nor this of an instance member" if kind == "value"
                    else "parameter of the member")
            problems.append(f"{name}({', '.join(arguments)}) names {', '.join(unknown)}, no {what}")
    return problems


def condition_problems(text, parameters, type_parameters, instance=False):
    """The problems of a precondition or hidden-unless condition: grammar, variable names, facts, HasValue."""
    try:
        parsed = Precondition(text)
    except ValueError as error:
        return [f"condition outside the grammar ({error}): {text}"]
    problems = []
    unknown = parsed.variables - set(parameters) - {"n", "HasValue"}
    if unknown:
        problems.append(f"condition names {', '.join(sorted(unknown))}, no parameter of the member")
    problems += fact_problems(parsed.facts, parameters, type_parameters, instance)
    if "HasValue" in parsed.variables and text.strip() != "HasValue":
        problems.append("HasValue stands alone in a precondition")
    return problems


def constant_member_ids(path=CONSTANT_MEMBERS):
    """The documentation-comment ids that Functional/ConstantMembers.cs evaluates at analysis time."""
    return re.findall(r'"([MP]:System\.[^"]+)"', path.read_text(encoding="utf-8")) if path.exists() else []


def check(rows, candidate_ids, members):
    """Return the problems, each naming the member."""
    problems = []
    ids = [columns[0] for _, columns in rows]
    if ids != sorted(ids):
        problems += [f"line {number}: {columns[0]}: rows are not sorted by id in ordinal order"
                     for (number, columns), previous in zip(rows[1:], ids) if columns[0] < previous]
    seen = set()
    for number, columns in rows:
        if columns[0] in seen:
            problems.append(f"line {number}: {columns[0]}: second row for the same id")
        seen.add(columns[0])

    # Which candidate each row belongs to, which parameter and type parameter names its precondition may use, and
    # whether a fact may name the receiver as this.
    names_of, param_types_of, type_names_of, instance_of, setters = {}, {}, {}, {}, set()
    for member_id in candidate_ids:
        member = members[member_id]
        names = [name for name, _ in member.parameters]
        param_types = dict(member.parameters)
        names_of[member_id] = names
        param_types_of[member_id] = param_types
        type_names_of[member_id] = member.type_parameters
        instance_of[member_id] = not member.static and ".#ctor" not in member_id and not member_id.startswith("F:")
        if member_id.startswith("P:") and member.detail in ("set", "init"):
            getter, setter = accessor_ids(member)
            names_of[getter] = names
            names_of[setter] = names + ["value"]
            setters.add(setter)
            param_types_of[getter] = param_types
            param_types_of[setter] = {**param_types, "value": member.returns}
            type_names_of[getter] = type_names_of[setter] = member.type_parameters
            instance_of[getter] = instance_of[setter] = not member.static
            accessors = [accessor for accessor in (getter, setter) if accessor in seen]
            if member_id in seen and accessors:
                problems.append(f"{member_id}: both its P: row and accessor rows ({', '.join(accessors)}); keep one form")
            elif len(accessors) == 1:
                problems.append(f"{member_id}: a row for {accessors[0]} but none for the other accessor")
            elif member_id not in seen and not accessors:
                problems.append(f"{member_id}: candidate without a row in the member table")
        elif member_id not in seen:
            problems.append(f"{member_id}: candidate without a row in the member table")

    for number, columns in rows:
        member_id = columns[0]
        where = f"line {number}: {member_id}"
        if member_id not in names_of:
            problems.append(f"{where}: row without a candidate (no Pure member of the pinned SDK has this id, or it lost every signal)")
            continue
        if len(columns) not in (4, 5) or len(columns) == 5 and not columns[4]:
            problems.append(f"{where}: {len(columns)} columns, the table has 4 (id, classes, precondition, instead) "
                            "and a fifth, hidden unless, on a hidden row that states one")
            continue
        _, classes, precondition, instead = columns[:4]
        unless = columns[4] if len(columns) == 5 else ""
        reason = class_problem(classes)
        if reason:
            problems.append(f"{where}: {reason}")
            continue
        # A setter's value is the assigned value, not storage the member writes.
        effect_names = names_of[member_id][:-1] if member_id in setters else names_of[member_id]
        problems += [f"{where}: {problem}" for problem in
                     effect_problems(effect_targets(classes), effect_names, instance_of[member_id])]
        reported = any(kind in classes for kind in REPORTED)
        if reported and not instead:
            problems.append(f"{where}: a reported row ({classes}) without an instead")
        if not reported and instead:
            problems.append(f"{where}: an instead on a row that nothing reports ({classes})")
        if '"""' in instead or '"""' in precondition or '"""' in unless:
            problems.append(f'{where}: """ ends the u8 literal the build writes')
        if unless:
            if not any(part.startswith("hidden(") for part in classes.split(",")):
                problems.append(f"{where}: a hidden-unless condition on a row without hidden")
            else:
                problems += [f"{where}: hidden unless: {problem}"
                             for problem in condition_problems(unless, names_of[member_id], type_names_of[member_id],
                                                               instance_of[member_id])]
        if precondition:
            if "partial" not in classes.split(","):
                problems.append(f"{where}: a precondition on a row without partial")
                continue
            pre_problems = condition_problems(precondition, names_of[member_id], type_names_of[member_id],
                                              instance_of[member_id])
            problems += [f"{where}: {problem}" for problem in pre_problems]
            if not pre_problems:
                for fact_name, arguments in Precondition(precondition).facts:
                    if fact_name == "comparer" and param_types_of[member_id].get(arguments[0]) == "System.Collections.IComparer":
                        problems.append(
                            f"{where}: precondition uses comparer({arguments[0]}) on non-generic System.Collections.IComparer "
                            "(comparer excludes only Comparer<T>.Default, not the fields Comparer.Default or Comparer.DefaultInvariant)")

    partial_rows = {columns[0] for _, columns in rows if len(columns) > 1 and "partial" in columns[1].split(",")}
    for member_id in constant_member_ids():
        if member_id not in partial_rows:
            problems.append(f"{CONSTANT_MEMBERS.name}: {member_id}: evaluated at analysis time, but no row with partial")
    return problems


def main():
    pack = candidates_script.reference_pack()
    members = candidates_script.pure_members(candidates_script.public_members(pack))
    found = candidates_script.candidates(members, candidates_script.documented_exceptions(pack),
                                         candidates_script.hand_rows())
    candidate_ids = sorted(member.id for member, _, _ in found)
    rows = read_table()
    problems = check(rows, candidate_ids, members)
    for problem in problems:
        print(problem)
    if problems:
        print(f"member table: {len(problems)} problem(s) in {TABLE.relative_to(ROOT)} against {len(candidate_ids)} "
              f"candidates of {pack}")
        return 1
    print(f"member table: {len(rows)} rows cover the {len(candidate_ids)} candidates of {pack}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
