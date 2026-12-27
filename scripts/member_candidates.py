"""Write the member candidates of the Pure types from the pinned SDK's reference pack.

The members come from the reference assemblies' metadata, with the documentation-comment ids that Roslyn's
ISymbol.GetDocumentationCommentId() gives their original definitions. The documented exceptions come from the
XML files next to the assemblies. A candidate is a public or protected method, constructor, property, indexer,
operator or field of a type that Purity.cs classes as Pure, with at least one signal:

1. the reference pack documents an exception other than ArgumentNullException and ObjectDisposedException;
2. its type has the Try sibling: a method X and a method TryX;
3. one of the hand lists that WD8102, WD8302 and WD8106 carried before the member table (commit 64efc5e) names
   it, see listed();
4. member_hand_candidates.tsv next to this script names it;
5. it mirrors a candidate of System.Linq.Enumerable, see mirrors(): the reference pack documents a mirror such as
   ImmutableArrayExtensions.ToDictionary without the exceptions of the Enumerable method it stands in for;
6. it belongs to a generic Pure type that exposes a static `IsSupported` property (or is a generic static method of a
   Pure type that takes or returns an uninstantiated generic form of it), excluding `IsSupported` itself and
   compiler-named C# 14 extension grouping types (`<G>$...`, whose static implementation methods carry stable ids),
   see runtime_supported(): such members throw NotSupportedException for unsupported type arguments without always
   documenting the exception in XML (e.g. System.Numerics.Vector<T> and System.Numerics.Vector).

The reference pack is the one the SDK pinned in global.json bundles, found through `dotnet --list-sdks`, so the
script runs wherever that SDK is installed. Each output row is: id, signals, documented exceptions. Rows are sorted
by id in ordinal order, so two runs over the same SDK write the same bytes. member_table.py compares the candidates
with the member table.
"""
import argparse
import json
import re
import struct
import subprocess
import sys
from pathlib import Path
from xml.etree import ElementTree


ROOT = Path(__file__).resolve().parents[1]
GLOBAL_JSON = ROOT / "global.json"
HAND = Path(__file__).resolve().parent / "member_hand_candidates.tsv"
IGNORED_EXCEPTIONS = {"System.ArgumentNullException", "System.ObjectDisposedException"}

# Purity.cs: namespace System except these type names.
SYSTEM_SHELL = {
    "Activator", "AppContext", "AppDomain", "Console", "Environment", "GC", "Random", "TimeProvider",
    "OperatingSystem", "WeakReference", "Progress", "IProgress", "IServiceProvider", "IObservable",
    "IObserver", "IAsyncResult", "AsyncCallback", "MarshalByRefObject"}
LINQ_PURE = {"Enumerable", "ImmutableArrayExtensions", "IGrouping", "ILookup", "Lookup", "IOrderedEnumerable"}
COMPILER_SERVICES_PURE = {"ITuple", "IUnion", "FormattableStringFactory", "DefaultInterpolatedStringHandler"}
# Step 2 of the member-table work order: these namespaces, with everything below them, are Shell.
SHELL_UNDER_TEXT = ("System.Text.Json", "System.Text.RegularExpressions")


def namespace_kind(namespace, shell_under_text=SHELL_UNDER_TEXT):
    """Mirror Purity.BuiltInNamespace for a namespace written with dots."""
    if namespace == "System":
        return "System"
    parts = namespace.split(".")
    if len(parts) < 2 or parts[0] != "System":
        return "Other"
    if parts[1] == "Text":
        shell = any(namespace == prefix or namespace.startswith(prefix + ".") for prefix in shell_under_text)
        return "Other" if shell else "Pure"
    if parts[1:3] == ["Threading", "Tasks"]:
        return "Tasks"
    if len(parts) == 2:
        return {"Collections": "Pure", "Numerics": "Pure", "Globalization": "Pure",
                "Buffers": "Buffers", "Linq": "Linq"}.get(parts[1], "Other")
    if len(parts) == 3:
        pair = (parts[1], parts[2])
        if pair == ("Collections", "Generic"):
            return "GenericCollections"
        if pair in {("Collections", "ObjectModel"), ("Collections", "Immutable"), ("Collections", "Frozen"),
                    ("Buffers", "Binary"), ("Buffers", "Text"), ("Diagnostics", "CodeAnalysis")}:
            return "Pure"
        if pair == ("Runtime", "CompilerServices"):
            return "CompilerServices"
    return "Other"


