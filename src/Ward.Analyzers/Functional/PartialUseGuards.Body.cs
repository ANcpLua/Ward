using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

// The index of one member body: writes, aliases, and the operations that can change state between a test and a use.
internal static partial class PartialUseGuards
{
    // Every use in a member shares the index of its body.
    private static readonly ConditionalWeakTable<IOperation, Body> Bodies = new();

    private enum EventKind
    {
        // A write to storage other than a plain local or by-value parameter, a mutating call (Mutators.cs), or a
        // delegate made from a mutating method group. Targets are what it writes.
        Change,

        // Control leaves the member and other code runs: await (also of await foreach and await using), yield
        // return, a function pointer call.
        Leave
    }

    /// <summary>An operation at a point of the body, ordered by where it ends.</summary>
    private abstract class Mark(IOperation operation, int end)
    {
        public IOperation Operation { get; } = operation;
        public int End { get; } = end;
    }

    /// <summary>A write to a symbol; nested when it runs in a lambda or local function other than the declaring one.</summary>
    private sealed class Write(IOperation operation, bool nested) : Mark(operation, operation.Syntax.Span.End)
    {
        public bool Nested { get; } = nested;
    }

    private sealed class Event(IOperation operation, int end, EventKind kind, IMethodSymbol? function,
        ImmutableArray<IOperation> targets, bool writesStorage, bool anytime) : Mark(operation, end)
    {
        public EventKind Kind { get; } = kind;

        // The lambda or local function that holds the event, or null for the member body.
        public IMethodSymbol? Function { get; } = function;

        // What the change writes: the receiver or written arguments of a mutating call, or the targets of a write.
        // Empty when unknown.
        public ImmutableArray<IOperation> Targets { get; } = targets;

        // The targets are written as storage (assignments, increments, ref and out arguments, struct methods), not
        // as the receivers of a mutating call.
        public bool WritesStorage { get; } = writesStorage;

        // A delegate made from a mutating method group runs whenever it is invoked.
        public bool Anytime { get; } = anytime;
    }

    /// <summary>Marks sorted by their end, so the marks that end within a span are found by binary search.</summary>
    private sealed class Timeline<T> where T : Mark
    {
        private readonly T[] _marks;
        private readonly int[] _ends;

        public Timeline(IEnumerable<T> marks)
        {
            _marks = marks.OrderBy(static mark => mark.End).ToArray();
            _ends = _marks.Select(static mark => mark.End).ToArray();
        }

        public IReadOnlyList<T> All => _marks;

        public int Count => _marks.Length;

        public IEnumerable<T> EndingWithin(int start, int end)
        {
            var index = Array.BinarySearch(_ends, start);
            if (index < 0)
                index = ~index;
            else
                while (index > 0 && _ends[index - 1] == start)
                    index--;

            for (; index < _marks.Length && _ends[index] <= end; index++)
                yield return _marks[index];
        }
    }

    /// <summary>Every write, alias, change, exit and <c>goto</c> in the body that holds the use.</summary>
    private sealed class Body
    {
        private static readonly Timeline<Write> NoWrites = new([]);

        private readonly Dictionary<ISymbol, Timeline<Write>> _bySymbol = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ILocalSymbol, List<ILocalReferenceOperation>> _references = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ILocalSymbol, bool> _fresh = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IPropertySymbol, bool> _automatic = new(SymbolEqualityComparer.Default);

