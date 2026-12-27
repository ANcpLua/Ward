using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Ward.Functional;
using Basic.Reference.Assemblies;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Ward.Functional.Tests.Shared;

/// <summary>One numeric-precondition entry read from <c>Shared/MemberTable.tsv</c>.</summary>
internal sealed record NumericTableEntry(
    string Id,
    string RuleId,
    string ConditionText,
    Precondition Condition,
    bool IsHiddenUnless);

/// <summary>One generated (inside, outside) boundary test case derived from a TSV row.</summary>
internal sealed record GeneratedBoundaryCase(
    int Index,
    NumericTableEntry Entry,
    BoundaryPair Pair,
    string InsideMethodName,
    string OutsideMethodName,
    bool AnalyzerSkipped);

/// <summary>Full generation output for every numeric row of <c>MemberTable.tsv</c>.</summary>
internal sealed record BoundaryGenerationResult(
    IReadOnlyList<NumericTableEntry> AllNumericEntries,
    IReadOnlyList<GeneratedBoundaryCase> Cases,
    IReadOnlyList<(NumericTableEntry Entry, string Reason)> UnresolvedOrSkippedEntries,
    string AnalyzerSource,
    string RuntimeSource);

/// <summary>
///     Reads <c>Shared/MemberTable.tsv</c>, resolves every row with a numeric comparison against
///     <see cref="Net110.References.All" />, derives tight (just-inside, just-outside) pairs via
///     <see cref="MemberTableBoundarySolver" />, and emits C# 15 source for both analyzer and runtime verification.
/// </summary>
internal static class MemberTableBoundaryGenerator
{
    // 4 rows whose partial,hidden(platform) bounds (-2^31..2^31-1 / <= 2^32-1) only overflow on 32-bit processes.
    internal static readonly ImmutableHashSet<string> RuntimeSkippedOn64Bit = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "M:System.IntPtr.#ctor(System.Int64)",
        "M:System.IntPtr.op_Explicit(System.Int64)~System.IntPtr",
        "M:System.UIntPtr.#ctor(System.UInt64)",
        "M:System.UIntPtr.op_Explicit(System.UInt64)~System.UIntPtr");

    // 15 rows for C# predefined numeric conversions where Roslyn emits OperatorMethod == null
    // (docs/BOUNDARIES.md; pinned in Wd8302Tests.WD8302_PredefinedDecimalConversion_NoReport).
    internal static readonly ImmutableHashSet<string> AnalyzerPredefinedConversions = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "M:System.Decimal.op_Explicit(System.Decimal)~System.Byte",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.Char",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.Int16",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.Int32",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.Int64",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.SByte",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.UInt16",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.UInt32",
        "M:System.Decimal.op_Explicit(System.Decimal)~System.UInt64",
        "M:System.Decimal.op_Explicit(System.Double)~System.Decimal",
        "M:System.Decimal.op_Explicit(System.Single)~System.Decimal",
        "M:System.IntPtr.op_Explicit(System.Int64)~System.IntPtr",
        "M:System.IntPtr.op_Explicit(System.IntPtr)~System.Int32",
        "M:System.UIntPtr.op_Explicit(System.UInt64)~System.UIntPtr",
        "M:System.UIntPtr.op_Explicit(System.UIntPtr)~System.UInt32");

    // 17 rows outside PartialUseGuards' documented guard fragment (docs/rules/WD8302.md):
    // - 3 BigInteger conversions whose bounds exceed Linear's +/-2^40 limit,
    // - 8 non-primitive floating/decimal structs (Half, BFloat16, Decimal32/64/128) with no C# compile-time constants,
    // - 6 generic static abstract interface methods (IBinaryInteger<T>, INumber<T>) over an unconstrained TSelf operator.
    // Every row here is still verified outside-reported by WD8302 AND verified both ways at runtime on SDK 11.0.100.
    internal static readonly ImmutableHashSet<string> AnalyzerInsideOutsideFragment = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "M:System.Half.Clamp(System.Half,System.Half,System.Half)",
        "M:System.Numerics.BFloat16.Clamp(System.Numerics.BFloat16,System.Numerics.BFloat16,System.Numerics.BFloat16)",
        "M:System.Numerics.BigInteger.op_Explicit(System.Numerics.BigInteger)~System.Decimal",
        "M:System.Numerics.BigInteger.op_Explicit(System.Numerics.BigInteger)~System.Int64",
        "M:System.Numerics.BigInteger.op_Explicit(System.Numerics.BigInteger)~System.UInt64",
        "M:System.Numerics.Decimal128.Clamp(System.Numerics.Decimal128,System.Numerics.Decimal128,System.Numerics.Decimal128)",
        "M:System.Numerics.Decimal128.op_Explicit(System.Numerics.Decimal128)~System.Decimal",
        "M:System.Numerics.Decimal32.Clamp(System.Numerics.Decimal32,System.Numerics.Decimal32,System.Numerics.Decimal32)",
        "M:System.Numerics.Decimal32.op_Explicit(System.Numerics.Decimal32)~System.Decimal",
        "M:System.Numerics.Decimal64.Clamp(System.Numerics.Decimal64,System.Numerics.Decimal64,System.Numerics.Decimal64)",
        "M:System.Numerics.Decimal64.op_Explicit(System.Numerics.Decimal64)~System.Decimal",
        "M:System.Numerics.IBinaryInteger`1.DivRem(`0,`0)",
        "M:System.Numerics.IBinaryInteger`1.DivRem(`0,`0,System.Numerics.DivisionRounding)",
        "M:System.Numerics.IBinaryInteger`1.Divide(`0,`0,System.Numerics.DivisionRounding)",
        "M:System.Numerics.IBinaryInteger`1.Remainder(`0,`0,System.Numerics.DivisionRounding)",
        "M:System.Numerics.INumber`1.Clamp(`0,`0,`0)",
        "M:System.Numerics.INumber`1.ClampNative(`0,`0,`0)");

    private static readonly SymbolDisplayFormat FullTypeFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    private static readonly SymbolDisplayFormat PlainTypeFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private static readonly Lazy<BoundaryGenerationResult> Cached = new(GenerateCore);

    public static BoundaryGenerationResult Result => Cached.Value;

    public static IReadOnlyList<NumericTableEntry> ReadNumericEntries()
    {
        using var stream = typeof(MemberTableBoundaryGenerator).Assembly.GetManifestResourceStream("MemberTable.tsv")
                           ?? throw new InvalidOperationException("Embedded resource 'MemberTable.tsv' not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var entries = new List<NumericTableEntry>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            var cols = line.TrimEnd('\r').Split('\t');
            var id = cols[0].Trim();
            var preText = cols.Length > 2 ? cols[2].Trim() : "";
            var unlessText = cols.Length > 4 ? cols[4].Trim() : "";

            if (preText.Length > 0 && Precondition.Parse(preText) is { } pre && MemberTableBoundarySolver.HasComparison(pre))
                entries.Add(new NumericTableEntry(id, "WD8302", preText, pre, false));

            if (unlessText.Length > 0 && Precondition.Parse(unlessText) is { } unless && MemberTableBoundarySolver.HasComparison(unless))
                entries.Add(new NumericTableEntry(id, "WD8102", unlessText, unless, true));
        }

        return entries;
    }

    private static BoundaryGenerationResult GenerateCore()
    {
        var entries = ReadNumericEntries();
        var symbols = BuildSymbolIndex();
        var cases = new List<GeneratedBoundaryCase>();
        var skipped = new List<(NumericTableEntry Entry, string Reason)>();

        var analyzerSb = new StringBuilder();
        analyzerSb.AppendLine("#pragma warning disable CS0618, SYSLIB0001, SYSLIB0050, SYSLIB0051, CS8600, CS8602, CS8604, CS8625, CS8500");
        analyzerSb.AppendLine("using System;");
        analyzerSb.AppendLine("using System.Buffers;");
        analyzerSb.AppendLine("using System.Buffers.Binary;");
        analyzerSb.AppendLine("using System.Buffers.Text;");
        analyzerSb.AppendLine("using System.Collections;");
        analyzerSb.AppendLine("using System.Collections.Generic;");
        analyzerSb.AppendLine("using System.Collections.Immutable;");
        analyzerSb.AppendLine("using System.Collections.ObjectModel;");
        analyzerSb.AppendLine("using System.Globalization;");
        analyzerSb.AppendLine("using System.Linq;");
        analyzerSb.AppendLine("using System.Numerics;");
        analyzerSb.AppendLine("using System.Runtime.InteropServices;");
        analyzerSb.AppendLine("using System.Text;");
        analyzerSb.AppendLine("using System.Text.Unicode;");
        analyzerSb.AppendLine("using System.Threading;");
        analyzerSb.AppendLine();
        analyzerSb.AppendLine("namespace GeneratedBoundaryTests;");
        analyzerSb.AppendLine();
        analyzerSb.AppendLine(HelperTypesSource());
        analyzerSb.AppendLine();
        analyzerSb.AppendLine("[Ward.FunctionalCore]");
        analyzerSb.AppendLine("public static unsafe class AnalyzerProbes");
        analyzerSb.AppendLine("{");

        var runtimeSb = new StringBuilder();
        runtimeSb.AppendLine("#pragma warning disable CS0618, SYSLIB0001, SYSLIB0050, SYSLIB0051, CS8600, CS8602, CS8604, CS8625, CS8500");
        runtimeSb.AppendLine("using System;");
        runtimeSb.AppendLine("using System.Buffers;");
        runtimeSb.AppendLine("using System.Buffers.Binary;");
        runtimeSb.AppendLine("using System.Buffers.Text;");
        runtimeSb.AppendLine("using System.Collections;");
        runtimeSb.AppendLine("using System.Collections.Generic;");
        runtimeSb.AppendLine("using System.Collections.Immutable;");
        runtimeSb.AppendLine("using System.Collections.ObjectModel;");
        runtimeSb.AppendLine("using System.Globalization;");
        runtimeSb.AppendLine("using System.Linq;");
        runtimeSb.AppendLine("using System.Numerics;");
        runtimeSb.AppendLine("using System.Runtime.InteropServices;");
        runtimeSb.AppendLine("using System.Text;");
        runtimeSb.AppendLine("using System.Text.Unicode;");
        runtimeSb.AppendLine("using System.Threading;");
        runtimeSb.AppendLine();
        runtimeSb.AppendLine("namespace GeneratedBoundaryRuntime;");
        runtimeSb.AppendLine();
        runtimeSb.AppendLine(HelperTypesSource());
        runtimeSb.AppendLine(RuntimeFactoriesSource());
        runtimeSb.AppendLine();
        runtimeSb.AppendLine("public static unsafe class RuntimeProbes");
        runtimeSb.AppendLine("{");

        var runtimeRegistry = new List<(int CaseIndex, string Side, string MethodName)>();

        var nextIndex = 0;
        foreach (var entry in entries)
        {
            if (!symbols.TryGetValue(entry.Id, out var symbol))
            {
                skipped.Add((entry, "symbol not found in Net110.References.All"));
                continue;
            }

            if (!TryExtractVariableKinds(entry, symbol, out var varKinds, out var typeMap, out var extractError))
            {
                skipped.Add((entry, extractError));
                continue;
            }

            var pairs = MemberTableBoundarySolver.DerivePairs(entry.Condition, varKinds, entry.ConditionText);
            if (pairs.Count == 0)
            {
                skipped.Add((entry, "solver derived 0 boundary pairs"));
                continue;
            }

            foreach (var pair in pairs)
            {
                var idx = nextIndex++;
                var inName = $"In_{idx:D4}";
                var outName = $"Out_{idx:D4}";

                var (anIn, anOut, anSkip) = AnalyzerPredefinedConversions.Contains(entry.Id)
                    ? ("", "", "C# predefined numeric conversion carries OperatorMethod == null (docs/BOUNDARIES.md)")
                    : EmitAnalyzerMethods(entry, symbol, typeMap, pair, inName, outName);
                var (rtIn, rtOut, rtSkip) = entry.IsHiddenUnless
                    ? (null, null, "hidden-unless governs hidden inputs (clock/timezone), not exceptions")
                    : IntPtr.Size == 8 && RuntimeSkippedOn64Bit.Contains(entry.Id)
                        ? (null, null, "32-bit platform overflow bound does not throw on 64-bit host (partial,hidden(platform))")
                        : EmitRuntimeMethods(entry, symbol, typeMap, pair, inName, outName);

                if (anSkip is null)
                {
                    analyzerSb.AppendLine(anIn);
                    analyzerSb.AppendLine(anOut);
                }

                if (rtSkip is null && rtIn is not null && rtOut is not null)
                {
                    runtimeSb.AppendLine(rtIn);
                    runtimeSb.AppendLine(rtOut);
                    runtimeRegistry.Add((idx, "inside", inName));
                    runtimeRegistry.Add((idx, "outside", outName));
                }

                cases.Add(new GeneratedBoundaryCase(idx, entry, pair, inName, outName, anSkip is not null));
            }
        }

        analyzerSb.AppendLine("}");

        runtimeSb.AppendLine("    public static (int CaseIndex, string Side, bool Threw, string? ExceptionType, string? Message)[] RunAll()");
        runtimeSb.AppendLine("    {");
        runtimeSb.AppendLine(CultureInfo.InvariantCulture, $"        var results = new (int, string, bool, string?, string?)[{runtimeRegistry.Count}];");
        for (var i = 0; i < runtimeRegistry.Count; i++)
        {
            var (caseIdx, side, mName) = runtimeRegistry[i];
            runtimeSb.AppendLine(CultureInfo.InvariantCulture, $"        results[{i}] = RunOne({caseIdx}, \"{side}\", static () => {mName}());");
        }

        runtimeSb.AppendLine("        return results;");
        runtimeSb.AppendLine("    }");
        runtimeSb.AppendLine();
        runtimeSb.AppendLine("    private static (int, string, bool, string?, string?) RunOne(int idx, string side, Action action)");
        runtimeSb.AppendLine("    {");
        runtimeSb.AppendLine("        try { action(); return (idx, side, false, null, null); }");
        runtimeSb.AppendLine("        catch (Exception ex) { return (idx, side, true, ex.GetType().Name, ex.Message); }");
        runtimeSb.AppendLine("    }");
        runtimeSb.AppendLine("}");

        return new BoundaryGenerationResult(entries, cases, skipped, analyzerSb.ToString(), runtimeSb.ToString());
    }

    private static Dictionary<string, ISymbol> BuildSymbolIndex()
    {
        var compilation = CSharpCompilation.Create(
            "SymbolLookup",
            [],
            Net110.References.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        var index = new Dictionary<string, ISymbol>(StringComparer.Ordinal);
        if (compilation.GlobalNamespace.GetNamespaceMembers().FirstOrDefault(static n => n.Name == "System") is { } sysNs)
            WalkNamespace(sysNs, index);
        return index;
    }

    private static void WalkNamespace(INamespaceSymbol ns, Dictionary<string, ISymbol> index)
    {
        foreach (var type in ns.GetTypeMembers())
            WalkType(type, index);
        foreach (var child in ns.GetNamespaceMembers())
            WalkNamespace(child, index);
    }

    private static void WalkType(INamedTypeSymbol type, Dictionary<string, ISymbol> index)
    {
        if (type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
            return;

        foreach (var member in type.GetMembers())
        {
            if (member.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
                continue;

            if (member is IMethodSymbol or IPropertySymbol or IFieldSymbol)
            {
                var def = member.OriginalDefinition;
                if (def.GetDocumentationCommentId() is { } id && !index.ContainsKey(id))
                    index[id] = def;

                if (member is IPropertySymbol prop)
                {
                    if (prop.GetMethod?.OriginalDefinition is { } getter)
                    {
                        var impl = getter.AssociatedExtensionImplementation ?? getter;
                        if (impl.GetDocumentationCommentId() is { } gid && !index.ContainsKey(gid))
                            index[gid] = impl;
                    }

                    if (prop.SetMethod?.OriginalDefinition is { } setter)
                    {
                        var impl = setter.AssociatedExtensionImplementation ?? setter;
                        if (impl.GetDocumentationCommentId() is { } sid && !index.ContainsKey(sid))
                            index[sid] = impl;
                    }
                }
            }
        }

        foreach (var nested in type.GetTypeMembers())
            WalkType(nested, index);
    }

    private static bool TryExtractVariableKinds(
        NumericTableEntry entry,
        ISymbol symbol,
        out Dictionary<string, NumericKind> varKinds,
        out Dictionary<ITypeParameterSymbol, ITypeSymbol> typeMap,
        out string error)
    {
        varKinds = new Dictionary<string, NumericKind>(StringComparer.Ordinal);
        typeMap = BuildTypeParameterMap(symbol, covariantNonExact: false);
        error = "";

        var paramTypes = new Dictionary<string, ITypeSymbol>(StringComparer.Ordinal);
        switch (symbol)
        {
            case IMethodSymbol method:
                foreach (var p in method.Parameters)
                    paramTypes[p.Name] = Substitute(p.Type, typeMap);
                if (method.MethodKind == MethodKind.PropertySet && method.Parameters.Length > 0)
                    paramTypes["value"] = Substitute(method.Parameters[^1].Type, typeMap);
                break;
            case IPropertySymbol prop:
                foreach (var p in prop.Parameters)
                    paramTypes[p.Name] = Substitute(p.Type, typeMap);
                paramTypes["value"] = Substitute(prop.Type, typeMap);
                break;
            default:
                error = $"unsupported symbol kind {symbol.Kind}";
                return false;
        }

        var usedVars = CollectVariables(entry.Condition);
        foreach (var v in usedVars)
        {
            if (v == Precondition.Size)
            {
                varKinds[v] = NumericKind.Size;
                continue;
            }

            if (!paramTypes.TryGetValue(v, out var pType))
            {
                error = $"variable '{v}' not found in symbol parameters";
                return false;
            }

            if (!TryClassifyNumericKind(pType, out var kind))
            {
                error = $"parameter '{v}' has unsupported numeric type '{pType.ToDisplayString()}'";
                return false;
            }

            varKinds[v] = kind;
        }

        return true;
    }

    private static Dictionary<ITypeParameterSymbol, ITypeSymbol> BuildTypeParameterMap(ISymbol symbol, bool covariantNonExact)
    {
        var map = new Dictionary<ITypeParameterSymbol, ITypeSymbol>(SymbolEqualityComparer.Default);
        var comp = GetSharedCompilation(symbol);
        var intType = comp.GetSpecialType(SpecialType.System_Int32);
        var longType = comp.GetSpecialType(SpecialType.System_Int64);
        var doubleType = comp.GetSpecialType(SpecialType.System_Double);
        var objectType = comp.GetSpecialType(SpecialType.System_Object);
        var stringType = comp.GetSpecialType(SpecialType.System_String);

        var tparams = new List<ITypeParameterSymbol>();
        if (symbol.ContainingType is { } ct)
        {
            // Collect outer to inner containing type parameters.
            var stack = new Stack<INamedTypeSymbol>();
            for (var c = ct; c is not null; c = c.ContainingType)
                stack.Push(c);
            while (stack.Count > 0)
                tparams.AddRange(stack.Pop().TypeParameters);
        }

        if (symbol is IMethodSymbol m)
            tparams.AddRange(m.TypeParameters);

        foreach (var tp in tparams)
        {
            if (covariantNonExact && !tp.HasValueTypeConstraint && !tp.HasUnmanagedTypeConstraint)
                map[tp] = objectType;
            else if (tp.HasReferenceTypeConstraint)
                map[tp] = stringType;
            else if (symbol.Name == "CreateChecked" && tp.Name == "TOther")
                map[tp] = longType;
            else if (tp.ConstraintTypes.Any(static c => c.Name.Contains("FloatingPoint", StringComparison.Ordinal)))
                map[tp] = doubleType;
            else if (symbol.ContainingType?.Name == "IFloatingPoint")
                map[tp] = doubleType;
            else
                map[tp] = intType;
        }

        return map;
    }

    private static Compilation GetSharedCompilation(ISymbol symbol)
    {
        // Obtain compilation types from the assembly's built-in core assembly via a cached lookup compilation.
        _ = symbol;
        return SharedLookupCompilation.Value;
    }

    private static readonly Lazy<CSharpCompilation> SharedLookupCompilation = new(() =>
        CSharpCompilation.Create("SharedTypes", [], Net110.References.All,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)));

    private static ITypeSymbol Substitute(ITypeSymbol type, Dictionary<ITypeParameterSymbol, ITypeSymbol> map)
    {
        switch (type)
        {
            case ITypeParameterSymbol tp when map.TryGetValue(tp, out var sub):
                return sub;
            case IArrayTypeSymbol arr:
                return SharedLookupCompilation.Value.CreateArrayTypeSymbol(Substitute(arr.ElementType, map), arr.Rank);
            case INamedTypeSymbol named when named.IsGenericType:
            {
                INamedTypeSymbol target = named.OriginalDefinition;
                if (named.ContainingType is { IsGenericType: true } outer)
                {
                    var substitutedOuter = (INamedTypeSymbol)Substitute(outer, map);
                    target = substitutedOuter.GetTypeMembers(named.Name, named.Arity)[0];
                }

                if (named.Arity == 0)
                    return target;

                var args = named.TypeArguments.Select(a => Substitute(a, map)).ToArray();
                return target.Construct(args);
            }
            default:
                return type;
        }
    }

    private static bool TryClassifyNumericKind(ITypeSymbol type, out NumericKind kind)
    {
        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol { EnumUnderlyingType: { } underlying })
            type = underlying;

        switch (type.SpecialType)
        {
            case SpecialType.System_SByte: kind = NumericKind.SByte; return true;
            case SpecialType.System_Byte: kind = NumericKind.Byte; return true;
            case SpecialType.System_Int16: kind = NumericKind.Int16; return true;
            case SpecialType.System_UInt16: kind = NumericKind.UInt16; return true;
            case SpecialType.System_Int32: kind = NumericKind.Int32; return true;
            case SpecialType.System_UInt32: kind = NumericKind.UInt32; return true;
            case SpecialType.System_Int64: kind = NumericKind.Int64; return true;
            case SpecialType.System_UInt64: kind = NumericKind.UInt64; return true;
            case SpecialType.System_IntPtr: kind = NumericKind.IntPtr; return true;
            case SpecialType.System_UIntPtr: kind = NumericKind.UIntPtr; return true;
            case SpecialType.System_Char: kind = NumericKind.Char; return true;
            case SpecialType.System_Decimal: kind = NumericKind.Decimal; return true;
            case SpecialType.System_Single: kind = NumericKind.Single; return true;
            case SpecialType.System_Double: kind = NumericKind.Double; return true;
        }

        switch (type.ToDisplayString())
        {
            case "System.Int128": kind = NumericKind.Int128; return true;
            case "System.UInt128": kind = NumericKind.UInt128; return true;
            case "System.Numerics.BigInteger": kind = NumericKind.BigInteger; return true;
            case "System.Half": kind = NumericKind.Half; return true;
            case "System.Numerics.BFloat16": kind = NumericKind.BFloat16; return true;
            case "System.Numerics.Decimal32": kind = NumericKind.Decimal32; return true;
            case "System.Numerics.Decimal64": kind = NumericKind.Decimal64; return true;
            case "System.Numerics.Decimal128": kind = NumericKind.Decimal128; return true;
            default:
                kind = default;
                return false;
        }
    }

    private static HashSet<string> CollectVariables(Precondition p)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        Walk(p);
        return set;

        void Walk(Precondition node)
        {
            switch (node)
            {
                case Precondition.Negation neg:
                    Walk(neg.Operand);
                    break;
                case Precondition.Junction junc:
                    foreach (var op in junc.Operands)
                        Walk(op);
                    break;
                case Precondition.Comparison comp:
                    foreach (var t in comp.Left)
                        if (t.Variable is not null)
                            set.Add(t.Variable);
                    foreach (var t in comp.Right)
                        if (t.Variable is not null)
                            set.Add(t.Variable);
                    break;
            }
        }
    }

    private static (string Inside, string Outside, string? SkipReason) EmitAnalyzerMethods(
        NumericTableEntry entry,
        ISymbol symbol,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> defaultTypeMap,
        BoundaryPair pair,
        string inName,
        string outName)
    {
        var typeMap = pair.RequireCovariantNonExact ? BuildTypeParameterMap(symbol, covariantNonExact: true) : defaultTypeMap;
        var inside = EmitSingleMethod(entry, symbol, typeMap, pair.Inside, inName, forRuntime: false, pair.RequireCovariantNonExact);
        var outside = EmitSingleMethod(entry, symbol, typeMap, pair.Outside, outName, forRuntime: false, pair.RequireCovariantNonExact);
        return (inside, outside, null);
    }

    private static (string? Inside, string? Outside, string? SkipReason) EmitRuntimeMethods(
        NumericTableEntry entry,
        ISymbol symbol,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> defaultTypeMap,
        BoundaryPair pair,
        string inName,
        string outName)
    {
        var typeMap = pair.RequireCovariantNonExact ? BuildTypeParameterMap(symbol, covariantNonExact: true) : defaultTypeMap;
        var inside = EmitSingleMethod(entry, symbol, typeMap, pair.Inside, inName, forRuntime: true, pair.RequireCovariantNonExact);
        var outside = EmitSingleMethod(entry, symbol, typeMap, pair.Outside, outName, forRuntime: true, pair.RequireCovariantNonExact);
        return (inside, outside, null);
    }

    private static string EmitSingleMethod(
        NumericTableEntry entry,
        ISymbol symbol,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> typeMap,
        IReadOnlyDictionary<string, BoundValue> values,
        string methodName,
        bool forRuntime,
        bool covariantNonExact)
    {
        var sb = new StringBuilder();
        var usesSize = entry.Condition.UsesSize && values.ContainsKey(Precondition.Size);
        var sizeVal = usesSize ? (int)values[Precondition.Size].Integer : 2;
        var isInstance = IsInstanceMember(symbol);
        var isStaticInterface = symbol is IMethodSymbol { IsStatic: true, ContainingType.TypeKind: TypeKind.Interface };
        var isProtectedCtor = symbol is IMethodSymbol { MethodKind: MethodKind.Constructor, DeclaredAccessibility: Accessibility.Protected };

        // Determine if built-in/decimal/nint op_Explicit or decimal division/modulus would constant-fold or hit CS0020/CS0031 with a literal.
        var isConstantFoldableOp =
            (symbol is IMethodSymbol { MethodKind: MethodKind.Conversion, Name: "op_Explicit" } convMethod
             && convMethod.ContainingType.SpecialType is SpecialType.System_Decimal
                 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr)
            || (symbol is IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator, Name: "op_Division" or "op_Modulus" } divMethod
                && divMethod.ContainingType.SpecialType == SpecialType.System_Decimal);

        var signatureParams = new List<string>();
        var bodyLines = new List<string>();
        var openBraces = 0;

        string CurrentIndent() => new(' ', 8 + openBraces * 4);

        // 1. Setup receiver (instance members) or first-arg sized target (static/ctor members with n).
        string? receiverExpr = null;

        if (isInstance && !isProtectedCtor)
        {
            var recvType = Substitute(symbol.ContainingType, typeMap);
            var recvTypeName = FormatTypeName(recvType);
            if (forRuntime)
            {
                bodyLines.Add($"{CurrentIndent()}var target = {RuntimeReceiverExpr(recvType, usesSize ? sizeVal : 2, covariantNonExact)};");
                receiverExpr = "target";
            }
            else if (usesSize)
            {
                var (paramDecl, guardExpr) = AnalyzerSizedSetup(recvType, recvTypeName, sizeVal, covariantNonExact);
                if (paramDecl is not null)
                    signatureParams.Add(paramDecl);
                else
                    bodyLines.Add($"{CurrentIndent()}{guardExpr}");

                if (paramDecl is not null)
                {
                    bodyLines.Add($"{CurrentIndent()}if ({guardExpr})");
                    bodyLines.Add($"{CurrentIndent()}{{");
                    openBraces++;
                }

                receiverExpr = "target";
            }
            else
            {
                // Non-sized instance member: receive as parameter (except Calendar/Encoding/etc. where concrete type is clean).
                signatureParams.Add($"{recvTypeName} target");
                receiverExpr = "target";
            }
        }

        // 2. Build parameter expressions.
        var parameters = symbol switch
        {
            IMethodSymbol m => m.Parameters,
            IPropertySymbol p => p.Parameters,
            _ => ImmutableArray<IParameterSymbol>.Empty
        };

        var argExprs = new List<string>();
        var isSetter = symbol is IMethodSymbol { MethodKind: MethodKind.PropertySet };
        var setterValueExpr = "";

        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            var pType = Substitute(p.Type, typeMap);
            var pName = isSetter && i == parameters.Length - 1 ? "value" : p.Name;

            string expr;
            if (!isInstance && i == 0 && usesSize)
            {
                var pTypeName = FormatTypeName(pType);
                if (forRuntime)
                {
                    bodyLines.Add($"{CurrentIndent()}var firstArg = {RuntimeReceiverExpr(pType, sizeVal, covariantNonExact)};");
                    expr = "firstArg";
                }
                else
                {
                    var (paramDecl, guardExpr) = AnalyzerSizedSetup(pType, pTypeName, sizeVal, covariantNonExact, varName: "firstArg");
                    if (paramDecl is not null)
                    {
                        signatureParams.Add(paramDecl);
                        bodyLines.Add($"{CurrentIndent()}if ({guardExpr})");
                        bodyLines.Add($"{CurrentIndent()}{{");
                        openBraces++;
                    }
                    else
                    {
                        bodyLines.Add($"{CurrentIndent()}{guardExpr}");
                    }

                    expr = "firstArg";
                }
            }
            else if (values.TryGetValue(pName, out var boundVal))
            {
                var litExpr = FormatBoundValue(pType, boundVal);
                if (isConstantFoldableOp || p.RefKind == RefKind.Ref)
                {
                    var argVar = $"arg{i}";
                    if (forRuntime)
                    {
                        bodyLines.Add($"{CurrentIndent()}{FormatTypeName(pType)} {argVar} = {litExpr};");
                        expr = argVar;
                    }
                    else
                    {
                        signatureParams.Add($"{FormatTypeName(pType)} {argVar}");
                        bodyLines.Add($"{CurrentIndent()}if ({argVar} == {litExpr})");
                        bodyLines.Add($"{CurrentIndent()}{{");
                        openBraces++;
                        expr = argVar;
                    }
                }
                else
                {
                    expr = litExpr;
                }
            }
            else
            {
                expr = DefaultArgExpr(p, pType, entry, bodyLines, CurrentIndent(), forRuntime, covariantNonExact, i);
            }

            if (isSetter && i == parameters.Length - 1)
                setterValueExpr = expr;
            else
                argExprs.Add(FormatRefModifier(p.RefKind) + expr);
        }

        // 3. Emit the member invocation / access / operator / ctor call.
        var callStmt = EmitCallStatement(symbol, typeMap, receiverExpr, argExprs, setterValueExpr, isStaticInterface, isProtectedCtor, forRuntime);

        // Protected constructor in analyzer probes: emit a nested subclass named after the probe so : base(...) sits inside its span.
        if (isProtectedCtor && !forRuntime)
        {
            if (symbol.ContainingType.Name == "Encoding")
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public sealed class {methodName} : global::System.Text.Encoding");
                sb.AppendLine("    {");
                sb.AppendLine(CultureInfo.InvariantCulture, $"        public {methodName}() : base({string.Join(", ", argExprs)}) {{ }}");
                sb.AppendLine("        public override int GetByteCount(char[] chars, int index, int count) => count;");
                sb.AppendLine("        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => 0;");
                sb.AppendLine("        public override int GetCharCount(byte[] bytes, int index, int count) => count;");
                sb.AppendLine("        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => 0;");
                sb.AppendLine("        public override int GetMaxByteCount(int charCount) => charCount;");
                sb.AppendLine("        public override int GetMaxCharCount(int byteCount) => byteCount;");
                sb.AppendLine("    }");
                return sb.ToString();
            }

            if (symbol.ContainingType.Name == "KeyedCollection")
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public sealed class {methodName} : global::System.Collections.ObjectModel.KeyedCollection<int, int>");
                sb.AppendLine("    {");
                sb.AppendLine(CultureInfo.InvariantCulture, $"        public {methodName}() : base({string.Join(", ", argExprs)}) {{ }}");
                sb.AppendLine("        protected override int GetKeyForItem(int item) => item;");
                sb.AppendLine("    }");
                return sb.ToString();
            }
        }

        // Wrap in static interface helper if needed (so Roslyn binds IBinaryInteger<T>.DivRem etc.).
        if (isStaticInterface && symbol is IMethodSymbol ifaceMethod)
        {
            var ifaceType = ifaceMethod.ContainingType;
            var concreteType = FormatTypeName(Substitute(ifaceType.TypeParameters[0], typeMap));
            var constraint = ifaceType.ToDisplayString(new SymbolDisplayFormat(
                globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
                typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces)) + "<TSelf>";
            var innerArgs = FormatStaticInterfaceCallArgs(ifaceMethod, values, typeMap, forRuntime);
            var callExpr = $"TSelf.{ifaceMethod.Name}({string.Join(", ", innerArgs)})";
            if (forRuntime)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    public static void {methodName}() => Call_{methodName}<{concreteType}>();");
                sb.AppendLine(CultureInfo.InvariantCulture, $"    private static void Call_{methodName}<TSelf>() where TSelf : {constraint}");
                sb.AppendLine("    {");
                sb.AppendLine(CultureInfo.InvariantCulture, $"        _ = {callExpr};");
                sb.AppendLine("    }");
                return sb.ToString();
            }

            // For analyzer: directly emit generic method with constraint where TSelf : IFoo<TSelf>.
            var sig = $"    public static void {methodName}<TSelf>() where TSelf : {constraint}";
            sb.AppendLine(sig);
            sb.AppendLine("    {");
            sb.AppendLine(CultureInfo.InvariantCulture, $"        _ = {callExpr};");
            sb.AppendLine("    }");
            return sb.ToString();
        }

        // Emit standard method.
        var paramList = forRuntime ? "" : string.Join(", ", signatureParams);
        sb.AppendLine(CultureInfo.InvariantCulture, $"    public static void {methodName}({paramList})");
        sb.AppendLine("    {");
        foreach (var line in bodyLines)
            sb.AppendLine(line);
        sb.AppendLine(CurrentIndent() + callStmt);
        while (openBraces > 0)
        {
            openBraces--;
            sb.AppendLine(CultureInfo.InvariantCulture, $"{CurrentIndent()}}}");
        }
        sb.AppendLine("    }");
        return sb.ToString();
    }

    private static List<string> FormatStaticInterfaceCallArgs(
        IMethodSymbol method,
        IReadOnlyDictionary<string, BoundValue> values,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> typeMap,
        bool forRuntime)
    {
        _ = forRuntime;
        var args = new List<string>();
        foreach (var p in method.Parameters)
        {
            var isSelf = p.Type is ITypeParameterSymbol;
            if (values.TryGetValue(p.Name, out var bv))
            {
                if (isSelf)
                {
                    // For IBinaryInteger.(DivRem|Divide|Remainder)(left, right, mode), left=3 mod +-1 is 0 and short-circuits
                    // DivisionRounding validation; use right=2 whenever right is non-zero +-1 so mode is actually evaluated.
                    var effective = forRuntime && p.Name == "right" && values.ContainsKey("mode") && (bv.Integer == 1 || bv.Integer == -1)
                        ? BoundValue.FromInteger(bv.Kind, 2)
                        : bv;
                    var literal = FormatBoundValue(Substitute(p.Type, typeMap), effective);
                    args.Add($"TSelf.CreateChecked({literal})");
                }
                else
                {
                    args.Add(FormatBoundValue(Substitute(p.Type, typeMap), bv));
                }
            }
            else if (isSelf)
            {
                // Use 3 and 2 for left/right so integer division has a non-zero remainder and evaluates DivisionRounding.
                args.Add(p.Name == "left" ? "TSelf.CreateChecked(3)" : p.Name == "right" ? "TSelf.CreateChecked(2)" : "TSelf.One");
            }
            else
            {
                args.Add($"default({FormatTypeName(Substitute(p.Type, typeMap))})");
            }
        }

        return args;
    }

    private static string EmitCallStatement(
        ISymbol symbol,
        Dictionary<ITypeParameterSymbol, ITypeSymbol> typeMap,
        string? receiverExpr,
        List<string> argExprs,
        string setterValueExpr,
        bool isStaticInterface,
        bool isProtectedCtor,
        bool forRuntime)
    {
        _ = isStaticInterface;
        var ownerType = FormatTypeName(Substitute(symbol.ContainingType, typeMap));

        if (isProtectedCtor)
        {
            var ownerName = symbol.ContainingType.Name;
            return $"_ = new Sub_{ownerName}({string.Join(", ", argExprs)});";
        }

        switch (symbol)
        {
            case IMethodSymbol { MethodKind: MethodKind.Constructor }:
                // Consume .Length on Span/ReadOnlySpan constructors at runtime so RyuJIT cannot elide a discarded readonly ref struct.
                if (forRuntime && symbol.ContainingType.Name is "ReadOnlySpan" or "Span")
                    return $"_ = new {ownerType}({string.Join(", ", argExprs)}).Length;";
                return $"_ = new {ownerType}({string.Join(", ", argExprs)});";

            case IMethodSymbol { MethodKind: MethodKind.PropertyGet } getter:
            {
                var prop = (IPropertySymbol)getter.AssociatedSymbol!;
                var target = getter.IsStatic ? ownerType : receiverExpr!;
                return prop.IsIndexer
                    ? $"_ = {target}[{string.Join(", ", argExprs)}];"
                    : $"_ = {target}.{prop.Name};";
            }

            case IMethodSymbol { MethodKind: MethodKind.PropertySet } setter:
            {
                var prop = (IPropertySymbol)setter.AssociatedSymbol!;
                var target = setter.IsStatic ? ownerType : receiverExpr!;
                return prop.IsIndexer
                    ? $"{target}[{string.Join(", ", argExprs)}] = {setterValueExpr};"
                    : $"{target}.{prop.Name} = {setterValueExpr};";
            }

            case IPropertySymbol prop:
            {
                var target = prop.IsStatic ? ownerType : receiverExpr!;
                return prop.IsIndexer
                    ? $"_ = {target}[{string.Join(", ", argExprs)}];"
                    : $"_ = {target}.{prop.Name};";
            }

            case IMethodSymbol { MethodKind: MethodKind.Conversion, Name: "op_Explicit" } conv:
            {
                var retType = FormatTypeName(Substitute(conv.ReturnType, typeMap));
                if (forRuntime && conv.ContainingType.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr
                    && conv.ReturnType.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32)
                    return $"_ = checked(({retType})({argExprs[0]}));";
                return $"_ = ({retType})({argExprs[0]});";
            }

            case IMethodSymbol { MethodKind: MethodKind.UserDefinedOperator } op:
            {
                return op.Name switch
                {
                    "op_Division" => $"_ = ({argExprs[0]}) / ({argExprs[1]});",
                    "op_CheckedDivision" => $"checked {{ _ = ({argExprs[0]}) / ({argExprs[1]}); }}",
                    "op_Modulus" => $"_ = ({argExprs[0]}) % ({argExprs[1]});",
                    _ => throw new NotSupportedException($"Unhandled operator '{op.Name}'")
                };
            }

            case IMethodSymbol method:
            {
                var typeArgs = method.TypeParameters.Length > 0
                    ? "<" + string.Join(", ", method.TypeParameters.Select(tp => FormatTypeName(Substitute(tp, typeMap)))) + ">"
                    : "";
                var target = method.IsStatic ? ownerType : receiverExpr!;
                var call = $"{target}.{method.Name}{typeArgs}({string.Join(", ", argExprs)})";
                return method.ReturnsVoid ? call + ";" : $"_ = {call};";
            }

            default:
                throw new NotSupportedException($"Unhandled symbol '{symbol}'");
        }
    }

    private static (string? ParamDecl, string GuardOrDecl) AnalyzerSizedSetup(
        ITypeSymbol type,
        string typeName,
        int size,
        bool covariantNonExact,
        string varName = "target")
    {
        var meta = type.OriginalDefinition.ToDisplayString();

        // IEnumerable<T> has no Length/Count property; a local array creation `new T[size]` proves exact n == size.
        if (meta == "System.Collections.Generic.IEnumerable<T>" && type is INamedTypeSymbol { TypeArguments.Length: 1 } seq)
        {
            var elem = FormatTypeName(seq.TypeArguments[0]);
            return (null, $"{elem}[] {varName} = new {elem}[{size}];");
        }

        // ImmutableQueue / ImmutableStack expose IsEmpty rather than Count/Length.
        if (meta is "System.Collections.Immutable.ImmutableQueue<T>" or "System.Collections.Immutable.IImmutableQueue<T>"
            or "System.Collections.Immutable.ImmutableStack<T>" or "System.Collections.Immutable.IImmutableStack<T>")
        {
            return ($"{typeName} {varName}", size > 0 ? $"!{varName}.IsEmpty" : $"{varName}.IsEmpty");
        }

        // Arrays: use parameter + Length guard (also keeps object[] non-exact when covariantNonExact is true).
        if (type is IArrayTypeSymbol)
            return ($"{typeName} {varName}", $"{varName}.Length == {size}");

        _ = covariantNonExact;

        // Types with Length vs Count.
        var hasLength = HasProperty(type, "Length");
        var sizeProp = hasLength ? "Length" : "Count";
        return ($"{typeName} {varName}", $"{varName}.{sizeProp} == {size}");
    }

    private static bool HasProperty(ITypeSymbol type, string name)
    {
        for (var cur = type; cur is not null; cur = cur.BaseType)
            if (cur.GetMembers(name).OfType<IPropertySymbol>().Any(static p => p.Parameters.IsEmpty))
                return true;

        foreach (var iface in type.AllInterfaces)
            if (iface.GetMembers(name).OfType<IPropertySymbol>().Any(static p => p.Parameters.IsEmpty))
                return true;

        return false;
    }

    private static string RuntimeReceiverExpr(ITypeSymbol type, int size, bool covariantNonExact)
    {
        if (type is IArrayTypeSymbol arr)
        {
            if (covariantNonExact)
                return $"(object[])Array.CreateInstance(typeof(string), {size})";
            return $"new {FormatTypeName(arr.ElementType)}[{size}]";
        }

        var full = type.ToDisplayString(PlainTypeFormat);
        var orig = type.OriginalDefinition.ToDisplayString(PlainTypeFormat);

        switch (full)
        {
            case "string": return $"new string('a', {size})";
            case "System.Text.StringBuilder": return $"new StringBuilder(new string('a', {size}))";
            case "System.Collections.BitArray": return $"new BitArray({size})";
            case "System.Collections.ArrayList": return $"RuntimeFactories.MakeArrayList({size})";
            case "System.Collections.SortedList": return $"RuntimeFactories.MakeSortedList({size})";
            case "System.Collections.Queue": return $"RuntimeFactories.MakeQueue({size})";
            case "System.Collections.Stack": return $"RuntimeFactories.MakeStack({size})";
            case "System.Collections.IList": return $"RuntimeFactories.MakeArrayList({size})";
            case "System.Collections.CollectionBase": return $"new Sub_CollectionBase({size})";
            case "System.Globalization.CompareInfo": return "CultureInfo.InvariantCulture.CompareInfo";
            case "System.Globalization.DateTimeFormatInfo": return "CultureInfo.InvariantCulture.DateTimeFormat";
            case "System.Globalization.GregorianCalendar": return "new GregorianCalendar()";
            case "System.Globalization.HebrewCalendar": return "new HebrewCalendar()";
            case "System.Globalization.HijriCalendar": return "new HijriCalendar()";
            case "System.Globalization.JapaneseCalendar": return "new JapaneseCalendar()";
            case "System.Globalization.JulianCalendar": return "new JulianCalendar()";
            case "System.Globalization.KoreanCalendar": return "new KoreanCalendar()";
            case "System.Globalization.PersianCalendar": return "new PersianCalendar()";
            case "System.Globalization.TaiwanCalendar": return "new TaiwanCalendar()";
            case "System.Globalization.ThaiBuddhistCalendar": return "new ThaiBuddhistCalendar()";
            case "System.Globalization.UmAlQuraCalendar": return "new UmAlQuraCalendar()";
            case "System.Globalization.EastAsianLunisolarCalendar": return "(EastAsianLunisolarCalendar)new ChineseLunisolarCalendar()";
            case "System.Globalization.StringInfo": return "new StringInfo(\"ab\")";
            case "System.TimeZone": return "TimeZone.CurrentTimeZone";
            case "System.UriBuilder": return "new UriBuilder(\"https://example.com\")";
            case "System.TimeSpan": return "TimeSpan.Zero";
            case "System.Version": return "new Version(1, 2)";
            case "System.Text.Encoding": return "Encoding.UTF8";
            case "System.Text.ASCIIEncoding": return "new ASCIIEncoding()";
            case "System.Text.UTF8Encoding": return "new UTF8Encoding()";
            case "System.Text.UTF32Encoding": return "new UTF32Encoding()";
            case "System.Text.UnicodeEncoding": return "new UnicodeEncoding()";
            case "System.Text.UTF7Encoding": return "new UTF7Encoding()";
            case "System.Numerics.Matrix3x2": return "Matrix3x2.Identity";
            case "System.Numerics.Matrix4x4": return "Matrix4x4.Identity";
            case "System.Numerics.Quaternion": return "Quaternion.Identity";
            case "System.Numerics.Vector2": return "Vector2.One";
            case "System.Numerics.Vector3": return "Vector3.One";
            case "System.Numerics.Vector4": return "Vector4.One";
            case "System.DateTime": return "new DateTime(2026, 6, 15)";
            case "System.DateTimeOffset": return "new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)";
        }

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var typeArgs = named.Arity > 0
                ? named.TypeArguments
                : named.ContainingType is { Arity: > 0 } outer ? outer.TypeArguments : [];
            var args = typeArgs.Select(FormatTypeName).ToArray();
            return orig switch
            {
                "System.Span<T>" => $"new Span<{args[0]}>(new {args[0]}[{size}])",
                "System.ReadOnlySpan<T>" => $"new ReadOnlySpan<{args[0]}>(new {args[0]}[{size}])",
                "System.Memory<T>" => $"new Memory<{args[0]}>(new {args[0]}[{size}])",
                "System.ReadOnlyMemory<T>" => $"new ReadOnlyMemory<{args[0]}>(new {args[0]}[{size}])",
                "System.ArraySegment<T>" => covariantNonExact
                    ? $"new ArraySegment<object>((object[])Array.CreateInstance(typeof(string), {size}))"
                    : $"new ArraySegment<{args[0]}>(new {args[0]}[{size}])",
                "System.Collections.Generic.IEnumerable<T>" => $"(IEnumerable<{args[0]}>)new {args[0]}[{size}]",
                "System.Collections.Generic.IList<T>" => $"(IList<{args[0]}>)RuntimeFactories.MakeList<{args[0]}>({size})",
                "System.Collections.Generic.List<T>" => $"RuntimeFactories.MakeList<{args[0]}>({size})",
                "System.Collections.Generic.Queue<T>" => $"RuntimeFactories.MakeGenericQueue<{args[0]}>({size})",
                "System.Collections.Generic.Stack<T>" => $"RuntimeFactories.MakeGenericStack<{args[0]}>({size})",
                "System.Collections.Generic.LinkedList<T>" => $"RuntimeFactories.MakeLinkedList<{args[0]}>({size})",
                "System.Collections.Generic.HashSet<T>" => $"RuntimeFactories.MakeHashSet({size})",
                "System.Collections.Generic.Dictionary<TKey, TValue>" => $"RuntimeFactories.MakeDictionary({size})",
                "System.Collections.Generic.SortedList<TKey, TValue>" => $"RuntimeFactories.MakeGenericSortedList({size})",
                "System.Collections.Generic.OrderedDictionary<TKey, TValue>" => $"RuntimeFactories.MakeOrderedDictionary({size})",
                "System.Collections.Generic.PriorityQueue<TElement, TPriority>" => $"RuntimeFactories.MakePriorityQueue({size})",
                "System.Collections.ObjectModel.Collection<T>" => $"new Collection<{args[0]}>(RuntimeFactories.MakeList<{args[0]}>({size}))",
                "System.Collections.ObjectModel.ReadOnlyCollection<T>" => $"new ReadOnlyCollection<{args[0]}>(RuntimeFactories.MakeList<{args[0]}>({size}))",
                "System.Collections.Immutable.ImmutableArray<T>" => $"ImmutableArray.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.ImmutableArray<T>.Builder" => $"RuntimeFactories.MakeImmutableArrayBuilder<{args[0]}>({size})",
                "System.Collections.Immutable.ImmutableList<T>" => $"ImmutableList.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.ImmutableList<T>.Builder" => $"RuntimeFactories.MakeImmutableListBuilder<{args[0]}>({size})",
                "System.Collections.Immutable.IImmutableList<T>" => $"(IImmutableList<{args[0]}>)ImmutableList.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.ImmutableQueue<T>" => $"ImmutableQueue.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.IImmutableQueue<T>" => $"(IImmutableQueue<{args[0]}>)ImmutableQueue.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.ImmutableStack<T>" => $"ImmutableStack.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.IImmutableStack<T>" => $"(IImmutableStack<{args[0]}>)ImmutableStack.Create(new {args[0]}[{size}])",
                "System.Collections.Immutable.ImmutableSortedSet<T>" => $"RuntimeFactories.MakeImmutableSortedSet({size})",
                "System.Collections.Immutable.ImmutableSortedSet<T>.Builder" => $"RuntimeFactories.MakeImmutableSortedSet({size}).ToBuilder()",
                "System.Numerics.Vector<T>" => $"new Vector<{args[0]}>(default({args[0]}))",
                _ => $"default({FormatTypeName(type)})!"
            };
        }

        return $"default({FormatTypeName(type)})!";
    }

    private static string DefaultArgExpr(
        IParameterSymbol p,
        ITypeSymbol type,
        NumericTableEntry entry,
        List<string> bodyLines,
        string indent,
        bool forRuntime,
        bool covariantNonExact,
        int ordinal)
    {
        _ = indent;
        if (p.RefKind == RefKind.Out)
            return "_";

        if (p.RefKind == RefKind.Ref)
        {
            var local = $"refArg{ordinal}";
            var init = type is IArrayTypeSymbol arr
                ? $"new {FormatTypeName(arr.ElementType)}[2]"
                : $"default({FormatTypeName(type)})";
            bodyLines.Add($"{FormatTypeName(type)} {local} = {init};");
            return local;
        }

        if (type is IPointerTypeSymbol ptr)
        {
            if (ptr.PointedAtType.SpecialType == SpecialType.System_Void)
            {
                var local = $"ptrBuf{ordinal}";
                bodyLines.Add($"byte* {local} = stackalloc byte[16];");
                return local;
            }

            if (ptr.PointedAtType.SpecialType == SpecialType.System_Char)
            {
                var local = $"charBuf{ordinal}";
                bodyLines.Add($"char* {local} = stackalloc char[16];");
                return local;
            }
        }

        if (type is IArrayTypeSymbol arrType)
        {
            if (arrType.ElementType.SpecialType == SpecialType.System_String)
                return "new[] { \"yyyy-MM-dd\" }";
            return $"new {FormatTypeName(arrType.ElementType)}[16]";
        }

        var full = type.ToDisplayString(PlainTypeFormat);
        var orig = type.OriginalDefinition.ToDisplayString(PlainTypeFormat);

        if (p.Name is "format" && full == "string")
            return "\"yyyy-MM-dd\"";
        if (p.Name is "format" && full == "System.ReadOnlySpan<char>")
            return "(ReadOnlySpan<char>)\"yyyy-MM-dd\"";
        if (p.Name is "formats" && full == "string[]")
            return "new[] { \"yyyy-MM-dd\" }";

        // Provide non-null value for covariant Array.Fill / ArraySegment.set_Item so nullvalue(value) is false.
        if (covariantNonExact && full == "object")
            return "1";

        switch (full)
        {
            case "string": return entry.Id.Contains("TryParse", StringComparison.Ordinal) ? "\"2026-01-01\"" : "\"a\"";
            case "System.ReadOnlySpan<char>": return entry.Id.Contains("TryParse", StringComparison.Ordinal) ? "(ReadOnlySpan<char>)\"2026-01-01\"" : "(ReadOnlySpan<char>)\"a\"";
            case "System.ReadOnlySpan<byte>": return "\"0\"u8";
            case "System.Span<byte>": return "new byte[32]";
            case "System.Span<char>": return "new char[32]";
            case "System.IFormatProvider": return "CultureInfo.InvariantCulture";
            case "System.Globalization.CultureInfo": return "CultureInfo.InvariantCulture";
            case "System.Globalization.CompareInfo": return "CultureInfo.InvariantCulture.CompareInfo";
            case "System.Collections.IComparer": return "StringComparer.Ordinal";
            case "System.Collections.IEqualityComparer": return "StringComparer.Ordinal";
            case "System.Collections.IHashCodeProvider": return "CaseInsensitiveHashCodeProvider.DefaultInvariant";
            case "System.DateTime": return "new DateTime(2026, 6, 15)";
            case "System.TimeSpan": return "TimeSpan.Zero";
            case "System.Text.Rune": return "new Rune('a')";
            case "System.Text.EncoderFallback": return "EncoderFallback.ReplacementFallback";
            case "System.Text.DecoderFallback": return "DecoderFallback.ReplacementFallback";
            case "System.Numerics.Vector2": return "Vector2.One";
            case "System.Numerics.Vector3": return "Vector3.One";
            case "System.Numerics.Vector4": return "Vector4.One";
            case "System.Numerics.BigInteger": return "(BigInteger)1";
            case "System.Int128": return "(Int128)1";
            case "System.UInt128": return "(UInt128)1";
            case "System.Half": return "(Half)1f";
            case "System.Numerics.BFloat16": return "(BFloat16)1f";
            case "System.Numerics.Decimal32": return "Decimal32.One";
            case "System.Numerics.Decimal64": return "Decimal64.One";
            case "System.Numerics.Decimal128": return "Decimal128.One";
            case "System.Char": case "char": return "'a'";
            case "bool": return "false";
            case "object": return "1";
            case "decimal": return "1m";
            case "double": return "1d";
            case "float": return "1f";
            case "int": return "1";
            case "long": return "1L";
            case "uint": return "1u";
            case "ulong": return "1UL";
            case "short": return "(short)1";
            case "ushort": return "(ushort)1";
            case "sbyte": return "(sbyte)1";
            case "byte": return "(byte)1";
            case "nint": return "(nint)1";
            case "nuint": return "(nuint)1";
        }

        if (type is INamedTypeSymbol named && named.IsGenericType)
        {
            var typeArgs = named.Arity > 0
                ? named.TypeArguments
                : named.ContainingType is { Arity: > 0 } outer ? outer.TypeArguments : [];
            var args = typeArgs.Select(FormatTypeName).ToArray();
            return orig switch
            {
                "System.Collections.Generic.IComparer<T>" => args[0] == "int"
                    ? "Comparer<int>.Create(static (a, b) => a < b ? -1 : a > b ? 1 : 0)"
                    : $"Comparer<{args[0]}>.Create(static (_, _) => 0)",
                "System.Collections.Generic.IEqualityComparer<T>" => $"EqualityComparer<{args[0]}>.Default",
                "System.Collections.Immutable.ImmutableArray<T>" => $"ImmutableArray<{args[0]}>.Empty",
                "System.Predicate<T>" => "static _ => true",
                "System.Func<TResult>" => $"static () => default({args[0]})!",
                "System.Func<T, TResult>" => $"static x => default({args[1]})!",
                "System.Func<T1, T2, TResult>" => $"static (a, b) => default({args[2]})!",
                "System.Collections.Generic.IEnumerable<T>" => $"new {args[0]}[] {{ default({args[0]})! }}",
                "System.Collections.Generic.List<T>" => $"new List<{args[0]}> {{ default({args[0]})! }}",
                "System.Numerics.Vector<T>" => $"new Vector<{args[0]}>(1)",
                "System.ReadOnlySpan<T>" => $"new ReadOnlySpan<{args[0]}>(new {args[0]}[2])",
                "System.Span<T>" => $"new Span<{args[0]}>(new {args[0]}[2])",
                "System.ArraySegment<T>" => $"new ArraySegment<{args[0]}>(new {args[0]}[2])",
                _ => $"default({FormatTypeName(type)})!"
            };
        }

        _ = forRuntime;
        return $"default({FormatTypeName(type)})";
    }

    private static string FormatBoundValue(ITypeSymbol targetType, BoundValue val)
    {
        if (targetType.TypeKind == TypeKind.Enum && targetType is INamedTypeSymbol { EnumUnderlyingType: { } underlying })
            return $"({FormatTypeName(targetType)})({FormatBoundValue(underlying, val)})";

        return val.Kind switch
        {
            NumericKind.SByte => $"(sbyte)({val.Integer.ToString(CultureInfo.InvariantCulture)})",
            NumericKind.Byte => $"(byte)({val.Integer.ToString(CultureInfo.InvariantCulture)})",
            NumericKind.Int16 => $"(short)({val.Integer.ToString(CultureInfo.InvariantCulture)})",
            NumericKind.UInt16 => $"(ushort)({val.Integer.ToString(CultureInfo.InvariantCulture)})",
            NumericKind.Int32 => val.Integer == int.MinValue ? "int.MinValue" : val.Integer.ToString(CultureInfo.InvariantCulture),
            NumericKind.UInt32 => val.Integer.ToString(CultureInfo.InvariantCulture) + "u",
            NumericKind.Int64 => val.Integer == long.MinValue ? "long.MinValue" : val.Integer.ToString(CultureInfo.InvariantCulture) + "L",
            NumericKind.UInt64 => val.Integer.ToString(CultureInfo.InvariantCulture) + "UL",
            NumericKind.IntPtr => val.Integer == long.MinValue
                ? "unchecked((nint)long.MinValue)"
                : $"unchecked((nint)({val.Integer.ToString(CultureInfo.InvariantCulture)}L))",
            NumericKind.UIntPtr => $"unchecked((nuint)({val.Integer.ToString(CultureInfo.InvariantCulture)}UL))",
            NumericKind.Char => $"(char)({val.Integer.ToString(CultureInfo.InvariantCulture)})",
            NumericKind.Int128 => val.Integer >= long.MinValue && val.Integer <= long.MaxValue
                ? $"(global::System.Int128)({(val.Integer == long.MinValue ? "long.MinValue" : val.Integer.ToString(CultureInfo.InvariantCulture) + "L")})"
                : $"global::System.Int128.Parse(\"{val.Integer.ToString(CultureInfo.InvariantCulture)}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.UInt128 => val.Integer >= 0 && val.Integer <= ulong.MaxValue
                ? $"(global::System.UInt128)({val.Integer.ToString(CultureInfo.InvariantCulture)}UL)"
                : $"global::System.UInt128.Parse(\"{val.Integer.ToString(CultureInfo.InvariantCulture)}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.BigInteger => val.Integer >= long.MinValue && val.Integer <= long.MaxValue
                ? $"(global::System.Numerics.BigInteger)({(val.Integer == long.MinValue ? "long.MinValue" : val.Integer.ToString(CultureInfo.InvariantCulture) + "L")})"
                : $"global::System.Numerics.BigInteger.Parse(\"{val.Integer.ToString(CultureInfo.InvariantCulture)}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.Decimal => val.DecimalValue.ToString(CultureInfo.InvariantCulture) + "m",
            NumericKind.Single => float.IsNaN(val.FloatValue) ? "float.NaN"
                : float.IsPositiveInfinity(val.FloatValue) ? "float.PositiveInfinity"
                : float.IsNegativeInfinity(val.FloatValue) ? "float.NegativeInfinity"
                : val.FloatValue.ToString("G9", CultureInfo.InvariantCulture) + "f",
            NumericKind.Double => double.IsNaN(val.DoubleValue) ? "double.NaN"
                : double.IsPositiveInfinity(val.DoubleValue) ? "double.PositiveInfinity"
                : double.IsNegativeInfinity(val.DoubleValue) ? "double.NegativeInfinity"
                : val.DoubleValue.ToString("G17", CultureInfo.InvariantCulture) + "d",
            NumericKind.Half => $"global::System.Half.Parse(\"{val.RawLiteral ?? "0"}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.BFloat16 => $"global::System.Numerics.BFloat16.Parse(\"{val.RawLiteral ?? "0"}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.Decimal32 => $"global::System.Numerics.Decimal32.Parse(\"{val.RawLiteral ?? "0"}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.Decimal64 => $"global::System.Numerics.Decimal64.Parse(\"{val.RawLiteral ?? "0"}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            NumericKind.Decimal128 => $"global::System.Numerics.Decimal128.Parse(\"{val.RawLiteral ?? "0"}\", global::System.Globalization.CultureInfo.InvariantCulture)",
            _ => val.Integer.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static string FormatRefModifier(RefKind kind)
    {
        return kind switch
        {
            RefKind.Ref => "ref ",
            RefKind.Out => "out ",
            _ => ""
        };
    }

    private static string FormatTypeName(ITypeSymbol type)
    {
        return type.ToDisplayString(FullTypeFormat);
    }

    private static bool IsInstanceMember(ISymbol symbol)
    {
        return symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor } => false,
            IMethodSymbol m => !m.IsStatic,
            IPropertySymbol p => !p.IsStatic,
            IFieldSymbol f => !f.IsStatic,
            _ => false
        };
    }

    private static string HelperTypesSource()
    {
        return """
               internal sealed class Sub_CollectionBase : CollectionBase
               {
                   public Sub_CollectionBase(int count) { for (var i = 0; i < count; i++) List.Add(i); }
               }

               internal sealed class Sub_KeyedCollection : KeyedCollection<int, int>
               {
                   public Sub_KeyedCollection(IEqualityComparer<int>? comparer, int dictionaryCreationThreshold)
                       : base(comparer, dictionaryCreationThreshold) { }
                   protected override int GetKeyForItem(int item) => item;
               }

               internal sealed class Sub_Encoding : Encoding
               {
                   public Sub_Encoding(int codePage) : base(codePage) { }
                   public Sub_Encoding(int codePage, EncoderFallback? encoderFallback, DecoderFallback? decoderFallback)
                       : base(codePage, encoderFallback, decoderFallback) { }
                   public override int GetByteCount(char[] chars, int index, int count) => count;
                   public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => 0;
                   public override int GetCharCount(byte[] bytes, int index, int count) => count;
                   public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) => 0;
                   public override int GetMaxByteCount(int charCount) => charCount;
                   public override int GetMaxCharCount(int byteCount) => byteCount;
               }
               """;
    }

    private static string RuntimeFactoriesSource()
    {
        return """
               internal static class RuntimeFactories
               {
                   public static ArrayList MakeArrayList(int n) { var r = new ArrayList(); for (var i = 0; i < n; i++) r.Add(i); return r; }
                   public static SortedList MakeSortedList(int n) { var r = new SortedList(); for (var i = 0; i < n; i++) r.Add(i, i); return r; }
                   public static Queue MakeQueue(int n) { var r = new Queue(); for (var i = 0; i < n; i++) r.Enqueue(i); return r; }
                   public static Stack MakeStack(int n) { var r = new Stack(); for (var i = 0; i < n; i++) r.Push(i); return r; }
                   public static List<T> MakeList<T>(int n) { var r = new List<T>(n); for (var i = 0; i < n; i++) r.Add(default!); return r; }
                   public static Queue<T> MakeGenericQueue<T>(int n) { var r = new Queue<T>(n); for (var i = 0; i < n; i++) r.Enqueue(default!); return r; }
                   public static Stack<T> MakeGenericStack<T>(int n) { var r = new Stack<T>(n); for (var i = 0; i < n; i++) r.Push(default!); return r; }
                   public static LinkedList<T> MakeLinkedList<T>(int n) { var r = new LinkedList<T>(); for (var i = 0; i < n; i++) r.AddLast(default(T)!); return r; }
                   public static HashSet<int> MakeHashSet(int n) { var r = new HashSet<int>(); for (var i = 0; i < n; i++) r.Add(i); return r; }
                   public static Dictionary<int, int> MakeDictionary(int n) { var r = new Dictionary<int, int>(); for (var i = 0; i < n; i++) r.Add(i, i); return r; }
                   public static SortedList<int, int> MakeGenericSortedList(int n) { var r = new SortedList<int, int>(); for (var i = 0; i < n; i++) r.Add(i, i); return r; }
                   public static OrderedDictionary<int, int> MakeOrderedDictionary(int n) { var r = new OrderedDictionary<int, int>(); for (var i = 0; i < n; i++) r.Add(i, i); return r; }
                   public static PriorityQueue<int, int> MakePriorityQueue(int n) { var r = new PriorityQueue<int, int>(); for (var i = 0; i < n; i++) r.Enqueue(i, i); return r; }
                   public static ImmutableArray<T>.Builder MakeImmutableArrayBuilder<T>(int n) { var b = ImmutableArray.CreateBuilder<T>(n); for (var i = 0; i < n; i++) b.Add(default!); return b; }
                   public static ImmutableList<T>.Builder MakeImmutableListBuilder<T>(int n) { var b = ImmutableList.CreateBuilder<T>(); for (var i = 0; i < n; i++) b.Add(default!); return b; }
                   public static ImmutableSortedSet<int> MakeImmutableSortedSet(int n) { var b = ImmutableSortedSet.CreateBuilder<int>(); for (var i = 0; i < n; i++) b.Add(i); return b.ToImmutable(); }
               }
               """;
    }
}