def purity(namespace, outer, inner, shell_under_text=SHELL_UNDER_TEXT):
    """Mirror Purity.ClassifyNamed. `outer` is the outermost containing type, `inner` the type itself; both
    without generic arity, as Roslyn's ISymbol.Name gives them."""
    kind = namespace_kind(namespace, shell_under_text)
    if kind == "Tasks":
        return "Async"
    if kind == "System" and outer == "IAsyncDisposable":
        return "Async"
    if kind == "GenericCollections" and outer in ("IAsyncEnumerable", "IAsyncEnumerator"):
        return "Async"
    if kind == "Linq" and outer == "AsyncEnumerable":
        return "Async"
    if kind == "CompilerServices" and ("Await" in inner or "Async" in inner):
        return "Async"
    if kind in ("Pure", "GenericCollections"):
        return "Pure"
    if kind == "System" and outer not in SYSTEM_SHELL:
        return "Pure"
    if kind == "Linq" and outer in LINQ_PURE:
        return "Pure"
    if kind == "CompilerServices" and outer in COMPILER_SERVICES_PURE:
        return "Pure"
    if kind == "Buffers" and outer == "SearchValues":
        return "Pure"
    return "Shell"


def without_arity(name):
    return name.split("`", 1)[0]


def reference_pack():
    """The reference pack of Microsoft.NETCore.App that the SDK pinned in global.json bundles."""
    version = json.loads(GLOBAL_JSON.read_text(encoding="utf-8"))["sdk"]["version"]
    listing = subprocess.check_output(["dotnet", "--list-sdks"], cwd=ROOT, text=True)
    sdks = dict(re.findall(r"^(\S+) \[(.+)\]$", listing, re.M))
    if version not in sdks:
        raise SystemExit(f"SDK {version} from global.json is not installed; dotnet --list-sdks:\n{listing}")
    sdk = Path(sdks[version]) / version
    props = ElementTree.parse(sdk / "Microsoft.NETCoreSdk.BundledVersions.props").getroot()
    pack_version = props.findtext(".//BundledNETCoreAppPackageVersion")
    framework = "net" + props.findtext(".//NETCoreAppMaximumVersion")
    pack = sdk.parent.parent / "packs" / "Microsoft.NETCore.App.Ref" / pack_version / "ref" / framework
    if not list(pack.glob("*.dll")):
        raise SystemExit(f"No reference assemblies under {pack}")
    return pack