        public Body(IOperation root)
        {
            Root = root;
            var writes = new Dictionary<ISymbol, List<Write>>(SymbolEqualityComparer.Default);
            var events = new List<Event>();
            foreach (var operation in root.DescendantsAndSelf())
            {
                switch (operation)
                {
                    case IBranchOperation { BranchKind: BranchKind.GoTo }:
                        HasGoto = true;
                        break;
                    case ISimpleAssignmentOperation { IsRef: true } rebind:
                        Alias(rebind.Value);
                        break;
                    case IAssignmentOperation assignment:
                        Target(assignment.Target, operation, writes);
                        break;
                    case IIncrementOrDecrementOperation increment:
                        Target(increment.Target, operation, writes);
                        break;
                    case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument:
                        Target(argument.Value, operation, writes);
                        break;
                    case IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
                        foreach (var written in DynamicRefArguments(operation))
                            Target(written, operation, writes);
                        break;
                    case IVariableDeclaratorOperation declarator:
                        Declarators[declarator.Symbol] = declarator;
                        if (declarator.Symbol.RefKind != RefKind.None)
                            Alias(DeclaredValue(declarator));
                        break;
                    case IAddressOfOperation addressOf:
                        Alias(addressOf.Reference);
                        break;
                    case ILocalReferenceOperation reference:
                        if (!_references.TryGetValue(reference.Local, out var references))
                            _references[reference.Local] = references = [];
                        references.Add(reference);
                        break;
                }

                if (SystemStructCall(operation) is { } receiver)
                    Target(receiver, operation, writes);

                // A reference passed to a method that can hand it back, as a ref result or inside a ref struct, aliases it.
                if (operation is IArgumentOperation
                    {
                        Parameter: { RefKind: RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter, ScopedKind: not ScopedKind.ScopedRef }
                    } byReference && ReturnsReference(byReference.Parent))
                    Alias(byReference.Value);

                CollectEvents(operation, events);
            }

            foreach (var pair in writes)
                _bySymbol[pair.Key] = new Timeline<Write>(pair.Value);

            Events = new Timeline<Event>(events);
        }

        public IOperation Root { get; }
        public HashSet<ISymbol> Aliased { get; } = new(SymbolEqualityComparer.Default);
        public Dictionary<ILocalSymbol, IVariableDeclaratorOperation> Declarators { get; } = new(SymbolEqualityComparer.Default);
        public Timeline<Event> Events { get; }
        public bool HasGoto { get; }

        /// <summary>The writes to <paramref name="symbol" />, in any instance.</summary>
        public Timeline<Write> Of(ISymbol symbol)
        {
            return _bySymbol.TryGetValue(symbol.OriginalDefinition, out var writes) ? writes : NoWrites;
        }

        // The arguments that a dynamic call passes as ref or out, which it binds at run time without parameter symbols.
        private static IEnumerable<IOperation> DynamicRefArguments(IOperation operation)
        {
            for (var index = 0; ; index++)
            {
                ImmutableArray<IOperation> arguments;
                RefKind? kind;
                switch (operation)
                {
                    case IDynamicInvocationOperation invocation when index < invocation.Arguments.Length:
                        arguments = invocation.Arguments;
                        kind = invocation.GetArgumentRefKind(index);
                        break;
                    case IDynamicObjectCreationOperation creation when index < creation.Arguments.Length:
                        arguments = creation.Arguments;
                        kind = creation.GetArgumentRefKind(index);
                        break;
                    case IDynamicIndexerAccessOperation access when index < access.Arguments.Length:
                        arguments = access.Arguments;
                        kind = access.GetArgumentRefKind(index);
                        break;
                    default:
                        yield break;
                }

                if (kind is RefKind.Ref or RefKind.Out)
                    yield return arguments[index];
            }
        }

        private static bool ReturnsReference(IOperation? call)
        {
            return call switch
            {
                IInvocationOperation { TargetMethod: var method } => method.ReturnsByRef || method.ReturnsByRefReadonly
                                                                                          || method.ReturnType.IsRefLikeType,
                IObjectCreationOperation { Type.IsRefLikeType: true } => true,
                _ => false
            };
        }

        private static void Target(IOperation target, IOperation write, Dictionary<ISymbol, List<Write>> writes)
        {
            var pending = new Stack<IOperation>();
            pending.Push(target);
            while (pending.Count > 0)
            {
                var next = pending.Pop();
                switch (next)
                {
                    case ITupleOperation tuple:
                        foreach (var element in tuple.Elements)
                            pending.Push(element);
                        continue;
                    case IDeclarationExpressionOperation or IDiscardOperation:
                        continue;
                    case IConversionOperation conversion:
                        pending.Push(conversion.Operand);
                        continue;
                    case IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional:
                        // (flag ? ref a : ref b) = v writes the one it picks.
                        pending.Push(conditional.WhenTrue);
                        pending.Push(whenFalse);
                        continue;
                }

                // A write changes the last storage on the path, and every value-type storage that contains it.
                for (var current = next; current is not null;)
                {
                    switch (current)
                    {
                        case ILocalReferenceOperation local:
                            Add(local.Local);
                            current = null;
                            break;
                        case IParameterReferenceOperation parameter:
                            Add(parameter.Parameter);
                            current = null;
                            break;
                        case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type: { IsValueType: true } self }:
                            // this = ..., or ref this handed to a call, replaces every field of the struct.
                            Add(ThisKey(self));
                            current = null;
                            break;
                        case IFieldReferenceOperation field:
                            Add(field.Field);
                            current = field.Instance is { Type.IsValueType: true } ? Unwrap(field.Instance) : null;
                            break;
                        case IPropertyReferenceOperation { Arguments.IsEmpty: true } property:
                            Add(property.Property);
                            current = property.Instance is { Type.IsValueType: true } ? Unwrap(property.Instance) : null;
                            break;
                        default:
                            current = null;
                            break;
                    }
                }
            }

