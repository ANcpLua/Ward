using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     Resolves writes and the local aliases they reach within one operation block. A trace walks from the written
///     storage back to where it came from. It is in one of two modes: the current value is the written object itself,
///     or the written object is held inside the current value (an element, a field's object, a captured argument).
/// </summary>
internal sealed class MutationRoots(
    LocalAliases aliases, MutationOwner owner, ISymbol containingSymbol, ImmutableArray<IOperation> blocks,
    CancellationToken cancellationToken)
{
    private readonly object _gate = new();
    private Dictionary<ISymbol, List<LocalAliases.Source>>? _constructionValues;
    private List<LocalAliases.Source>? _thisValues;
    private HashSet<ISymbol>? _constructing;
    private bool _constructingThis;
    private Dictionary<LocalRead, Match>? _resolved;
    private Dictionary<ILocalSymbol, bool>? _acyclicLocals;
    private Dictionary<IOperation, bool>? _acyclicValues;
    private HashSet<LocalRead>? _active;
    private Dictionary<IMethodSymbol, List<IOperation>>? _localFunctionUses;
    private Dictionary<(IOperation Input, Hold Held, bool Late), Match>? _inputs;

    // The write being resolved runs in a lambda, or in a local function that can run after the constructor or
    // initializer that holds it returned. Construction does not cover it.
    private bool _late;

    // A cycle can preserve an alias, provided an assignment in the cycle establishes a root and
    // no assignment leaves it. A root in construction is also a known source, exempt from reporting.
    public readonly struct Match(ISymbol? symbol, int start)
    {
        public ISymbol? Symbol { get; } = symbol;
        public int Start { get; } = start;
        public bool Known { get; } = true;

        public Match Include(Match alternative)
        {
            return Symbol is not null || !alternative.Known ? this : alternative;
        }
    }

    public Match Value(IOperation value)
    {
        lock (_gate)
        {
            Begin(value);
            return Trace(value, value.Syntax.SpanStart, false, [], true, default);
        }
    }

    public Match Target(IOperation target, bool rebind)
    {
        // Changing only the parameter's own slot is covered by the signature rule for ref or out.
        if (target is IParameterReferenceOperation || (rebind && (owner == MutationOwner.Field || target is ILocalReferenceOperation)))
            return default;

        lock (_gate)
        {
            Begin(target);

            // this = ..., or ref this handed to a call, replaces a struct after its construction.
            if (target is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type: { IsValueType: true } self })
                return owner == MutationOwner.Field && !BuildsThis(self) ? new Match(self, target.Syntax.SpanStart) : default;

            // The field keyword writes the backing field of its property. Its own set accessor is WD8202's, its own
            // init accessor is construction; anywhere else, such as a getter, it changes state after construction.
            if (owner == MutationOwner.Field
                && target is IFieldReferenceOperation { Field.AssociatedSymbol: IPropertySymbol property } backing
                && IsOwnMember(backing.Field, backing.Instance) && !InOwnSetter(property))
                return new Match(property, target.Syntax.SpanStart);

            return Storage(target, target.Syntax.SpanStart, true, rebind);
        }
    }

    public Match Event(IOperation target)
    {
        lock (_gate)
        {
            Begin(target);
            if (target is IEventReferenceOperation evt
                && owner == MutationOwner.Field && IsOwnMember(evt.Event, evt.Instance))
                return FieldMatch(evt.Event, target.Syntax.SpanStart);
        }

        return Target(target, false);
    }

    // Called under the gate before each write is resolved.
    private void Begin(IOperation write)
    {
        _late = RunsLater(write);
    }

    private Match Storage(IOperation? target, int start, bool widen, bool rebind = false)
    {
        return target switch
        {
            ILocalReferenceOperation { Local.IsRef: true } local => ReadLocal(local.Local, start, false, [], true, default),
            IParameterReferenceOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } parameter
                when owner == MutationOwner.Parameter => new Match(parameter.Parameter, start),
            IConditionalOperation { IsRef: true } conditional =>
                Storage(conditional.WhenTrue, start, widen, rebind)
                    .Include(Storage(conditional.WhenFalse, start, widen, rebind)),
            IParenthesizedOperation parentheses => Storage(parentheses.Operand, start, widen, rebind),
            IInvocationOperation invocation when invocation.TargetMethod.RefKind != RefKind.None =>
                Trace(Mutators.CallReceiver(invocation), start, true, [], widen, default),
            null => default,
            _ => Slot(target, start, widen, rebind)
        };
    }

    // A slot of an object: a field, property, element or indexer. Replacing the target's slot does not follow
    // the reference that was in that slot.
    private Match Slot(IOperation target, int start, bool widen, bool rebind)
    {
        var receiver = ReceiverOfRead(target);
        if (Unwrap(receiver) is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type: { } self }
            && !ReturnsByRef(target))
            // An own field or property of this object is left to the field and setter rules. A slot that a System
            // base type declares, such as the indexer of List<T>, is state the base constructor built.
            return owner == MutationOwner.Field && DeclaredInSystem(target) && !self.IsValueType ? new Match(self, start) : default;

        return Trace(receiver, start, !rebind && ReturnsByRef(target), [], widen, default);
    }

    private Match Trace(IOperation? value, int start, bool shared, ImmutableArray<LocalAliases.Read> reads, bool widen, Hold held)
    {
        while (value is not null)
        {
            switch (value)
            {
                case ILocalReferenceOperation local:
                    return ReadLocal(local.Local, start, shared, reads, false, held);
                case IConversionOperation tuples when IsTupleConversion(tuples) && !KeepsSelectedElement(tuples, reads):
                    return default;
                case IParenthesizedOperation or IConversionOperation or IConditionalAccessOperation:
                    value = ValueSource(value);
                    continue;
                case IConditionalOperation conditional:
                    return Trace(conditional.WhenTrue, start, shared, reads, widen, held)
                        .Include(Trace(conditional.WhenFalse, start, shared, reads, widen, held));
                case ICoalesceOperation coalesce:
                    return Trace(coalesce.Value, start, shared, reads, widen, held)
                        .Include(Trace(coalesce.WhenNull, start, shared, reads, widen, held));
                case ISwitchExpressionOperation expression:
                    var result = default(Match);
                    foreach (var arm in expression.Arms)
                    {
                        result = result.Include(Trace(arm.Value, start, shared, reads, widen, held));
                        if (result.Symbol is not null)
                            break;
                    }

                    return result;
                case ITupleOperation tuple when !reads.IsEmpty && reads[0].TupleIndex >= 0
                                                && reads[0].TupleIndex < tuple.Elements.Length:
                    value = tuple.Elements[reads[0].TupleIndex];
                    reads = reads.RemoveAt(0);
                    continue;
                case IConditionalAccessInstanceOperation instance:
                    if (EnclosingAccess(instance) is not { } enclosing)
                        return default;

                    if (widen)
                        start = Math.Min(start, enclosing.Syntax.SpanStart);
                    value = enclosing.Operation;
                    continue;
            }

            shared |= SharesStorage(value.Type) || ReturnsByRef(value);
            switch (value)
            {
                case IParameterReferenceOperation { Parameter: var parameter }:
                    return owner == MutationOwner.Parameter
                           && !Mutators.IsPrintMembersParameter(parameter)
                           && (shared || SharesProjectedValue(reads) || parameter.RefKind is RefKind.Ref or RefKind.Out)
                        ? new Match(parameter, start) : default;
                case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type: { } self }:
                    return This(self, start, widen, held.Inside);
                case IFieldReferenceOperation field
                    when IsOwnMember(field.Field, field.Instance) && IsConstruction(field.Field):
                    return Constructed(field.Field, start, shared, reads, widen, held);
                case IPropertyReferenceOperation property
                    when IsOwnMember(property.Property, property.Instance) && HasBackingField(property.Property)
                        && IsConstruction(property.Property):
                    return Constructed(property.Property, start, shared, reads, widen, held);
                case IFieldReferenceOperation field
                    when owner == MutationOwner.Field && IsOwnMember(field.Field, field.Instance):
                    return shared || SharesProjectedValue(reads) ? new Match(Shown(field.Field), start) : default;
                case IPropertyReferenceOperation property
                    when owner == MutationOwner.Field && IsOwnMember(property.Property, property.Instance)
                        && HasBackingField(property.Property):
                    return shared || SharesProjectedValue(reads) ? new Match(property.Property, start) : default;
                case IFieldReferenceOperation { Instance: { } instance } field
                    when LocalAliases.GetTupleIndex(field.Field) is >= 0 and var tupleIndex:
                    reads = reads.Insert(0, new LocalAliases.Read(field.Type, tupleIndex));
                    value = instance;
                    continue;
                case IInvocationOperation invocation:
                    if (Mutators.ViewReceiver(invocation) is { } viewed)
                    {
                        value = viewed;
                        held = new Hold(held.Inside, null);
                        continue;
                    }

                    if (Mutators.ElementReceiver(invocation, invocation.Type) is { } container)
                    {
                        value = container;
                        held = Hold.Anywhere;
                        continue;
                    }

                    // A source method or a delegate can return what it receives, or something held inside it. A
                    // framework call starts a fresh object, and what is read out of it can be what the call received.
                    if (MayReturnInputs(invocation.TargetMethod) || held.Inside && MayHoldReferences(invocation.Type))
                        return Inputs(CallInputs(invocation), start, widen);

                    return default;
                case IObjectCreationOperation creation when !held.Inside && Mutators.WrappedStorage(creation) is { } wrapped:
                    value = wrapped;
                    continue;
                case IObjectCreationOperation or IArrayCreationOperation or ICollectionExpressionOperation
                    or IAnonymousObjectCreationOperation or IWithOperation or ITupleOperation:
                    // A new object is fresh. What it holds is what its creation received.
                    return held.Inside && MayHoldReferences(value.Type) ? Inputs(HeldValues(value, held.Member), start, widen) : default;
                default:
                    var receiver = ReceiverOfRead(value);
                    if (receiver is null)
                        return default;

                    // A reference read from the receiver points to an object that the receiver holds.
                    held = new Hold(held.Inside || Mutators.MayBeReference(value.Type), MemberRead(value));
                    value = receiver;
                    continue;
            }
        }

        return default;
    }

    // The values a call or creation received: each can be the written object itself or hold it. The receiver this
    // of a source member is followed only to what it holds, since the member hands out the object's state.
    private Match Inputs(IEnumerable<Input> inputs, int start, bool widen)
    {
        var result = default(Match);
        foreach (var input in inputs)
        {
            if (!CanHold(input.Value.Type))
                continue;

            if (Unwrap(input.Value) is not IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance })
                result = result.Include(TraceInput(input.Value, start, widen, default));
            if (result.Symbol is null)
                result = result.Include(TraceInput(input.Value, start, widen, new Hold(true, input.Member)));
            if (result.Symbol is not null)
                break;
        }

        return result;
    }

    // Each input is traced in both modes, so a chain of calls would be traced once per path through it. Outside a
    // cycle or a construction in progress, the answer for an input depends only on the input and the mode.
    private Match TraceInput(IOperation input, int start, bool widen, Hold held)
    {
        if (_active is { Count: > 0 } || _constructing is { Count: > 0 } || _constructingThis)
            return Trace(input, start, true, [], widen, held);

        var known = _inputs ??= [];
        var key = (input, held, _late);
        if (!known.TryGetValue(key, out var match))
        {
            match = Trace(input, 0, true, [], false, held);
            known.Add(key, match);
        }

        return match.Known ? new Match(match.Symbol, start) : default;
    }

    // A value a call or creation received, and the member of that value that holds the written object, if known.
    private readonly struct Input(IOperation value, ISymbol? member = null)
    {
        public IOperation Value { get; } = value;
        public ISymbol? Member { get; } = member;
    }

    // The receiver and the arguments a call reads. A delegate's own target and captures are left to the author.
    private static IEnumerable<Input> CallInputs(IInvocationOperation invocation)
    {
        if (invocation.Instance is { } instance && invocation.TargetMethod.MethodKind != MethodKind.DelegateInvoke)
            yield return new Input(instance);

        foreach (var argument in invocation.Arguments)
            if (argument.Parameter?.RefKind != RefKind.Out)
                yield return new Input(argument.Value);
    }

    // What a new object holds after its creation: constructor arguments, initializer values, elements. When the
    // written object was read through a member that an initializer assigns, that assignment is what it holds; a
    // with expression copies every other member from its operand.
    private static IEnumerable<Input> HeldValues(IOperation creation, ISymbol? member)
    {
        switch (creation)
        {
            case IObjectCreationOperation objectCreation:
                if (objectCreation.Initializer is { } initializer && Assigned(initializer, member) is { } assigned)
                {
                    yield return new Input(assigned);
                    yield break;
                }

                foreach (var argument in objectCreation.Arguments)
                    yield return new Input(argument.Value);
                if (objectCreation.Initializer is { } values)
                    foreach (var value in InitializerValues(values))
                        yield return new Input(value);
                break;
            case IAnonymousObjectCreationOperation anonymous:
                foreach (var part in anonymous.Initializers)
                    if (part is ISimpleAssignmentOperation assignment && (member is null || SameMember(assignment.Target, member)))
                        yield return new Input(assignment.Value);
                break;
            case IArrayCreationOperation { Initializer: { } elements }:
                foreach (var value in ArrayValues(elements))
                    yield return new Input(value);
                break;
            case ICollectionExpressionOperation collection:
                foreach (var argument in collection.ConstructArguments)
                    yield return new Input(argument);
                foreach (var element in collection.Elements)
                    yield return new Input(element is ISpreadOperation spread ? spread.Operand : element);
                break;
            case IWithOperation with:
                if (with.Initializer is { } changes && Assigned(changes, member) is { } changed)
                {
                    yield return new Input(changed);
                    yield break;
                }

                yield return new Input(with.Operand, member);
                if (member is null && with.Initializer is { } members)
                    foreach (var value in InitializerValues(members))
                        yield return new Input(value);
                break;
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements)
                    yield return new Input(element);
                break;
        }
    }

    // The value an object initializer assigns to the member, or null.
    private static IOperation? Assigned(IObjectOrCollectionInitializerOperation initializer, ISymbol? member)
    {
        if (member is null)
            return null;

        IOperation? found = null;
        foreach (var part in initializer.Initializers)
            if (part is ISimpleAssignmentOperation assignment && SameMember(assignment.Target, member))
                found = assignment.Value;

        return found;
    }

    private static bool SameMember(IOperation target, ISymbol member)
    {
        return MemberRead(target) is { } assigned
               && SymbolEqualityComparer.Default.Equals(assigned.OriginalDefinition, member.OriginalDefinition);
    }

    // The field or property that a read names, or null for an element, an indexer or anything else.
    private static ISymbol? MemberRead(IOperation operation)
    {
        return operation switch
        {
            IFieldReferenceOperation field => field.Field,
            IPropertyReferenceOperation { Arguments.IsEmpty: true } property => property.Property,
            _ => null
        };
    }

    private static IEnumerable<IOperation> InitializerValues(IObjectOrCollectionInitializerOperation initializer)
    {
        foreach (var part in initializer.Initializers)
            switch (part)
            {
                case IMemberInitializerOperation { Initializer: var nested }:
                    foreach (var value in InitializerValues(nested))
                        yield return value;
                    break;
                case ISimpleAssignmentOperation assignment:
                    yield return assignment.Value;
                    break;
                case IInvocationOperation add:
                    foreach (var argument in add.Arguments)
                        yield return argument.Value;
                    break;
            }
    }

    private static IEnumerable<IOperation> ArrayValues(IArrayInitializerOperation initializer)
    {
        foreach (var element in initializer.ElementValues)
            if (element is IArrayInitializerOperation nested)
                foreach (var value in ArrayValues(nested))
                    yield return value;
            else
                yield return element;
    }

    private Match ReadLocal(
        ILocalSymbol local, int start, bool shared, ImmutableArray<LocalAliases.Read> reads, bool storage, Hold held)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // A by-value copy has its own slots. A reference or view carried by the copy can still reach the source.
        if (!local.IsRef && !shared && !SharesStorage(local.Type) && !SharesProjectedValue(reads))
            return default;

        reads = Pending(local.Type, reads);
        var read = new LocalRead(local, shared, reads, storage, held, _late);
        if (!IsAcyclic(local))
            return ReadCyclicLocal(read, start);

        var resolved = _resolved ??= [];
        if (!resolved.TryGetValue(read, out var match))
        {
            // An assignment cannot widen the write's span. Only its origin is shared between writes.
            match = TraceAssignments(read, 0);
            resolved.Add(read, match);
        }

        return match.Known ? new Match(match.Symbol, start) : default;
    }

    private Match ReadCyclicLocal(LocalRead read, int start)
    {
        // The same local read through another projection is another question: one slot of a tuple can
        // keep its alias around a cycle while the other slot is replaced by a fresh value.
        var active = _active ??= [];
        if (!active.Add(read))
            return new Match(null, start);

        try
        {
            return TraceAssignments(read, start);
        }
        finally
        {
            active.Remove(read);
        }
    }

    private Match TraceAssignments(LocalRead read, int start)
    {
        var result = default(Match);
        foreach (var assignment in aliases.AssignmentsIncludingSlots(read.Local))
        {
            if (!assignment.TrySelect(read.Reads, out var remaining))
                continue;

            var source = assignment.Source;
            var part = read.Storage && source.Reads.IsDefaultOrEmpty
                ? Storage(source.Value, start, false)
                : Trace(source.Value, start, read.Shared,
                    source.Reads.IsDefaultOrEmpty ? remaining : source.Reads.AddRange(remaining), false, read.Held);
            if (!part.Known)
                return default;

            result = result.Include(part);
        }

        return result;
    }

    // Around a cycle, a tuple field of an object in a slot can otherwise keep extending the path.
    // Only ordinals belonging to the local's tuple shape select parts of its assigned values. Beyond
    // that shape the read matters only through whether it crosses shared storage.
    private static ImmutableArray<LocalAliases.Read> Pending(ITypeSymbol? type, ImmutableArray<LocalAliases.Read> reads)
    {
        var rest = 0;
        while (rest < reads.Length && reads[rest].TupleIndex is >= 0 and var index
               && UnderlyingValue(type) is INamedTypeSymbol { IsTupleType: true } tuple
               && index < tuple.TupleElements.Length)
        {
            type = tuple.TupleElements[index].Type;
            rest++;
        }

        if (rest == reads.Length || (rest == reads.Length - 1 && reads[rest].TupleIndex < 0))
            return reads;

        var kept = reads[rest];
        for (var index = rest + 1; index < reads.Length && !SharesStorage(kept.Type); index++)
            kept = reads[index];

        return reads.RemoveRange(rest, reads.Length - rest).Add(new LocalAliases.Read(kept.Type, -1));
    }

    // Classify the dependency graph before resolving a read. The same local can be reached with a
    // different projection while it is active, so independence has to hold for all its reads.
    private bool IsAcyclic(ILocalSymbol local)
    {
        var known = _acyclicLocals ??= new Dictionary<ILocalSymbol, bool>(SymbolEqualityComparer.Default);
        if (known.TryGetValue(local, out var acyclic))
            return acyclic;

        known.Add(local, false);
        foreach (var assignment in aliases.AssignmentsIncludingSlots(local))
            if (!IsAcyclic(assignment.Source.Value))
                return false;

        known[local] = true;
        return true;
    }

    // Follows every operation that Trace can continue with: a call's receiver and arguments, and what a creation holds.
    private bool IsAcyclic(IOperation? value)
    {
        if (value is null)
            return true;

        cancellationToken.ThrowIfCancellationRequested();
        var known = _acyclicValues ??= [];
        if (known.TryGetValue(value, out var acyclic))
            return acyclic;

        known.Add(value, false);
        acyclic = value switch
        {
            ILocalReferenceOperation local => IsAcyclic(local.Local),
            IConditionalOperation conditional => IsAcyclic(conditional.WhenTrue) && IsAcyclic(conditional.WhenFalse),
            ICoalesceOperation coalesce => IsAcyclic(coalesce.Value) && IsAcyclic(coalesce.WhenNull),
            ISwitchExpressionOperation expression => expression.Arms.All(arm => IsAcyclic(arm.Value)),
            IInvocationOperation invocation => IsAcyclic(invocation.Instance)
                                               && invocation.Arguments.All(argument => IsAcyclic(argument.Value)),
            IObjectCreationOperation or IArrayCreationOperation or ICollectionExpressionOperation
                or IAnonymousObjectCreationOperation or IWithOperation or ITupleOperation => HeldValues(value, null).All(input => IsAcyclic(input.Value)),
            _ => IsAcyclic(ValueSource(value))
        };
        known[value] = acyclic;
        return acyclic;
    }

    /// <summary>
    ///     Where the written object sits relative to the value a trace has reached: the value itself, or inside it. Inside,
    ///     <see cref="Member" /> is the field or property of the value that holds it, when the last step read one.
    /// </summary>
    private readonly struct Hold(bool inside, ISymbol? member) : IEquatable<Hold>
    {
        public static Hold Anywhere => new(true, null);

        public bool Inside { get; } = inside;
        public ISymbol? Member { get; } = member;

        public bool Equals(Hold other)
        {
            return Inside == other.Inside && SymbolEqualityComparer.Default.Equals(Member, other.Member);
        }

        public override bool Equals(object? obj) => obj is Hold other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return Inside.GetHashCode() * 31 + (Member is null ? 0 : SymbolEqualityComparer.Default.GetHashCode(Member));
            }
        }
    }

    private readonly struct LocalRead(
        ILocalSymbol local, bool shared, ImmutableArray<LocalAliases.Read> reads, bool storage, Hold held, bool late)
        : IEquatable<LocalRead>
    {
        public ILocalSymbol Local { get; } = local;
        public bool Shared { get; } = shared;
        public ImmutableArray<LocalAliases.Read> Reads { get; } = reads;
        public bool Storage { get; } = storage;
        public Hold Held { get; } = held;
        private readonly bool _late = late;

        public bool Equals(LocalRead other)
        {
            if (Shared != other.Shared || Storage != other.Storage || !Held.Equals(other.Held) || _late != other._late
                || Reads.Length != other.Reads.Length || !SymbolEqualityComparer.Default.Equals(Local, other.Local))
                return false;

            // A pending read matters through its tuple index and through whether it shares storage.
            for (var index = 0; index < Reads.Length; index++)
                if (Reads[index].TupleIndex != other.Reads[index].TupleIndex
                    || SharesStorage(Reads[index].Type) != SharesStorage(other.Reads[index].Type))
                    return false;

            return true;
        }

        public override bool Equals(object? obj) => obj is LocalRead other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = SymbolEqualityComparer.Default.GetHashCode(Local);
                hash = hash * 31 + Shared.GetHashCode();
                hash = hash * 31 + Storage.GetHashCode();
                hash = hash * 31 + Held.GetHashCode();
                hash = hash * 31 + _late.GetHashCode();
                foreach (var read in Reads)
                {
                    hash = hash * 31 + read.TupleIndex;
                    hash = hash * 31 + SharesStorage(read.Type).GetHashCode();
                }

                return hash;
            }
        }
    }

    private static bool SharesStorage(ITypeSymbol? type)
    {
        return Mutators.MayBeReference(type) || Mutators.IsView(type) || Mutators.IsSystemType(type, "ArraySegment", 1)
               || Mutators.IsAlternateLookup(type) || Mutators.IsBuilderHandler(type);
    }

    private static bool SharesProjectedValue(ImmutableArray<LocalAliases.Read> reads)
    {
        foreach (var read in reads)
            if (SharesStorage(read.Type))
                return true;

        return false;
    }

    // A value of this type can carry a reference to another object: not a string and not an unmanaged value.
    private static bool CanHold(ITypeSymbol? type)
    {
        return type is not null && type.SpecialType != SpecialType.System_String && !type.IsUnmanagedType;
    }

    // An object of this type can hold a reference to another object. An array or System collection whose elements
    // are unmanaged values, and a string, hold none.
    private static bool MayHoldReferences(ITypeSymbol? type)
    {
        return type switch
        {
            null => true,
            IArrayTypeSymbol array => CanHold(array.ElementType),
            { SpecialType: SpecialType.System_String } => false,
            INamedTypeSymbol { IsGenericType: true } named when SystemTypes.IsDeclaredInSystem(named)
                                                                && Mutators.IsCollectionsNamespace(CollectionsRoot(named))
                => named.TypeArguments.Any(CanHold),
            _ => true
        };

        static INamespaceSymbol? CollectionsRoot(ITypeSymbol named)
        {
            for (var ns = named.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
                if (Mutators.IsCollectionsNamespace(ns))
                    return ns;

            return null;
        }
    }

    // A method written in source, a member of a core type read from a referenced assembly, or a delegate call.
    private static bool MayReturnInputs(IMethodSymbol method)
    {
        method = method.ReducedFrom ?? method;
        return !method.ReturnsVoid
               && (method.MethodKind == MethodKind.DelegateInvoke || CoreScope.IsDeclaredInSource(method.OriginalDefinition)
                                                                  || CoreScope.IsInCore(method));
    }

    private static bool IsPreservingConversion(IConversionOperation conversion)
    {
        if (conversion.Conversion.IsIdentity || conversion.Conversion.IsReference)
            return true;

        // A target-typed conditional or switch expression hands on the value of one of its branches, and a
        // target-typed collection expression is the new collection itself.
        if (conversion.GetConversion() is { IsConditionalExpression: true } or { IsSwitchExpression: true } or { IsCollectionExpression: true })
            return true;

        // Wrapping a struct in Nullable<T>, or unwrapping it, copies the struct with the references it carries.
        if (conversion.Conversion is { IsNullable: true, IsUserDefined: false }
            && SymbolEqualityComparer.Default.Equals(
                UnderlyingValue(conversion.Type), UnderlyingValue(conversion.Operand.Type)))
            return true;

        return Mutators.IsView(conversion.Type)
               && (conversion.OperatorMethod is null || Mutators.IsView(conversion.OperatorMethod.ContainingType))
               && (Mutators.IsView(conversion.Operand.Type) || conversion.Operand.Type is IArrayTypeSymbol
                   || conversion.Operand.Type?.SpecialType == SpecialType.System_String
                   || Mutators.IsSystemType(conversion.Operand.Type, "ArraySegment", 1));
    }

    private static ITypeSymbol? UnderlyingValue(ITypeSymbol? type)
    {
        return type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;
    }

    private static bool IsTupleConversion(IConversionOperation conversion)
    {
        return conversion.GetConversion() is { IsTupleConversion: true } or { IsTupleLiteralConversion: true };
    }

    // A tuple conversion converts element by element. A tuple literal shows each element's conversion as an
    // operation of its own. For any other tuple value, the element that the pending reads select keeps its
    // reference when its own conversion is an identity or reference conversion.
    private static bool KeepsSelectedElement(IConversionOperation conversion, ImmutableArray<LocalAliases.Read> reads)
    {
        if (conversion.Operand is ITupleOperation)
            return true;

        return conversion.SemanticModel?.Compilation is { } compilation
               && conversion.Operand.Type is { } source && conversion.Type is { } target
               && KeepsElement(compilation, source, target, reads, 0);
    }

    private static bool KeepsElement(
        Compilation compilation, ITypeSymbol source, ITypeSymbol target, ImmutableArray<LocalAliases.Read> reads, int position)
    {
        if (compilation.ClassifyConversion(source, target) is { IsIdentity: true } or { IsReference: true })
            return true;

        return position < reads.Length && reads[position].TupleIndex is >= 0 and var index
               && source is INamedTypeSymbol { IsTupleType: true } from && target is INamedTypeSymbol { IsTupleType: true } to
               && index < from.TupleElements.Length && index < to.TupleElements.Length
               && KeepsElement(compilation, from.TupleElements[index].Type, to.TupleElements[index].Type, reads, position + 1);
    }

    // The next operation for the steps that keep the value: parentheses, preserving conversions, conditional
    // access, and the receiver of a read. Calls and creations are followed by Trace itself.
    private static IOperation? ValueSource(IOperation value)
    {
        return value switch
        {
            IParenthesizedOperation parentheses => parentheses.Operand,
            IConversionOperation conversion when IsPreservingConversion(conversion) || IsTupleConversion(conversion)
                => conversion.Operand,
            IConditionalAccessOperation access => access.WhenNotNull,
            IConditionalAccessInstanceOperation instance => EnclosingAccess(instance)?.Operation,
            _ => ReceiverOfRead(value)
        };
    }

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (operation is IParenthesizedOperation or IConversionOperation)
            operation = operation switch
            {
                IParenthesizedOperation parentheses => parentheses.Operand,
                IConversionOperation conversion when IsPreservingConversion(conversion) => conversion.Operand,
                _ => null
            };

        return operation;
    }

    private static IOperation? ReceiverOfRead(IOperation operation)
    {
        return operation switch
        {
            IFieldReferenceOperation field => field.Instance,
            IEventReferenceOperation evt => evt.Instance,
            IPropertyReferenceOperation property when PreservesStorage(property) => property.Instance,
            IArrayElementReferenceOperation element when !IsArraySlice(element) => element.ArrayReference,
            IImplicitIndexerReferenceOperation indexer when !IsRange(indexer.Argument) || Mutators.IsView(indexer.Type) =>
                indexer.Instance,
            IInlineArrayAccessOperation inlineArray => inlineArray.Instance,
            IDynamicMemberReferenceOperation dynamicMember => dynamicMember.Instance,
            IDynamicIndexerAccessOperation dynamicIndexer => dynamicIndexer.Operation,
            _ => null
        };
    }

    private static bool PreservesStorage(IPropertyReferenceOperation property)
    {
        if (Mutators.IsView(property.Type))
            return true;

        foreach (var argument in property.Arguments)
            if (IsRange(argument.Value))
                return false;

        return true;
    }

    private static bool IsArraySlice(IArrayElementReferenceOperation element)
    {
        return element.Indices.Length == 1 && IsRange(element.Indices[0]);
    }

    private static bool IsRange(IOperation index) => Mutators.IsSystemType(index.Type, "Range");

    private static bool ReturnsByRef(IOperation operation)
    {
        return operation switch
        {
            IFieldReferenceOperation field => field.Field.RefKind != RefKind.None,
            IPropertyReferenceOperation property => property.Property.RefKind != RefKind.None,
            IImplicitIndexerReferenceOperation { IndexerSymbol: IPropertySymbol property } => property.RefKind != RefKind.None,
            IImplicitIndexerReferenceOperation { IndexerSymbol: IMethodSymbol method } => method.RefKind != RefKind.None,
            _ => false
        };
    }

    // The member that a field, property, event or indexer target names is declared by a System type.
    private static bool DeclaredInSystem(IOperation target)
    {
        ISymbol? member = target switch
        {
            IFieldReferenceOperation field => field.Field,
            IPropertyReferenceOperation property => property.Property,
            IEventReferenceOperation evt => evt.Event,
            IImplicitIndexerReferenceOperation indexer => indexer.IndexerSymbol,
            _ => null
        };
        return member is not null && SystemTypes.IsDeclaredInSystem(member.ContainingType);
    }

    private static IConditionalAccessOperation? EnclosingAccess(IOperation instance)
    {
        var previous = instance;
        for (var current = instance.Parent; current is not null; current = current.Parent)
        {
            if (current is IConditionalAccessOperation access && access.WhenNotNull == previous)
                return access;

            previous = current;
        }

        return null;
    }

    private static bool IsOwnMember(ISymbol member, IOperation? instance)
    {
        while (instance is IConversionOperation conversion && IsPreservingConversion(conversion))
            instance = conversion.Operand;

        return member.IsStatic
               || instance is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance };
    }

    private static bool HasBackingField(IPropertySymbol property)
    {
        if (property.IsIndexer || !CoreScope.IsDeclaredInSource(property))
            return false;

        foreach (var member in property.ContainingType.GetMembers("<" + property.Name + ">k__BackingField"))
            if (member is IFieldSymbol field && SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))
                return true;

        return false;
    }

    // The backing field that the field keyword names is reported under its property.
    private static ISymbol Shown(IFieldSymbol field)
    {
        return field.AssociatedSymbol as IPropertySymbol ?? (ISymbol)field;
    }

    private Match FieldMatch(ISymbol field, int start)
    {
        return new Match(IsConstruction(field) ? null : field, start);
    }

    /// <summary>
    ///     The object itself, reached by a trace. Outside its construction, what it holds and what it inherited is state
    ///     after construction (WD8105). During its construction, what it holds is what the construction stored in its own
    ///     members; storage it inherited from a base type was built by the base constructor (WD8105).
    /// </summary>
    private Match This(ITypeSymbol self, int start, bool widen, bool held)
    {
        if (!BuildsThis(self) || !held)
            return owner == MutationOwner.Field && (!BuildsThis(self) || !self.IsValueType) ? new Match(self, start) : default;

        var construction = owner == MutationOwner.Field ? new Match(null, start) : default;
        if (_constructingThis)
            return construction;

        _constructingThis = true;
        try
        {
            var result = default(Match);
            foreach (var (source, member, whole) in OwnConstructionValues(self))
            {
                if (source.Value is { } value)
                    result = result.Include(Trace(value, start, true, source.Reads, widen, whole ? new Hold(true, member) : default));
                if (result.Symbol is not null)
                    break;
            }

            return result.Symbol is { } root ? new Match(root, start) : construction;
        }
        finally
        {
            _constructingThis = false;
        }
    }

    /// <summary>
    ///     A write through an own field during construction reaches what the construction stored there: storage it
    ///     created is its own, a parameter's storage belongs to the caller (WD8104), and storage read from another
    ///     field or a static member was there before (WD8105).
    /// </summary>
    private Match Constructed(
        ISymbol member, int start, bool shared, ImmutableArray<LocalAliases.Read> reads, bool widen, Hold held)
    {
        if (owner == MutationOwner.Field && !shared && !SharesProjectedValue(reads))
            return default;

        var construction = owner == MutationOwner.Field ? new Match(null, start) : default;
        var active = _constructing ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        if (!active.Add(member.OriginalDefinition))
            return construction;

        try
        {
            var result = default(Match);
            foreach (var (source, whole) in ConstructionValues(member))
                if (source.Value is { } value)
                    // A value assigned to all of this holds the member's value inside it, under the member's name.
                    result = result.Include(Trace(value, start, shared,
                        source.Reads.IsDefaultOrEmpty ? reads : source.Reads.AddRange(reads), widen,
                        whole ? new Hold(true, member) : held));

            return result.Symbol is { } root ? new Match(root, start) : construction;
        }
        finally
        {
            active.Remove(member.OriginalDefinition);
        }
    }

    // The values the construction scope assigns to an own field or automatic property, its initializer, and for a
    // struct the values assigned to this. A value written in another form, such as a compound assignment, has no
    // source; it holds no reference from elsewhere.
    private IEnumerable<(LocalAliases.Source Source, bool Whole)> ConstructionValues(ISymbol member)
    {
        var assigned = _constructionValues ??= CollectConstructionValues();
        if (assigned.TryGetValue(member.OriginalDefinition, out var values))
            foreach (var value in values)
                yield return (value, false);

        if (!member.IsStatic && member.ContainingType.IsValueType && _thisValues is { } whole)
            foreach (var value in whole)
                yield return (value, true);

        if (Initializer(member) is { } initializer)
            yield return (new LocalAliases.Source(initializer), false);
    }

    // Everything the construction stored in the instance members of this type, and the member each value fills.
    private IEnumerable<(LocalAliases.Source Source, ISymbol Member, bool Whole)> OwnConstructionValues(ITypeSymbol self)
    {
        foreach (var member in self.GetMembers())
        {
            var stored = member switch
            {
                IFieldSymbol { IsStatic: false, AssociatedSymbol: null } => true,
                IPropertySymbol { IsStatic: false } property => HasBackingField(property),
                _ => false
            };
            if (stored)
                foreach (var (value, whole) in ConstructionValues(member))
                    yield return (value, member, whole);
        }
    }

    private Dictionary<ISymbol, List<LocalAliases.Source>> CollectConstructionValues()
    {
        var values = new Dictionary<ISymbol, List<LocalAliases.Source>>(SymbolEqualityComparer.Default);
        foreach (var block in blocks)
            foreach (var operation in block.DescendantsAndSelf())
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (operation)
                {
                    case ISimpleAssignmentOperation { IsRef: false } simple:
                        Add(simple.Target, new LocalAliases.Source(simple.Value));
                        break;
                    case ICoalesceAssignmentOperation coalesce:
                        Add(coalesce.Target, new LocalAliases.Source(coalesce.Value));
                        break;
                    case IDeconstructionAssignmentOperation deconstruction:
                        Deconstruct(deconstruction.Target, new LocalAliases.Source(deconstruction.Value));
                        break;
                    case IAssignmentOperation other:
                        foreach (var leaf in other.Target.DescendantsAndSelf())
                            Add(leaf, default);
                        break;
                    case IIncrementOrDecrementOperation increment:
                        Add(increment.Target, default);
                        break;
                    case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument:
                        Add(argument.Value, LocalAliases.OutSource(argument));
                        break;
                }
            }

        return values;

        void Deconstruct(IOperation target, LocalAliases.Source source)
        {
            if (LocalAliases.UnwrapDeclaration(target) is not ITupleOperation tuple)
            {
                Add(target, source);
                return;
            }

            for (var index = 0; index < tuple.Elements.Length; index++)
            {
                var element = tuple.Elements[index];
                var selected = source.Type is INamedTypeSymbol { IsTupleType: true } sourceTuple && index < sourceTuple.TupleElements.Length
                    ? source.Select(sourceTuple.TupleElements[index].Type, index)
                    : source.Select(element.Type);
                Deconstruct(element, selected);
            }
        }

        void Add(IOperation target, LocalAliases.Source value, HashSet<ILocalSymbol>? visited = null)
        {
            target = LocalAliases.UnwrapDeclaration(target);
            while (target is IParenthesizedOperation parenthesized)
                target = parenthesized.Operand;

            if (target is ILocalReferenceOperation { Local.IsRef: true } refLocal)
            {
                visited ??= new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
                if (!visited.Add(refLocal.Local))
                    return;

                foreach (var source in aliases.Assignments(refLocal.Local))
                    if (source.Reads.IsDefaultOrEmpty && source.Value is not null)
                        Add(source.Value, value, visited);
                return;
            }

            if (target is IConditionalOperation { IsRef: true } conditional)
            {
                Add(conditional.WhenTrue, value, visited);
                if (conditional.WhenFalse is not null)
                    Add(conditional.WhenFalse, value, visited);
                return;
            }

            if (target is IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type.IsValueType: true })
            {
                // this = other in a struct constructor fills every field with what other holds.
                (_thisValues ??= []).Add(value);
                return;
            }

            ISymbol? member = target switch
            {
                IFieldReferenceOperation field when IsOwnMember(field.Field, field.Instance) => field.Field,
                IPropertyReferenceOperation property when IsOwnMember(property.Property, property.Instance) => property.Property,
                _ => null
            };
            if (member is null)
                return;

            if (!values.TryGetValue(member.OriginalDefinition, out var list))
                values[member.OriginalDefinition] = list = [];

            list.Add(value);
        }
    }

    // The initializer of a field or automatic property, read from the tree of the block being analyzed.
    private IOperation? Initializer(ISymbol member)
    {
        foreach (var reference in member.DeclaringSyntaxReferences)
        {
            var value = reference.GetSyntax(cancellationToken) switch
            {
                VariableDeclaratorSyntax { Initializer.Value: var initializer } => initializer,
                PropertyDeclarationSyntax { Initializer.Value: var initializer } => initializer,
                _ => null
            };
            if (value is null)
                continue;

            foreach (var block in blocks)
                if (block.SemanticModel is { } model && model.SyntaxTree == value.SyntaxTree)
                    return model.GetOperation(value, cancellationToken);
        }

        return null;
    }

    // An instance constructor of the type, in code that runs while it runs.
    private bool BuildsThis(ITypeSymbol type)
    {
        return !_late && containingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
                      && SymbolEqualityComparer.Default.Equals(constructor.ContainingType.OriginalDefinition, type.OriginalDefinition);
    }

    // Construction covers the constructors and initializers of the type that declares the field, in code that runs
    // while they run. A field that a base type declares was filled by the base constructor.
    private bool IsConstruction(ISymbol field)
    {
        if (_late)
            return false;

        var scope = containingSymbol;
        var building = scope switch
        {
            IMethodSymbol { MethodKind: MethodKind.StaticConstructor } => field.IsStatic,
            IMethodSymbol { MethodKind: MethodKind.Constructor } => !field.IsStatic,
            IFieldSymbol or IPropertySymbol or IEventSymbol => scope.IsStatic == field.IsStatic,
            _ => false
        };
        return building && SymbolEqualityComparer.Default.Equals(scope.ContainingType?.OriginalDefinition, field.ContainingType.OriginalDefinition);
    }

    // The set or init accessor of the property, outside a lambda or local function that can run later.
    private bool InOwnSetter(IPropertySymbol property)
    {
        return !_late && containingSymbol is IMethodSymbol { MethodKind: MethodKind.PropertySet, AssociatedSymbol: IPropertySymbol owned }
                      && (SameProperty(owned, property) || SameProperty(owned.PartialDefinitionPart, property)
                                                        || SameProperty(owned.PartialImplementationPart, property));

        static bool SameProperty(IPropertySymbol? first, IPropertySymbol second)
        {
            return first is not null && SymbolEqualityComparer.Default.Equals(first.OriginalDefinition, second.OriginalDefinition);
        }
    }

    // A lambda can run whenever its delegate is invoked. A local function runs during construction when every use
    // is a direct call that itself runs during construction.
    private bool RunsLater(IOperation operation)
    {
        if (containingSymbol is not (IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor }
            or IFieldSymbol or IPropertySymbol or IEventSymbol or IMethodSymbol { MethodKind: MethodKind.PropertySet }))
            return false;

        return RunsLater(operation, null);
    }

    private bool RunsLater(IOperation operation, HashSet<IMethodSymbol>? visiting)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            switch (parent)
            {
                case IAnonymousFunctionOperation:
                    return true;
                case ILocalFunctionOperation function:
                    visiting ??= new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
                    if (!visiting.Add(function.Symbol))
                        return false;

                    foreach (var use in LocalFunctionUses(function.Symbol))
                        if (use is not IInvocationOperation || RunsLater(use, visiting))
                            return true;

                    return false;
            }

        return false;
    }

    private List<IOperation> LocalFunctionUses(IMethodSymbol function)
    {
        if (_localFunctionUses is null)
        {
            _localFunctionUses = new Dictionary<IMethodSymbol, List<IOperation>>(SymbolEqualityComparer.Default);
            foreach (var block in blocks)
                foreach (var operation in block.DescendantsAndSelf())
                {
                    var used = operation switch
                    {
                        IInvocationOperation { TargetMethod: { MethodKind: MethodKind.LocalFunction } method } => method,
                        IMethodReferenceOperation { Method: { MethodKind: MethodKind.LocalFunction } method } => method,
                        _ => null
                    };
                    if (used is null)
                        continue;

                    var key = used.OriginalDefinition;
                    if (!_localFunctionUses.TryGetValue(key, out var uses))
                        _localFunctionUses[key] = uses = [];
                    uses.Add(operation);
                }
        }

        return _localFunctionUses.TryGetValue(function.OriginalDefinition, out var found) ? found : [];
    }
}