# ECMA-335 II.24 and II.22: the metadata tables, enough to name every member.
CODED = {
    "TypeDefOrRef": (2, (0x02, 0x01, 0x1B)),
    "HasConstant": (2, (0x04, 0x08, 0x17)),
    "HasCustomAttribute": (5, (0x06, 0x04, 0x01, 0x02, 0x08, 0x09, 0x0A, 0x00, 0x0E, 0x17, 0x14, 0x11, 0x1A,
                               0x1B, 0x20, 0x23, 0x26, 0x27, 0x28, 0x2A, 0x2C, 0x2B)),
    "HasFieldMarshal": (1, (0x04, 0x08)),
    "HasDeclSecurity": (2, (0x02, 0x06, 0x20)),
    "MemberRefParent": (3, (0x02, 0x01, 0x1A, 0x06, 0x1B)),
    "HasSemantics": (1, (0x14, 0x17)),
    "MethodDefOrRef": (1, (0x06, 0x0A)),
    "MemberForwarded": (1, (0x04, 0x06)),
    "Implementation": (2, (0x26, 0x23, 0x27)),
    "CustomAttributeType": (3, (0x06, 0x0A)),
    "ResolutionScope": (2, (0x00, 0x1A, 0x23, 0x01)),
    "TypeOrMethodDef": (1, (0x02, 0x06)),
}
SCHEMA = {
    0x00: "2 s g g g", 0x01: "ResolutionScope s s", 0x02: "4 s s TypeDefOrRef t04 t06", 0x03: "t04",
    0x04: "2 s b", 0x05: "t06", 0x06: "4 2 2 s b t08", 0x07: "t08", 0x08: "2 2 s", 0x09: "t02 TypeDefOrRef",
    0x0A: "MemberRefParent s b", 0x0B: "2 HasConstant b", 0x0C: "HasCustomAttribute CustomAttributeType b",
    0x0D: "HasFieldMarshal b", 0x0E: "2 HasDeclSecurity b", 0x0F: "2 4 t02", 0x10: "4 t04", 0x11: "b",
    0x12: "t02 t14", 0x13: "t14", 0x14: "2 s TypeDefOrRef", 0x15: "t02 t17", 0x16: "t17", 0x17: "2 s b",
    0x18: "2 t06 HasSemantics", 0x19: "t02 MethodDefOrRef MethodDefOrRef", 0x1A: "s", 0x1B: "b",
    0x1C: "2 MemberForwarded s t1A", 0x1D: "4 t04", 0x1E: "4 4", 0x1F: "4", 0x20: "4 2 2 2 2 4 b s s",
    0x21: "4", 0x22: "4 4 4", 0x23: "2 2 2 2 4 b s s b", 0x24: "4 t23", 0x25: "4 4 4 t23", 0x26: "4 s b",
    0x27: "4 4 s s Implementation", 0x28: "4 4 s Implementation", 0x29: "t02 t02", 0x2A: "2 2 TypeOrMethodDef s",
    0x2B: "MethodDefOrRef b", 0x2C: "t2A TypeDefOrRef",
}
PRIMITIVES = {
    0x01: "System.Void", 0x02: "System.Boolean", 0x03: "System.Char", 0x04: "System.SByte", 0x05: "System.Byte",
    0x06: "System.Int16", 0x07: "System.UInt16", 0x08: "System.Int32", 0x09: "System.UInt32", 0x0A: "System.Int64",
    0x0B: "System.UInt64", 0x0C: "System.Single", 0x0D: "System.Double", 0x0E: "System.String",
    0x16: "System.TypedReference", 0x18: "System.IntPtr", 0x19: "System.UIntPtr", 0x1C: "System.Object",
}
# Roslyn writes a function-pointer parameter as an empty string: Initialize(,,,System.Object).
FUNCTION_POINTER = ""
CONVERSIONS = {"op_Implicit", "op_Explicit", "op_CheckedExplicit", "op_CheckedImplicit"}
VISIBLE_MEMBER = {4, 5, 6}  # family, family or assembly, public
VISIBLE_NESTED = {2, 4, 7}  # nested public, nested family, nested family or assembly


class Module:
    """One reference assembly's metadata tables and heaps."""

    def __init__(self, path):
        data = self.data = path.read_bytes()
        pe = struct.unpack_from("<I", data, 0x3C)[0]
        sections, optional_size = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
        optional = pe + 24
        directories = optional + (96 if struct.unpack_from("<H", data, optional)[0] == 0x10B else 112)
        table = optional + optional_size
        self.sections = [struct.unpack_from("<IIII", data, table + 40 * index + 8) for index in range(sections)]
        cli = self.offset(struct.unpack_from("<I", data, directories + 14 * 8)[0])
        root = self.offset(struct.unpack_from("<I", data, cli + 8)[0])
        position = root + 16 + struct.unpack_from("<I", data, root + 12)[0]
        streams = {}
        count = struct.unpack_from("<H", data, position + 2)[0]
        position += 4
        for _ in range(count):
            start, size = struct.unpack_from("<II", data, position)
            end = data.index(b"\0", position + 8)
            streams[data[position + 8:end].decode("ascii")] = root + start
            position = (end + 4) & ~3
        self.strings, self.blobs = streams["#Strings"], streams["#Blob"]
        self.read_tables(streams["#~"])

    def offset(self, rva):
        for virtual_size, address, raw_size, raw in self.sections:
            if address <= rva < address + max(virtual_size, raw_size):
                return rva - address + raw
        raise ValueError(f"RVA {rva:#x} is in no section")

    def read_tables(self, start):
        data = self.data
        heaps = data[start + 6]
        valid = struct.unpack_from("<Q", data, start + 8)[0]
        position = start + 24
        rows = [0] * 64
        for number in range(64):
            if valid >> number & 1:
                rows[number] = struct.unpack_from("<I", data, position)[0]
                position += 4
        if heaps & 0x40:
            position += 4
        sizes = {"s": 4 if heaps & 1 else 2, "g": 4 if heaps & 2 else 2, "b": 4 if heaps & 4 else 2,
                 "2": 2, "4": 4}
        for name, (bits, tables) in CODED.items():
            sizes[name] = 2 if max(rows[number] for number in tables) < 1 << (16 - bits) else 4
        self.rows = {}
        for number in range(0x2D):
            columns = SCHEMA[number].split()
            widths = [sizes[column] if column in sizes else (4 if rows[int(column[1:], 16)] > 0xFFFF else 2)
                      for column in columns]
            formats = "<" + "".join({2: "H", 4: "I"}[width] for width in widths)
            width = sum(widths)
            self.rows[number] = [struct.unpack_from(formats, data, position + width * index)
                                 for index in range(rows[number])]
            position += width * rows[number]

    def string(self, index):
        start = self.strings + index
        return self.data[start:self.data.index(b"\0", start)].decode("utf-8")

    def blob(self, index):
        position = self.blobs + index
        length, position = compressed(self.data, position)
        return self.data[position:position + length]