            void Add(ISymbol symbol)
            {
                var key = symbol.OriginalDefinition;
                if (!writes.TryGetValue(key, out var list))
                    writes[key] = list = [];

                list.Add(new Write(write, !SymbolEqualityComparer.Default.Equals(FunctionOf(write), DeclaringFunction(symbol))));
            }
        }

        private void Alias(IOperation? value)
        {
            switch (Unwrap(value))
            {
                case IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional:
                    Alias(conditional.WhenTrue);
                    Alias(whenFalse);
                    break;
                case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance, Type: { IsValueType: true } self }:
                    Aliased.Add(ThisKey(self));
                    break;
                case { } aliased when PathOf(aliased) is { } path:
                    foreach (var symbol in path.Symbols)
                        Aliased.Add(symbol.OriginalDefinition);
                    break;
            }
        }

        // ---- Events -------------------------------------------------------------------------------------------------

        private static void CollectEvents(IOperation operation, List<Event> events)
        {
            switch (operation)
            {
                case ISimpleAssignmentOperation { IsRef: true }:
                    // Rebinding a ref local writes no storage; the alias it creates is recorded by itself.
                    break;
                case IAssignmentOperation assignment:
                    Written(assignment.Target, operation, events);
                    break;
                case IIncrementOrDecrementOperation increment:
                    Written(increment.Target, operation, events);
                    break;
                case IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } argument:
                    Written(argument.Value, operation, events);
                    break;
                case IDynamicInvocationOperation or IDynamicObjectCreationOperation or IDynamicIndexerAccessOperation:
                    foreach (var argument in DynamicRefArguments(operation))
                        Written(argument, operation, events);
                    break;
                case IEventAssignmentOperation subscription:
                    Written(subscription.EventReference, operation, events);
                    break;
                case IInvocationOperation invocation:
                    var written = Mutators.WrittenValues(invocation).ToImmutableArray();
                    if (!written.IsEmpty)
                        events.Add(NewEvent(operation, EventKind.Change, written, false));

                    if (SystemStructCall(invocation) is { } receiver)
                        Written(receiver, operation, events);
                    break;
                case IMethodReferenceOperation reference when Mutators.IsMutatingMember(reference.Method):
                    events.Add(new Event(operation, operation.Syntax.Span.End, EventKind.Change, FunctionOf(operation),
                        reference.Instance is { } instance ? [instance] : [], false, true));
                    break;
                case IAwaitOperation:
                case IReturnOperation { Kind: OperationKind.YieldReturn }:
                case IFunctionPointerInvocationOperation:
                    events.Add(NewEvent(operation, EventKind.Leave, [], false));
                    break;
                case IForEachLoopOperation { IsAsynchronous: true, Collection: var collection }:
                    // Each iteration awaits the next element; the first await follows the collection.
                    events.Add(NewEvent(collection, EventKind.Leave, [], false));
                    break;
                case IUsingOperation { IsAsynchronous: true }:
                    events.Add(NewEvent(operation, EventKind.Leave, [], false));
                    break;
                case IUsingDeclarationOperation { IsAsynchronous: true } declaration:
                    // The resources are disposed where the enclosing block ends.
                    var end = declaration.Parent?.Syntax.Span.End ?? declaration.Syntax.Span.End;
                    events.Add(new Event(operation, end, EventKind.Leave, FunctionOf(operation), [], false, false));
                    break;
            }
        }

        // A System struct method that is not readonly can change its receiver, as Read changes a JSON reader. A
        // method of a core struct can do so only through this = ..., which WD8105 reports.
        private static IOperation? SystemStructCall(IOperation operation)
        {
            return operation is IInvocationOperation
                   {
                       Instance: { Type.IsValueType: true } receiver,
                       TargetMethod: { IsReadOnly: false, ContainingType: { IsReadOnly: false } type }
                   }
                   && SystemTypes.IsDeclaredInSystem(type)
                ? receiver
                : null;
        }

        private static Event NewEvent(IOperation operation, EventKind kind, ImmutableArray<IOperation> targets, bool writesStorage)
        {
            return new Event(operation, operation.Syntax.Span.End, kind, FunctionOf(operation), targets, writesStorage, false);
        }

        // A write to anything other than a plain local or by-value parameter is a change of storage. A write to the
        // local or parameter itself is a write of that subject.
        private static void Written(IOperation target, IOperation operation, List<Event> events)
        {
            var leaves = ImmutableArray.CreateBuilder<IOperation>();
            var pending = new Stack<IOperation>();
            pending.Push(target);
            while (pending.Count > 0)
            {
                switch (pending.Pop())
                {
                    case ITupleOperation tuple:
                        foreach (var element in tuple.Elements)
                            pending.Push(element);
                        break;
                    case IConversionOperation conversion:
                        pending.Push(conversion.Operand);
                        break;
                    case IParenthesizedOperation parenthesized:
                        pending.Push(parenthesized.Operand);
                        break;
                    case IConditionalOperation { IsRef: true, WhenFalse: { } whenFalse } conditional:
                        pending.Push(conditional.WhenTrue);
                        pending.Push(whenFalse);
                        break;
                    case IDeclarationExpressionOperation or IDiscardOperation:
                    case ILocalReferenceOperation { Local.IsRef: false }:
                    case IParameterReferenceOperation { Parameter.RefKind: RefKind.None }:
                        break;
                    case var leaf:
                        leaves.Add(leaf);
                        break;
                }
            }

            if (leaves.Count > 0)
                events.Add(NewEvent(operation, EventKind.Change, leaves.ToImmutable(), true));
        }

        /// <summary>
        ///     True when the change lands only in storage that nothing else can hold and that the subject does not read: a
        ///     fresh local other than the subject's root, or the own storage of a value-type local or parameter, whose
        ///     writes are writes of that subject. When <paramref name="preserveDirectSize" /> is true (the caller checks
        ///     the non-virtual <c>Count</c>/<c>Length</c> of a concrete <see cref="HasDirectSize" /> collection), plain
        ///     positional element writes to arrays, spans and direct-size collections also leave that size unchanged.
        /// </summary>
        public bool Independent(Event change, ISymbol? subjectRoot, bool preserveDirectSize = false)
        {
            if (change.Targets.IsEmpty)
                return false;

            var canPreserveSize = preserveDirectSize && change.WritesStorage && !change.Anytime
                                  && IsPlainElementWrite(change.Operation);
            foreach (var target in change.Targets)
                if (change.WritesStorage)
                {
                    if (!OwnOrFreshStorage(target, subjectRoot) && !(canPreserveSize && IsSizePreservingElement(target)))
                        return false;
                }
                else if (!IsFreshReference(target, subjectRoot))
                {
                    return false;
                }

            return true;
        }

        // A write that runs no user code before its store (RunsUserCode): a dynamic or user-defined operator or
        // conversion, a string concatenation or interpolation that calls a user ToString() or formatter, or a
        // Deconstruct method of user code, can change the collection.
        private static bool IsPlainElementWrite(IOperation operation)
        {
            return operation is ISimpleAssignmentOperation or ICoalesceAssignmentOperation or ICompoundAssignmentOperation
                       or IIncrementOrDecrementOperation or IDeconstructionAssignmentOperation
                   && !RunsUserCode(operation);
        }

        private static bool IsSizePreservingElement(IOperation target)
        {
            return Unwrap(target) switch
            {
                IArrayElementReferenceOperation => true,
                IPropertyReferenceOperation { Property: var property } => IsDirectPositionalIndexer(property),
                IImplicitIndexerReferenceOperation { Instance.Type: IArrayTypeSymbol } => true,
                IImplicitIndexerReferenceOperation { IndexerSymbol: IPropertySymbol property, LengthSymbol: IPropertySymbol length }
                    => IsDirectPositionalIndexer(property) && IsDirectSizeLength(length),
                _ => false
            };
        }

        private static bool IsDirectPositionalIndexer(IPropertySymbol property)
        {
            return property is { IsIndexer: true, IsVirtual: false, IsOverride: false, IsAbstract: false, Parameters.Length: 1 }
                   && property.Parameters[0].Type.SpecialType == SpecialType.System_Int32
                   && (HasDirectSize(property.ContainingType) || Mutators.IsSystemType(property.ContainingType, "Span", 1));
        }

        private static bool IsDirectSizeLength(IPropertySymbol length)
        {
            return length is { Name: "Count" or "Length", IsVirtual: false, IsOverride: false, IsAbstract: false, Parameters.IsEmpty: true }
                   && (HasDirectSize(length.ContainingType) || Mutators.IsSystemType(length.ContainingType, "Span", 1));
        }

        private bool OwnOrFreshStorage(IOperation target, ISymbol? subjectRoot)
        {
            var current = Unwrap(target);
            while (current is IFieldReferenceOperation { Instance: { Type: { IsValueType: true, TypeKind: not TypeKind.TypeParameter } } instance })
            {
                current = Unwrap(instance);
                if (current is ILocalReferenceOperation { Local.IsRef: false } or IParameterReferenceOperation { Parameter.RefKind: RefKind.None })
                    return true;
            }

            var container = current switch
            {
                IFieldReferenceOperation field => field.Instance,
                IPropertyReferenceOperation property => property.Instance,
                IArrayElementReferenceOperation element => element.ArrayReference,
                IImplicitIndexerReferenceOperation indexer => indexer.Instance,
                IEventReferenceOperation reference => reference.Instance,
                _ => null
            };
            return container is not null && IsFreshReference(container, subjectRoot);
        }

        private bool IsFreshReference(IOperation operation, ISymbol? subjectRoot)
        {
            return Unwrap(operation) switch
            {
                ILocalReferenceOperation { Local: var local } => IsFresh(local)
                                                                 && !SymbolEqualityComparer.Default.Equals(local, subjectRoot),
                IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ImplicitReceiver } receiver => FillsNewObject(receiver),
                _ => false
            };
        }

        // An object or collection initializer fills the object that its creation just made, unless that creation
        // received a collection to wrap or the initializer fills a member of another object.
        private static bool FillsNewObject(IOperation receiver)
        {
            for (var parent = receiver.Parent; parent is not null; parent = parent.Parent)
                if (parent is IObjectOrCollectionInitializerOperation initializer)
                    return initializer.Parent is IObjectCreationOperation creation
                           && ReceivesNoCollection(ImmutableArray<IOperation>.CastUp(creation.Arguments));

            return false;
        }

        /// <summary>
        ///     True for a property whose getter only reads its backing field: in source, a property with a backing
        ///     field and accessors without bodies; from metadata, a getter with the compiler's mark next to the backing
        ///     field the compiler emits, itself marked. A build imports only the public and protected members of a
        ///     referenced assembly, so there the private backing field is out of sight and the property counts as
        ///     computed. A property that an override can replace is not automatic.
        /// </summary>
        public bool IsAutomatic(IPropertySymbol property)
        {
            property = property.OriginalDefinition;
            lock (_automatic)
            {
                if (_automatic.TryGetValue(property, out var known))
                    return known;
            }

            var automatic = ComputeAutomatic(property.PartialImplementationPart ?? property);
            lock (_automatic)
                _automatic[property] = automatic;

            return automatic;
        }

        public static bool ComputeAutomatic(IPropertySymbol property)
        {
            if (property.GetMethod is not { } getter
                || (property.IsVirtual || property.IsAbstract || property.IsOverride) && !property.IsSealed && !property.ContainingType.IsSealed)
                return false;

            if (property.DeclaringSyntaxReferences.IsEmpty)
                return IsCompilerGenerated(getter)
                       && property.ContainingType.GetMembers("<" + property.Name + ">k__BackingField")
                           .Any(static member => member is IFieldSymbol && IsCompilerGenerated(member));

            return property.ContainingType.GetMembers().OfType<IFieldSymbol>()
                       .Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property))
                   && (getter.IsImplicitlyDeclared || getter.DeclaringSyntaxReferences.Any(static reference =>
                       reference.GetSyntax() is AccessorDeclarationSyntax { Body: null, ExpressionBody: null }));
        }

        private static bool IsCompilerGenerated(ISymbol symbol)
        {
            return symbol.GetAttributes().Any(static attribute =>
                attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
        }

        // ---- Fresh locals -------------------------------------------------------------------------------------------

        /// <summary>
        ///     A local whose object nothing else holds: every assignment creates an object that takes no collection
        ///     from elsewhere, and every other use is the collection of a <c>foreach</c> or of a spread, the value its
        ///     own function returns, or the receiver of a member or an array element access whose result is discarded
        ///     or cannot share the object's storage.
        /// </summary>
        private bool IsFresh(ILocalSymbol local)
        {
            lock (_fresh)
            {
                if (_fresh.TryGetValue(local, out var known))
                    return known;
            }

            var fresh = ComputeFresh(local);
            lock (_fresh)
                _fresh[local] = fresh;

            return fresh;
        }

        private bool ComputeFresh(ILocalSymbol local)
        {
            if (local.IsRef || Aliased.Contains(local) || !Declarators.TryGetValue(local, out var declarator)
                || DeclaredValue(declarator) is { } initial && !IsCreation(initial))
                return false;

            foreach (var write in Of(local).All)
            {
                var created = write.Operation is ISimpleAssignmentOperation { IsRef: false, Value: var value } && IsCreation(value);

                // A struct method writes the local's own storage, which keeps it fresh.
                if (!created && !(local.Type.IsValueType && write.Operation is IInvocationOperation))
                    return false;
            }

            if (!_references.TryGetValue(local, out var references))
                return true;

            // A lambda or local function that holds the local can run after its function returned it.
            var declaring = DeclaringFunction(local);
            var returnable = references.All(reference => SymbolEqualityComparer.Default.Equals(FunctionOf(reference), declaring));
            foreach (var reference in references)
                if ((reference.Parent is not ISimpleAssignmentOperation { Target: var target } || target != reference)
                    && !IsReceiverUse(reference, local.Type) && !(returnable && IsOwnReturn(reference, local)))
                    return false;

            return true;
        }

        private static bool IsCreation(IOperation? value)
        {
            return Unwrap(value) switch
            {
                IObjectCreationOperation { Constructor.ContainingType: var type } creation
                    => SystemTypes.IsDeclaredInSystem(type) && ReceivesNoCollection(ImmutableArray<IOperation>.CastUp(creation.Arguments)),
                IArrayCreationOperation => true,
                ICollectionExpressionOperation { Type: var type } collection
                    => (type is IArrayTypeSymbol || SystemTypes.IsDeclaredInSystem(type)) && ReceivesNoCollection(collection.ConstructArguments),
                IInvocationOperation { TargetMethod: { Name: "CreateBuilder", IsStatic: true } method } => IsImmutableCollection(method.ContainingType),
                IInvocationOperation { TargetMethod: { Name: "ToBuilder" } method } => IsImmutableCollection(method.ContainingType),
                IInvocationOperation { TargetMethod: { Name: "GetEnumerator", IsStatic: false } method }
                    => SystemTypes.IsDeclaredInSystem(method.ContainingType),
                _ => false
            };
        }

        // A wrapper shares the storage of the collection it receives, so a creation that receives one is not fresh.
        private static bool ReceivesNoCollection(ImmutableArray<IOperation> arguments)
        {
            foreach (var argument in arguments)
                if (CanCarryCollection(argument is IArgumentOperation { Parameter: { } parameter } ? parameter.Type : argument.Type))
                    return false;

            return true;
        }

        private static bool CanCarryCollection(ITypeSymbol? type)
        {
            if (type is null || type.TypeKind is TypeKind.TypeParameter or TypeKind.Dynamic or TypeKind.Error or TypeKind.Array
                || type.SpecialType == SpecialType.System_Object || Mutators.IsView(type) || Mutators.IsSystemType(type, "ArraySegment", 1))
                return true;

            if (type.SpecialType == SpecialType.System_String || type.IsValueType)
                return false;

            return IsEnumerable(type) || type.AllInterfaces.Any(IsEnumerable);

            static bool IsEnumerable(ITypeSymbol candidate)
            {
                return candidate is { Name: "IEnumerable", ContainingType: null } && Mutators.IsCollectionsNamespace(candidate.ContainingNamespace);
            }
        }

        private static bool IsImmutableCollection(ITypeSymbol? type)
        {
            return type is not null && Mutators.IsCollectionsChild(type.ContainingNamespace, "Immutable");
        }

        // return local; in the function that declares the local ends that function, so the object no longer meets a
        // test or a use there, unless a lambda or local function that holds it runs later.
        private static bool IsOwnReturn(IOperation reference, ILocalSymbol local)
        {
            var parent = reference.Parent;
            while (parent is IConversionOperation { OperatorMethod: null } or IParenthesizedOperation)
                parent = parent.Parent;

            return parent is IReturnOperation { Kind: OperationKind.Return }
                   && SymbolEqualityComparer.Default.Equals(FunctionOf(parent), DeclaringFunction(local));
        }

        // The receiver of a call, property, indexer or array element access whose value is discarded or cannot share
        // the receiver's storage, or the collection of a foreach or of a spread, which copies the elements.
        private static bool IsReceiverUse(IOperation reference, ITypeSymbol type)
        {
            var child = reference;
            var parent = child.Parent;
            while (parent is IConversionOperation { OperatorMethod: null } or IParenthesizedOperation)
            {
                child = parent;
                parent = parent.Parent;
            }

            IOperation? result = parent switch
            {
                IInvocationOperation invocation when invocation.Instance == child => invocation,
                IArgumentOperation
                    {
                        Parameter.Ordinal: 0, Parent: IInvocationOperation { TargetMethod.IsExtensionMethod: true } invocation
                    } => invocation,
                IPropertyReferenceOperation property when property.Instance == child => property,
                IImplicitIndexerReferenceOperation indexer when indexer.Instance == child => indexer,
                IArrayElementReferenceOperation element when element.ArrayReference == child => element,
                IForEachLoopOperation loop when loop.Collection == child => loop,
                ISpreadOperation spread when spread.Operand == child => spread,
                _ => null
            };
            return result switch
            {
                null => false,
                IForEachLoopOperation or ISpreadOperation => true,
                _ => result.Parent is IExpressionStatementOperation || CannotShare(result.Type, type)
            };
        }

        // A value, a string, a collection of fixed size or an element: none of them is a view of the receiver.
        private static bool CannotShare(ITypeSymbol? result, ITypeSymbol receiver)
        {
            if (result is null)
                return false;

            if (result.IsValueType && result.TypeKind != TypeKind.TypeParameter || result.SpecialType == SpecialType.System_String
                                                                                || IsFixedSize(result))
                return true;

            if (receiver is INamedTypeSymbol named && IsSequenceOf(named, result))
                return true;

            foreach (var implemented in receiver.AllInterfaces)
                if (IsSequenceOf(implemented, result))
                    return true;

            return false;

            static bool IsSequenceOf(INamedTypeSymbol sequence, ITypeSymbol element)
            {
                return sequence is { Arity: 1, Name: "IEnumerable" or "IEnumerator", ContainingType: null }
                       && Mutators.IsCollectionsChild(sequence.ContainingNamespace, "Generic")
                       && SymbolEqualityComparer.Default.Equals(sequence.TypeArguments[0], element);
            }
        }
    }

    // The key under which writes to this, and aliases of it, are recorded for the fields of a struct.
    private static ISymbol ThisKey(ITypeSymbol type)
    {
        return type.OriginalDefinition;
    }

    private static IOperation? DeclaredValue(IVariableDeclaratorOperation declarator)
    {
        return (declarator.Initializer ?? (declarator.Parent as IVariableDeclarationOperation)?.Initializer)?.Value;
    }

    // The lambda or local function that holds the operation, or null for the member body.
    private static IMethodSymbol? FunctionOf(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            switch (parent)
            {
                case IAnonymousFunctionOperation lambda:
                    return lambda.Symbol;
                case ILocalFunctionOperation local:
                    return local.Symbol;
            }

        return null;
    }

    private static IMethodSymbol? DeclaringFunction(ISymbol symbol)
    {
        return symbol is ILocalSymbol or IParameterSymbol
               && symbol.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction } function
            ? function
            : null;
    }
}
