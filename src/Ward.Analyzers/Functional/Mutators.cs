using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Functional;

internal enum MutationOwner
{
    Parameter,
    Field
}

/// <summary>Write operations and the bound framework methods that mutate memory.</summary>
internal static class Mutators
{
    private static readonly ImmutableHashSet<string> InstanceWriters = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        // Lists, sets, dictionaries, ObjectModel collections and immutable builders.
        "Add", "AddRange", "Insert", "InsertRange", "Remove", "RemoveAt", "RemoveAll", "RemoveRange",
        "RemoveWhere", "Clear", "Sort", "Reverse", "SetRange", "Move", "SetAt", "SetValueAtIndex", "TryAdd",
        "UnionWith", "IntersectWith", "ExceptWith", "SymmetricExceptWith", "TrimExcess", "TrimToSize",
        "EnsureCapacity", "Replace", "MoveToImmutable", "DrainToImmutable",
        // Stacks, queues, linked lists and concurrent collections.
        "Push", "PushRange", "Pop", "TryPop", "TryPopRange", "Enqueue", "EnqueueRange", "EnqueueDequeue",
        "Dequeue", "DequeueEnqueue", "TryDequeue", "AddFirst", "AddLast", "AddBefore", "AddAfter",
        "RemoveFirst", "RemoveLast", "TryRemove", "TryTake", "Take", "TryUpdate", "AddOrUpdate", "GetOrAdd",
        "CompleteAdding",
        // BitArray, Array, Span and StringBuilder.
        "Set", "SetAll", "And", "Or", "Xor", "Not", "LeftShift", "RightShift", "SetValue",
        "Fill", "Append", "AppendLine", "AppendFormat", "AppendJoin",
        // The protected members through which Collection<T>, ObservableCollection<T> and KeyedCollection<TKey, TItem>
        // change their items, callable from a derived type.
        "ClearItems", "InsertItem", "RemoveItem", "SetItem", "MoveItem", "ChangeItemKey");

    // An enumerator's own position, which Current reads.
    private static readonly ImmutableHashSet<string> EnumeratorSteps = ImmutableHashSet.Create(StringComparer.Ordinal, "MoveNext", "Reset");

    private static readonly ImmutableArray<OperationKind> WriteKinds =
    [
        OperationKind.SimpleAssignment,
        OperationKind.CompoundAssignment,
        OperationKind.CoalesceAssignment,
        OperationKind.DeconstructionAssignment,
        OperationKind.EventAssignment,
        OperationKind.Increment,
        OperationKind.Decrement,
        OperationKind.Argument,
        OperationKind.Invocation,
        OperationKind.PropertyReference
    ];

    public static void Register(AnalysisContext context, DiagnosticDescriptor rule, MutationOwner owner)
    {
        context.RegisterCompilationStartAction(compilationStart =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(compilationStart.Compilation))
                return;

            compilationStart.RegisterOperationBlockStartAction(start =>
            {
                if (!CoreScope.IsInCore(start.OwningSymbol))
                    return;

                var aliases = new LocalAliases(start.OperationBlocks, start.CancellationToken);
                var roots = new MutationRoots(aliases, owner, start.OwningSymbol, start.OperationBlocks, start.CancellationToken);
                start.RegisterOperationAction(operation => Analyze(operation, rule, owner, roots), WriteKinds);
            });
        });
    }

    private static void Analyze(OperationAnalysisContext context, DiagnosticDescriptor rule, MutationOwner owner,
        MutationRoots roots)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        switch (context.Operation)
        {
            case IAssignmentOperation assignment:
                CheckTarget(assignment.Target, assignment is ISimpleAssignmentOperation { IsRef: true });
                break;
            case IIncrementOrDecrementOperation increment:
                CheckTarget(increment.Target, false);
                break;
            case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument:
                CheckTarget(argument.Value, false);
                break;
            case IEventAssignmentOperation eventAssignment:
                CheckEvent(eventAssignment.EventReference);
                break;
            case IInvocationOperation { Syntax: InvocationExpressionSyntax syntax } invocation:
                var token = NameOf(syntax.Expression);
                if (token.RawKind != 0)
                    foreach (var destination in WrittenValues(invocation))
                    {
                        if (roots.Value(destination).Symbol is not { } root)
                            continue;

                        context.ReportDiagnostic(Diagnostic.Create(rule, token.GetLocation(), root.Name));
                        break;
                    }

                break;
            case IPropertyReferenceOperation reference when !IsWriteTarget(reference):
                // A getter whose row writes its receiver, as Lazy<T>.Value creates the value once.
                var name = NameOf(reference.Syntax);
                if (name.RawKind != 0)
                    foreach (var destination in EffectTargets(reference))
                    {
                        if (roots.Value(destination).Symbol is not { } root)
                            continue;

                        context.ReportDiagnostic(Diagnostic.Create(rule, name.GetLocation(), root.Name));
                        break;
                    }

                break;
        }

        void CheckTarget(IOperation target, bool rebind)
        {
            target = LocalAliases.UnwrapDeclaration(target);
            if (target is ITupleOperation tuple)
            {
                foreach (var element in tuple.Elements)
                    CheckTarget(element, false);

                return;
            }

            var match = roots.Target(target, rebind);
            if (match.Symbol is { } root)
                context.ReportDiagnostic(Diagnostic.Create(rule, TargetLocation(target, match.Start), root.Name));
        }

        void CheckEvent(IOperation target)
        {
            var match = roots.Event(target);
            if (match.Symbol is not { } root)
                return;

            var name = NameOf(target.Syntax);
            var location = owner == MutationOwner.Field && name.RawKind != 0
                ? name.GetLocation()
                : TargetLocation(target, match.Start);
            context.ReportDiagnostic(Diagnostic.Create(rule, location, root.Name));
        }
    }

    private static Location TargetLocation(IOperation target, int start)
    {
        var syntax = target.Syntax;
        while (syntax.Parent is ParenthesizedExpressionSyntax parenthesized)
            syntax = parenthesized;

        return Location.Create(syntax.SyntaxTree, TextSpan.FromBounds(Math.Min(start, syntax.SpanStart), syntax.Span.End));
    }

    private static SyntaxToken NameOf(SyntaxNode syntax)
    {
        return syntax switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier,
            SimpleNameSyntax simple => simple.Identifier,
            ParenthesizedExpressionSyntax parentheses => NameOf(parentheses.Expression),
            _ => default
        };
    }

    public static IEnumerable<IOperation> WrittenValues(IInvocationOperation invocation)
    {
        foreach (var target in EffectTargets(invocation))
            yield return target;

        var method = invocation.TargetMethod;
        if (method.Name is "CopyTo" or "TryCopyTo")
        {
            if (CopyDestination(invocation) is { } destination)
                yield return destination;

            yield break;
        }

        if ((IsInstanceWriter(method) || IsCollectionExtensionWriter(method) || IsEnumeratorStep(method))
            && CallReceiver(invocation) is { } receiver)
            yield return receiver;

        foreach (var argument in invocation.Arguments)
            if (argument.Parameter is { } parameter && IsStaticWriter(method, parameter))
                yield return argument.Value;
    }

    /// <summary>
    ///     The storage that the <c>effect</c> classes of a member table row name for one use (docs/model/purity.md): the
    ///     receiver for <c>this</c>, and the argument of each named parameter passed by value. A <c>ref</c> or <c>out</c>
    ///     argument is a write of its own form, and <c>global</c> state is WD8102's.
    /// </summary>
    private static IEnumerable<IOperation> EffectTargets(IOperation operation)
    {
        foreach (var use in MemberUses.Of(operation))
            foreach (var target in use.Row.EffectTargets)
                if (target != MemberRow.Global && (target == MemberRow.Receiver || PassedByValue(use.Member, target))
                                               && use.Value(target) is { } value)
                    yield return value;
    }

    private static bool PassedByValue(ISymbol member, string name)
    {
        var parameters = member switch
        {
            IMethodSymbol method => method.Parameters,
            IPropertySymbol property => property.Parameters,
            _ => []
        };
        foreach (var parameter in parameters)
            if (parameter.Name == name)
                return parameter.RefKind == RefKind.None;

        return false;
    }

    /// <summary>True when the table names storage that a use of <paramref name="method" /> writes.</summary>
    private static bool HasEffectTarget(IMethodSymbol method)
    {
        return MemberTable.Find(method.AssociatedExtensionImplementation ?? method) is { } row
               && row.EffectTargets.Any(static target => target != MemberRow.Global);
    }

    // The target of an assignment, an increment or a deconstruction; an element of a tuple that is only read, as in
    // (lazy.Value, 0), is a read.
    private static bool IsWriteTarget(IOperation reference)
    {
        var current = reference;
        while (current.Parent is ITupleOperation tuple)
            current = tuple;

        return current.Parent switch
        {
            IDeconstructionAssignmentOperation deconstruction => current != reference && deconstruction.Target == current,
            IAssignmentOperation assignment => current == reference && assignment.Target == reference,
            IIncrementOrDecrementOperation => current == reference,
            _ => false
        };
    }

    /// <summary>True when a call of <paramref name="method" /> writes its receiver or an argument, as in a method group.</summary>
    public static bool IsMutatingMember(IMethodSymbol method)
    {
        method = method.ReducedFrom ?? method;
        if (HasEffectTarget(method))
            return true;

        if (method.Name is "CopyTo" or "TryCopyTo" || IsInstanceWriter(method) || IsCollectionExtensionWriter(method)
            || IsEnumeratorStep(method))
            return true;

        foreach (var parameter in method.Parameters)
            if (IsStaticWriter(method, parameter))
                return true;

        return false;
    }

    /// <summary>
    ///     True when a call of <paramref name="method" /> changes the storage of a struct receiver itself: MoveNext and
    ///     Reset of a System enumerator, and an instance writer of a System collection struct. A span, memory,
    ///     <c>ArraySegment&lt;T&gt;</c> or alternate lookup writes storage it refers to, not its own, and does not count.
    ///     WD8201 and WD8701 read such a call as a write of the receiver.
    /// </summary>
    public static bool WritesStructReceiver(IMethodSymbol method)
    {
        method = method.ReducedFrom ?? method;
        return method.ContainingType is { IsValueType: true } type && !IsView(type) && !IsSystemType(type, "ArraySegment", 1)
               && !IsAlternateLookup(type)
               && (IsEnumeratorStep(method) || IsInstanceWriter(method));
    }

    /// <summary>
    ///     The collection that a new wrapper shares its storage with: the collection of a <c>Collection&lt;T&gt;</c> or of
    ///     a read-only view in <c>System.Collections.ObjectModel</c>, the array of an <c>ArraySegment&lt;T&gt;</c>, a
    ///     span or a memory, and the builder of a <c>StringBuilder.AppendInterpolatedStringHandler</c>. Null for any other
    ///     creation, whose object starts fresh.
    /// </summary>
    public static IOperation? WrappedStorage(IObjectCreationOperation creation)
    {
        if (creation.Arguments.IsEmpty || creation.Type is not INamedTypeSymbol type)
            return null;

        // The handler that StringBuilder.Append($"...") builds appends to the builder it was created over.
        if (IsBuilderHandler(type))
            foreach (var argument in creation.Arguments)
                if (argument.Parameter is { Name: "stringBuilder", RefKind: RefKind.None })
                    return argument.Value;

        var first = creation.Arguments[0];
        var wraps = IsCollectionsChild(type.ContainingNamespace, "ObjectModel")
                    && type is { ContainingType: null, Name: "Collection" or "ReadOnlyCollection" or "ReadOnlyDictionary" or "ReadOnlySet"
                        or "ReadOnlyObservableCollection" }
                    || (IsView(type) || IsSystemType(type, "ArraySegment", 1))
                    && first.Parameter is { RefKind: RefKind.None, Type: IArrayTypeSymbol };
        return wraps ? first.Value : null;
    }

    private static IOperation? CopyDestination(IInvocationOperation invocation)
    {
        IOperation? soleCandidate = null;
        var candidates = 0;
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not { } parameter
                || (parameter.Ordinal == 0 && invocation.TargetMethod.IsExtensionMethod && invocation.Instance is null)
                || parameter.Name is "source" or "sourceArray" or "src"
                || !(MayBeReference(parameter.Type) || IsMutableView(parameter.Type)))
                continue;

            if (parameter.Name is "destination" or "destinationArray" or "destinationSpan" or "destinationBuffer"
                or "array" or "buffer" or "target" or "dst")
                return argument.Value;

            soleCandidate = argument.Value;
            candidates++;
        }

        return candidates == 1 ? soleCandidate : null;
    }

    private static bool IsInstanceWriter(IMethodSymbol method)
    {
        return !method.IsStatic
               && InstanceWriters.Contains(method.Name)
               && (method.Name != "Reverse" || method.ReturnsVoid)
               && IsMutableReceiver(method.ContainingType);
    }

    // MoveNext and Reset of a System enumerator: a type that implements IEnumerator, or a nested Enumerator type.
    private static bool IsEnumeratorStep(IMethodSymbol method)
    {
        if (method.IsStatic || !EnumeratorSteps.Contains(method.Name) || !SystemTypes.IsDeclaredInSystem(method.ContainingType))
            return false;

        var type = method.ContainingType;
        if (type is { Name: "Enumerator", ContainingType: not null } || IsNonGenericEnumerator(type))
            return true;

        foreach (var implemented in type.AllInterfaces)
            if (IsNonGenericEnumerator(implemented))
                return true;

        return false;

        static bool IsNonGenericEnumerator(INamedTypeSymbol candidate)
        {
            return candidate is { Name: "IEnumerator", Arity: 0, ContainingType: null } && IsCollectionsNamespace(candidate.ContainingNamespace);
        }
    }

    private static bool IsCollectionExtensionWriter(IMethodSymbol method)
    {
        return method is
               {
                   IsExtensionMethod: true, Name: "TryAdd" or "Remove",
                   ContainingType: { Name: "CollectionExtensions", ContainingType: null }
               }
               && IsCollectionsChild(method.ContainingType.ContainingNamespace, "Generic");
    }

    private static bool IsStaticWriter(IMethodSymbol method, IParameterSymbol parameter)
    {
        if (!method.IsStatic)
            return false;

        var type = method.ContainingType;
        if (type.SpecialType == SpecialType.System_Array)
            return method.Name switch
            {
                "Sort" => parameter.Name is "array" or "keys" or "items",
                "Reverse" or "Clear" or "Fill" => parameter.Name == "array",
                "Copy" or "ConstrainedCopy" => parameter.Name == "destinationArray",
                _ => false
            };

        if (IsSystemType(type, "Buffer"))
            return method.Name switch
            {
                "BlockCopy" => parameter.Name == "dst",
                "MemoryCopy" => parameter.Name == "destination",
                "SetByte" => parameter.Name == "array",
                _ => false
            };

        if (type is
            {
                Name: "CollectionsMarshal", ContainingType: null,
                ContainingNamespace: { Name: "InteropServices", ContainingNamespace: { Name: "Runtime" } runtime }
            }
            && SystemTypes.IsSystemNamespace(runtime.ContainingNamespace))
            return method.Name == "SetCount" && parameter.Name == "list";

        return IsSystemType(type, "MemoryExtensions")
               && method.Name is "Sort" or "Reverse" or "Fill" or "Clear" or "Replace" or "ReplaceAny" or "ReplaceAnyExcept"
               && IsMutableView(parameter.Type)
               && parameter.Name is not "source";
    }

    private static bool IsMutableReceiver(INamedTypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_Array || IsStringBuilder(type) || IsSystemType(type, "Span", 1))
            return true;

        return CollectionBranch(type) switch
        {
            "Immutable" or "Frozen" => IsNestedBuilder(type),
            not null => true,
            _ => false
        };
    }

    private static string? CollectionBranch(ITypeSymbol type)
    {
        INamespaceSymbol? child = null;
        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
        {
            if (IsCollectionsNamespace(ns))
                return child?.Name ?? "";

            child = ns;
        }

        return null;
    }

    public static bool IsCollectionsNamespace(INamespaceSymbol? ns)
    {
        return ns is
        {
            Name: "Collections",
            ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
        };
    }

    public static bool IsCollectionsChild(INamespaceSymbol? ns, string name)
    {
        return ns?.Name == name && IsCollectionsNamespace(ns.ContainingNamespace);
    }

    public static bool IsNestedBuilder(ITypeSymbol type) => type is { Name: "Builder", ContainingType: not null };

    /// <summary>
    ///     <c>StringBuilder.AppendInterpolatedStringHandler</c>, a struct that holds the builder it appends to, so a copy
    ///     of it still appends there.
    /// </summary>
    public static bool IsBuilderHandler(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol { Name: "AppendInterpolatedStringHandler", ContainingType: { } builder } && IsStringBuilder(builder);
    }

    public static bool IsStringBuilder(ITypeSymbol type)
    {
        return type is
        {
            Name: "StringBuilder",
            ContainingType: null,
            ContainingNamespace:
            {
                Name: "Text",
                ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
            }
        };
    }

    public static bool IsSystemType(ITypeSymbol? type, string name, int arity = 0)
    {
        return type is INamedTypeSymbol
               {
                   ContainingType: null,
                   ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true }
               } named
               && named.Name == name && named.Arity == arity;
    }

    private static bool IsMutableView(ITypeSymbol? type)
    {
        return IsSystemType(type, "Span", 1) || IsSystemType(type, "Memory", 1);
    }

    public static bool IsView(ITypeSymbol? type)
    {
        return IsMutableView(type) || IsSystemType(type, "ReadOnlySpan", 1) || IsSystemType(type, "ReadOnlyMemory", 1);
    }

    public static bool MayBeReference(ITypeSymbol? type)
    {
        return type is { IsValueType: false, TypeKind: not (TypeKind.Pointer or TypeKind.FunctionPointer or TypeKind.Error) };
    }

    public static IOperation? CallReceiver(IInvocationOperation invocation)
    {
        if (invocation.Instance is { } instance)
            return instance;

        if (invocation.TargetMethod.IsExtensionMethod)
            foreach (var argument in invocation.Arguments)
                if (argument.Parameter?.Ordinal == 0)
                    return argument.Value;

        return null;
    }

    /// <summary>
    ///     The receiver whose storage the result of <paramref name="invocation" /> reads and writes: a slice of a span,
    ///     memory or <c>ArraySegment&lt;T&gt;</c>, <c>AsSpan</c> and <c>AsMemory</c>, and the views that System collections
    ///     hand out over themselves (<c>SortedSet&lt;T&gt;.GetViewBetween</c>, <c>GetAlternateLookup</c>,
    ///     <c>AsReadOnly</c>). Null for any other call.
    /// </summary>
    public static IOperation? ViewReceiver(IInvocationOperation invocation)
    {
        var method = invocation.TargetMethod.ReducedFrom ?? invocation.TargetMethod;
        if (method.Name == "Slice" && (IsView(method.ContainingType) || IsSystemType(method.ContainingType, "ArraySegment", 1)))
            return invocation.Instance;

        if (method.Name is "AsSpan" or "AsMemory" && IsView(invocation.Type) && IsSystemType(method.ContainingType, "MemoryExtensions"))
            return CallReceiver(invocation);

        if (!IsCollectionView(method))
            return null;

        // Array.AsReadOnly(array) takes its receiver as the first argument.
        return CallReceiver(invocation)
               ?? (method.IsStatic && !invocation.Arguments.IsEmpty ? invocation.Arguments[0].Value : null);
    }

    /// <summary>A member of a System collection type, or of <c>System.Array</c>, that returns a view over its receiver.</summary>
    public static bool IsCollectionView(IMethodSymbol method)
    {
        var type = method.ContainingType;
        return method.Name switch
        {
            "GetViewBetween" => type is { Name: "SortedSet", Arity: 1 } && IsCollectionsChild(type.ContainingNamespace, "Generic"),
            "GetAlternateLookup" or "TryGetAlternateLookup" => CollectionBranch(type) is not null,
            "AsReadOnly" => type.SpecialType == SpecialType.System_Array || CollectionBranch(type) is not null,
            _ => false
        };
    }

    /// <summary>
    ///     The struct that <c>GetAlternateLookup</c> returns. It holds its collection, and its <c>Add</c>, <c>Remove</c>
    ///     and indexer change that collection.
    /// </summary>
    public static bool IsAlternateLookup(ITypeSymbol? type)
    {
        return type is { Name: "AlternateLookup", ContainingType: { } owner } && CollectionBranch(owner) is not null;
    }

    /// <summary>
    ///     A collection call that returns or writes one of its elements whose type is a reference, or a struct that
    ///     carries one.
    /// </summary>
    public static IOperation? ElementReceiver(IInvocationOperation invocation, ITypeSymbol? element)
    {
        if (element is null || !(MayBeReference(element) || element is { IsValueType: true, IsUnmanagedType: false })
                            || CallReceiver(invocation) is not { } receiver)
            return null;

        // LinkedList<T>.Find and FindLast hand out the node that the list holds.
        if (invocation.TargetMethod is { Name: "Find" or "FindLast", IsStatic: false, ContainingType: { Name: "LinkedList", Arity: 1 } list }
            && IsCollectionsChild(list.ContainingNamespace, "Generic"))
            return receiver;

        var original = receiver;
        while (receiver is IConversionOperation { Conversion.IsUserDefined: false } conversion)
            receiver = conversion.Operand;

        return IsElement(receiver.Type, element) || IsElement(original.Type, element) ? original : null;
    }

    private static bool IsElement(ITypeSymbol? collection, ITypeSymbol element)
    {
        if (collection is null)
            return false;

        if (collection is IArrayTypeSymbol array)
            return SymbolEqualityComparer.Default.Equals(array.ElementType, element);

        if (collection is INamedTypeSymbol named && MatchesElement(named, element))
            return true;

        foreach (var implemented in collection.AllInterfaces)
            if (MatchesElement(implemented, element))
                return true;

        return false;
    }

    private static bool MatchesElement(INamedTypeSymbol collection, ITypeSymbol element)
    {
        if (collection.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
            || (collection.Arity == 1 && IsView(collection)))
            return SymbolEqualityComparer.Default.Equals(collection.TypeArguments[0], element);

        return collection is { Arity: 2, TypeKind: TypeKind.Interface, ContainingType: null }
               && (collection.Name is "IDictionary" or "IReadOnlyDictionary"
                   && IsCollectionsChild(collection.ContainingNamespace, "Generic")
                   || collection.Name == "IImmutableDictionary"
                   && IsCollectionsChild(collection.ContainingNamespace, "Immutable"))
               && SymbolEqualityComparer.Default.Equals(collection.TypeArguments[1], element);
    }

    public static bool IsPrintMembersParameter(IParameterSymbol parameter)
    {
        return IsStringBuilder(parameter.Type)
               && parameter.ContainingSymbol is IMethodSymbol
               {
                   Name: "PrintMembers", IsStatic: false, Parameters.Length: 1,
                   ReturnType.SpecialType: SpecialType.System_Boolean, ContainingType.IsRecord: true
               };
    }
}