def compressed(data, position):
    first = data[position]
    if first & 0x80 == 0:
        return first, position + 1
    if first & 0xC0 == 0x80:
        return (first & 0x3F) << 8 | data[position + 1], position + 2
    return (first & 0x1F) << 24 | data[position + 1] << 16 | data[position + 2] << 8 | data[position + 3], position + 4


class Names:
    """Documentation-comment names of the types one module defines or references."""

    def __init__(self, module):
        self.module = module
        self.enclosing = {nested: enclosing for nested, enclosing in module.rows[0x29]}

    def levels(self, table, row):
        """[namespace, name with arity of each level from the outermost], for a TypeDef or TypeRef row (1-based)."""
        module = self.module
        if table == 0x02:
            _, name, namespace, *_ = module.rows[0x02][row - 1]
            if row in self.enclosing:
                return self.levels(0x02, self.enclosing[row]) + [module.string(name)]
            return [module.string(namespace), module.string(name)]
        if table == 0x01:
            scope, name, namespace = module.rows[0x01][row - 1]
            if scope & 3 == 3:
                return self.levels(0x01, scope >> 2) + [module.string(name)]
            return [module.string(namespace), module.string(name)]
        raise ValueError(f"No type name for table {table:#x}")

    @staticmethod
    def join(levels):
        namespace, names = levels[0], levels[1:]
        return ".".join(([namespace] if namespace else []) + names)

    def encoded(self, value):
        table = (0x02, 0x01, 0x1B)[value & 3]
        return table, value >> 2


class Signature:
    """Reads a signature blob and writes its types the way Roslyn's documentation ids do."""

    def __init__(self, names, blob):
        self.names, self.blob, self.position = names, blob, 0

    def byte(self):
        value = self.blob[self.position]
        self.position += 1
        return value

    def number(self):
        value, self.position = compressed(self.blob, self.position)
        return value

    def modifiers(self):
        """Skip custom modifiers; documentation ids leave them out. Return whether one names IsExternalInit."""
        init = False
        while self.blob[self.position] in (0x1F, 0x20):
            self.position += 1
            table, row = self.names.encoded(self.number())
            if table != 0x1B and self.names.levels(table, row)[-1] == "IsExternalInit":
                init = True
        return init

    def type(self):
        self.modifiers()
        element = self.byte()
        if element in PRIMITIVES:
            return PRIMITIVES[element]
        if element == 0x0F:
            return self.type() + "*"
        if element == 0x10:
            return self.type() + "@"
        if element in (0x11, 0x12):
            table, row = self.names.encoded(self.number())
            return self.named(table, row, [])
        if element == 0x13:
            return f"`{self.number()}"
        if element == 0x1E:
            return f"``{self.number()}"
        if element == 0x1D:
            return self.type() + "[]"
        if element == 0x14:
            inner = self.type()
            rank = self.number()
            sizes = [self.number() for _ in range(self.number())]
            bounds = [self.number() for _ in range(self.number())]
            dims = []
            for dimension in range(rank):
                low = str(bounds[dimension]) if dimension < len(bounds) else "0"
                size = str(sizes[dimension]) if dimension < len(sizes) else ""
                dims.append(f"{low}:{size}")
            return inner + "[" + ",".join(dims) + "]"
        if element == 0x15:
            self.byte()
            table, row = self.names.encoded(self.number())
            arguments = [self.type() for _ in range(self.number())]
            return self.named(table, row, arguments)
        if element == 0x1B:
            self.method()
            return FUNCTION_POINTER
        raise ValueError(f"Unsupported element type {element:#x}")

    def named(self, table, row, arguments):
        if table == 0x1B:
            return Signature(self.names, self.names.module.blob(self.names.module.rows[0x1B][row - 1][0])).type()
        levels = self.names.levels(table, row)
        parts = [levels[0]] if levels[0] else []
        for name in levels[1:]:
            arity = int(name.split("`", 1)[1]) if "`" in name else 0
            mine, arguments = arguments[:arity], arguments[arity:]
            parts.append(without_arity(name) + ("{" + ",".join(mine) + "}" if mine else ""))
        return ".".join(parts)

    def method(self):
        """Return (return type, parameter types) of a method or property signature."""
        convention = self.byte()
        if convention & 0x10:
            self.number()
        count = self.number()
        init = self.modifiers()
        returns = self.type()
        return returns, [self.type() for _ in range(count)], init


class Member:
    __slots__ = ("id", "namespace", "outer", "inner", "static", "detail", "returns", "parameters", "assembly",
                 "type_parameters")

    def __init__(self, **values):
        for name, value in values.items():
            setattr(self, name, value)


def module_members(path):
    """Yield every public or protected member of every visible type that one assembly defines."""
    module = Module(path)
    names = Names(module)
    types, methods, fields, params = module.rows[0x02], module.rows[0x06], module.rows[0x04], module.rows[0x08]
    property_owner, accessors = {}, {}
    property_map = module.rows[0x15]
    properties = module.rows[0x17]
    for index, (parent, first) in enumerate(property_map):
        last = property_map[index + 1][1] if index + 1 < len(property_map) else len(properties) + 1
        for row in range(first, last):
            property_owner[row] = parent
    semantics = {}
    for flags, method, association in module.rows[0x18]:
        semantics[method] = (flags, association)
        if association & 1:
            accessors.setdefault(association >> 1, []).append((flags, method))
    visible_types = {}
    for row in range(1, len(types) + 1):
        flags = types[row - 1][0]
        visibility = flags & 7
        if row in names.enclosing:
            parent = names.enclosing[row]
            visible = visibility in VISIBLE_NESTED and visible_types.get(parent, None) is not None
            if parent > row:  # enclosing types precede their nested types in valid metadata
                raise ValueError(f"{path.name}: nested type {row} before its enclosing type {parent}")
        else:
            visible = visibility == 1
        visible_types[row] = names.levels(0x02, row) if visible else None
    assembly = path.stem
    # GenericParam (0x2A): number, flags, owner (TypeOrMethodDef: tag 0 TypeDef, 1 MethodDef), name. A nested type
    # repeats the type parameters of the types around it, so its own rows name every type parameter in scope.
    generic_names = {}
    for number, _, owner, name in sorted(module.rows[0x2A], key=lambda row: (row[2], row[0])):
        generic_names.setdefault((owner & 1, owner >> 1), []).append(module.string(name))

    def parameter_names(method_row):
        first = methods[method_row - 1][5]
        last = methods[method_row][5] if method_row < len(methods) else len(params) + 1
        return {sequence: module.string(name) for _, sequence, name in params[first - 1:last - 1] if sequence}

    for row, levels in visible_types.items():
        if levels is None:
            continue
        namespace, outer, inner = levels[0], without_arity(levels[1]), without_arity(levels[-1])
        owner = Names.join(levels)
        type_parameters = generic_names.get((0, row), [])
        base = dict(namespace=namespace, outer=outer, inner=inner, assembly=assembly)
        first_field, first_method = types[row - 1][4], types[row - 1][5]
        last_field = types[row][4] if row < len(types) else len(fields) + 1
        last_method = types[row][5] if row < len(types) else len(methods) + 1
        for field in range(first_field, last_field):
            flags, name, signature = fields[field - 1]
            if flags & 7 not in VISIBLE_MEMBER or flags & 0x400:  # Roslyn hides runtime special names (value__)
                continue
            blob = Signature(names, module.blob(signature))
            blob.byte()
            detail = "const" if flags & 0x40 else "readonly" if flags & 0x20 else "mutable"
            yield Member(id=f"F:{owner}.{module.string(name)}", static=bool(flags & 0x10), detail=detail,
                         returns=blob.type(), parameters=[], type_parameters=type_parameters, **base)
        for method in range(first_method, last_method):
            _, _, flags, name, signature = methods[method - 1][:5]
            if flags & 7 not in VISIBLE_MEMBER or method in semantics:
                continue
            name = module.string(name)
            if name.startswith("<"):  # the marker method <Extension>$ of a C# 14 extension block
                continue
            blob = Signature(names, module.blob(signature))
            convention = blob.blob[0]
            generic = 0
            if convention & 0x10:
                blob.position = 1
                generic = blob.number()
                blob.position = 0
            returns, types_, _ = blob.method()
            text = name.replace(".", "#")
            if generic:
                text += f"``{generic}"
            if types_:
                text += "(" + ",".join(types_) + ")"
            if name in CONVERSIONS and flags & 0x800:
                text += "~" + returns
            names_by_sequence = parameter_names(method)
            yield Member(id=f"M:{owner}.{text}", static=bool(flags & 0x10), detail="method", returns=returns,
                         parameters=[(names_by_sequence.get(index + 1, f"arg{index}"), types_[index])
                                     for index in range(len(types_))],
                         type_parameters=generic_names.get((1, method), []) + type_parameters, **base)
        for prop, (_, name, signature) in enumerate(properties, start=1):
            if property_owner.get(prop) != row:
                continue
            visible = [(flags, method) for flags, method in accessors.get(prop, ())
                       if methods[method - 1][2] & 7 in VISIBLE_MEMBER and flags & 3]
            if not visible:
                continue
            returns, types_, _ = Signature(names, module.blob(signature)).method()
            text = module.string(name) + ("(" + ",".join(types_) + ")" if types_ else "")
            setter = [method for flags, method in visible if flags & 1]
            detail = "get"
            if setter:
                setter_signature = Signature(names, module.blob(methods[setter[0] - 1][4]))
                detail = "init" if setter_signature.method()[2] else "set"
            static = bool(methods[visible[0][1] - 1][2] & 0x10)
            getter = [method for flags, method in visible if flags & 2]
            names_by_sequence = parameter_names(getter[0]) if getter else {}
            yield Member(id=f"P:{owner}.{text}", static=static, detail=detail, returns=returns,
                         parameters=[(names_by_sequence.get(index + 1, f"arg{index}"), types_[index])
                                     for index in range(len(types_))], type_parameters=type_parameters, **base)


def public_members(pack):
    members = {}
    for path in sorted(pack.glob("*.dll"), key=lambda item: item.name):
        for member in module_members(path):
            members.setdefault(member.id, member)
    return members


def documented_exceptions(pack):
    """Map each documented id to the set of exception types its XML documentation names."""
    exceptions = {}
    for path in sorted(pack.glob("*.xml"), key=lambda item: item.name):
        for member in ElementTree.parse(path).getroot().iter("member"):
            found = exceptions.setdefault(member.get("name"), set())
            for exception in member.iter("exception"):
                cref = exception.get("cref", "")
                found.add(cref[2:] if cref[1:2] == ":" else cref)
    return exceptions


# Signal 3: the members that the analyzers' hand lists named, unchanged from commit fc13492 to 64efc5e.
AMBIENT = {
    ("System", "DateTime"): {"Now", "UtcNow", "Today", "ToLocalTime", "ToUniversalTime"},
    ("System", "DateTimeOffset"): {"Now", "UtcNow", "ToLocalTime", "LocalDateTime"},
    ("System", "TimeZoneInfo"): {"Local", "FindSystemTimeZoneById", "TryFindSystemTimeZoneById", "GetSystemTimeZones"},
    ("System", "Guid"): {"NewGuid", "CreateVersion7"},
    ("System", "StringComparer"): {"CurrentCulture", "CurrentCultureIgnoreCase"},
    ("System", "StringComparison"): {"CurrentCulture", "CurrentCultureIgnoreCase"},
    ("System.Globalization", "CultureInfo"): {"CurrentCulture", "CurrentUICulture", "DefaultThreadCurrentCulture",
                                              "DefaultThreadCurrentUICulture", "InstalledUICulture"},
    ("System.Globalization", "RegionInfo"): {"CurrentRegion"},
    ("System.Globalization", "NumberFormatInfo"): {"CurrentInfo"},
    ("System.Globalization", "DateTimeFormatInfo"): {"CurrentInfo"},
}
CONVERT_TOTAL_NAMES = {"ToString", "ToBase64String", "ToBase64CharArray", "ToHexString", "ToHexStringLower"}
LINQ_PARTIAL = {"First", "Last", "Single", "ElementAt", "Aggregate", "Min", "Max", "Average", "MinBy", "MaxBy"}
CULTURE_COMPARISONS = {"Compare", "CompareTo", "StartsWith", "EndsWith", "IndexOf", "LastIndexOf"}
ORDERING = {"OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Order", "OrderDescending",
            "Min", "Max", "MinBy", "MaxBy"}
FORMAT_PROVIDERS = {"System.StringComparison", "System.Globalization.CultureInfo", "System.IFormatProvider"}


def member_name(member):
    body = member.id[2:].split("(", 1)[0].split("~", 1)[0]
    return without_arity(body.rsplit(".", 1)[1])


def listed(member):
    """Return the former hand lists that name this member (signal 3)."""
    lists = []
    kind, name, namespace = member.id[0], member_name(member), member.namespace
    single = member.outer == member.inner
    types = [parameter for _, parameter in member.parameters]
    # WD8102: ambient members, hash codes.
    if single and name in AMBIENT.get((namespace, member.inner), ()):
        lists.append("WD8102")
    elif kind == "M" and name == "GetHashCode" or (namespace, member.inner) == ("System", "HashCode") and single:
        lists.append("WD8102")
    # WD8302: Parse, Convert, LINQ operators, Dequeue/Peek/Pop.
    if kind == "M" and member.static and name in ("Parse", "ParseExact"):
        lists.append("WD8302")
    elif kind == "M" and single and (namespace, member.inner) == ("System", "Convert") and (
            name == "ChangeType" or name.startswith("From") or name.startswith("To") and name not in CONVERT_TOTAL_NAMES):
        lists.append("WD8302")
    elif kind == "M" and single and namespace == "System.Linq" \
            and member.inner in ("Enumerable", "ImmutableArrayExtensions") and name in LINQ_PARTIAL:
        lists.append("WD8302")
    elif kind == "M" and name in ("Dequeue", "Peek", "Pop") and (
            namespace == "System.Collections" or namespace.startswith("System.Collections.")):
        lists.append("WD8302")
    # WD8106: culture-sensitive string comparison, ordering and sorting, by name.
    if kind == "M" and single and (namespace, member.inner) == ("System", "String") and name in CULTURE_COMPARISONS \
            and "System.String" in types and not FORMAT_PROVIDERS.intersection(types):
        lists.append("WD8106")
    elif kind == "M" and single and name in ORDERING and (namespace, member.inner) in (
            ("System.Linq", "Enumerable"), ("System.Linq", "ImmutableArrayExtensions"), ("System", "MemoryExtensions")):
        lists.append("WD8106")
    elif kind == "M" and name in ("Sort", "BinarySearch") and (namespace, member.outer) in (
            ("System", "Array"), ("System", "MemoryExtensions"), ("System.Collections.Generic", "List"),
            ("System.Collections.Immutable", "ImmutableList"), ("System.Collections.Immutable", "ImmutableArray")):
        lists.append("WD8106")
    return lists


def hand_rows():
    rows = {}
    if HAND.exists():
        for line in HAND.read_text(encoding="utf-8").splitlines():
            if line and not line.startswith("#"):
                member_id, _, reason = line.partition("\t")
                rows[member_id] = reason
    return rows


def pure_members(members, shell_under_text=SHELL_UNDER_TEXT):
    pure = {member_id: member for member_id, member in members.items()
            if purity(member.namespace, member.outer, member.inner, shell_under_text) == "Pure"}
    return pure


def canonical(types):
    """The parameter types with each method type parameter renamed by its first appearance, so that
    ToDictionary<TKey, T>(ImmutableArray<T>, Func<T, TKey>) and ToDictionary<TSource, TKey>(IEnumerable<TSource>,
    Func<TSource, TKey>) read alike."""
    order = {}

    def rename(match):
        return order.setdefault(match.group(0), f"T{len(order)}")

    return tuple(re.sub(r"``\d+", rename, text) for text in types)


def mirrors(members, signalled):
    """Signal 5: map the id of each mirror to the Enumerable member it mirrors. A mirror is a static method of a Pure
    type other than Enumerable with the name of an Enumerable method whose first parameter is IEnumerable<T>, a first
    parameter of its own that is generic over that T (ImmutableArray<T>, ImmutableArray<T>.Builder,
    ReadOnlySpan<T>), and the same other parameters, type parameters compared by their order of appearance. The
    mirror counts when the Enumerable method has one of the signals 1 to 4 (`signalled`)."""
    enumerable = {}
    for member_id, member in members.items():
        if member_id[0] == "M" and (member.namespace, member.inner) == ("System.Linq", "Enumerable") and member.parameters:
            types = canonical([kind for _, kind in member.parameters])
            if types[0] == "System.Collections.Generic.IEnumerable{T0}":
                enumerable.setdefault((member_name(member), types[1:]), []).append(member_id)
    found = {}
    for member_id, member in members.items():
        if member_id[0] != "M" or not member.static or not member.parameters \
                or (member.namespace, member.inner) == ("System.Linq", "Enumerable"):
            continue
        types = canonical([kind for _, kind in member.parameters])
        if "{T0}" not in types[0]:
            continue
        for mirrored in enumerable.get((member_name(member), types[1:]), ()):
            if mirrored in signalled:
                found.setdefault(member_id, mirrored)
    return found


def runtime_supported(members):
    """Signal 6: public members of a generic Pure type that declares a static `IsSupported` property (such as
    System.Numerics.Vector<T>), and generic static methods of Pure types whose signature takes or returns an
    uninstantiated generic instantiation of it (`Vector{``0}`), excluding `IsSupported` itself and compiler-named
    C# 14 extension grouping members (`<G>$...`, covered by their static implementation accessors `M:...get_X``1`)."""
    gated = set()
    for member_id, member in members.items():
        if member_id.startswith("P:") and member.static and member_name(member) == "IsSupported":
            owner = member_id[2:].rsplit(".", 1)[0]
            if "`" in owner:
                gated.add(owner)
    if not gated:
        return set()
    generic_refs = tuple(f"{without_arity(owner)}{{" for owner in sorted(gated))
    found = set()
    for member_id, member in members.items():
        if ".<G>$" in member_id:
            continue
        owner = member_id[2:].split("(", 1)[0].split("~", 1)[0].rsplit(".", 1)[0]
        if owner in gated:
            if not (member_id.startswith("P:") and member.static and member_name(member) == "IsSupported"):
                found.add(member_id)
            continue
        if member_id[0] == "M" and member.static and "``" in member_id.split("(", 1)[0]:
            signature = [member.returns] + [kind for _, kind in member.parameters]
            if any(ref in text and "``" in text for text in signature for ref in generic_refs):
                found.add(member_id)
    return found


def candidates(members, exceptions, hand):
    """Yield (member, signals, documented exceptions) for every candidate."""
    methods_by_type = {}
    for member in members.values():
        if member.id[0] == "M" and ".#ctor" not in member.id:
            owner = member.id[2:].split("(", 1)[0].rsplit(".", 1)[0]
            methods_by_type.setdefault(owner, set()).add(member_name(member))
    missing = sorted(set(hand) - set(members))
    if missing:
        raise SystemExit("Hand candidates that are no public member of a Pure type:\n" + "\n".join(missing))
    found = {}
    for member in members.values():
        signals = []
        documented = sorted(exceptions.get(member.id, set()) - IGNORED_EXCEPTIONS)
        if documented:
            signals.append("1")
        owner = member.id[2:].split("(", 1)[0].rsplit(".", 1)[0]
        if member.id[0] == "M" and "Try" + member_name(member) in methods_by_type.get(owner, ()):
            signals.append("2")
        if listed(member):
            signals.append("3")
        if member.id in hand:
            signals.append("4")
        found[member.id] = (member, signals, documented)
    mirrored = mirrors(members, {member_id for member_id, (_, signals, _) in found.items() if signals})
    gated = runtime_supported(members)
    for member_id, (member, signals, documented) in found.items():
        if member_id in mirrored:
            signals.append("5")
        if member_id in gated:
            signals.append("6")
        if signals:
            yield member, signals, documented


def render(rows):
    lines = ["# id\tsignals\tdocumented exceptions"]
    for member, signals, documented in sorted(rows, key=lambda row: row[0].id):
        lines.append(f"{member.id}\t{','.join(signals)}\t{','.join(documented)}")
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--output", type=Path, help="write the candidates here instead of stdout")
    args = parser.parse_args()
    pack = reference_pack()
    rows = candidates(pure_members(public_members(pack)), documented_exceptions(pack), hand_rows())
    text = render(rows)
    if args.output:
        args.output.write_text(text, encoding="utf-8", newline="\n")
    else:
        sys.stdout.write(text)


if __name__ == "__main__":
    main()
