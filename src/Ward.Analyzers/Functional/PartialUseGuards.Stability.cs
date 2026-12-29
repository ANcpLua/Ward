using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

// Stability: whether a subject has the same value at the test and at the use.
internal static partial class PartialUseGuards
{
    private sealed partial class Guard
    {
        /// <summary>
        ///     True when nothing the member does changes the value of <paramref name="path" /> between the test and the
        ///     use (docs/rules/WD8302.md, stable). Code the member calls is held to its own rules.
        /// </summary>
        private bool Stable(Path path, IOperation test)
        {
            if (_registering)
                return true;

            if (path.Root is IParameterSymbol { RefKind: not RefKind.None } or ILocalSymbol { IsRef: true })
                return false;

            var symbols = WrittenAs(path).ToList();
            if (symbols.Any(symbol => _body.Aliased.Contains(symbol.OriginalDefinition)))
                return false;

            var sameFunction = SameFunction(test, _use);
            foreach (var symbol in symbols)
            {
                var writes = _body.Of(symbol);
                if (writes.Count == 0)
                    continue;

                if (!sameFunction || writes.All.Any(static write => write.Nested)
                                  || Between(writes, test).Any())
                    return false;
            }

            var storage = StorageOf(path);
            if (storage.Volatile)
                return false;

            // Shared storage and storage behind a getter can change while control is outside the member.
            if ((storage.Shared || storage.Dynamic || storage.DirectSize) && (!sameFunction || Left(test)))
                return false;

            if (storage.Dynamic)
                return !Changed(test, path);

            return !storage.DirectSize || !Changed(test, path, true);
        }

        /// <summary>True when the size of the collection is the same at the test and at the use.</summary>
        private bool SizeStable(IOperation test)
        {
            if (_collectionPath is not { } path || !Stable(path, test))
                return false;

            return _fixedSize || _registering
                   || SameFunction(test, _use) && !Left(test) && !Changed(test, path, HasDirectSize(_collection?.Type));
        }

        /// <summary>
        ///     True unless the use is the target of a store that runs other code of its assignment first, and that code
        ///     can change the size of a resizable collection. A setter checks the index when it runs: after the right
        ///     side of <c>c[i] = v</c>, <c>c[i] op= v</c> and <c>c[i] ??= v</c>, and after the whole right side of a
        ///     deconstruction into <c>c[i]</c>. A change there lies between the access and the check (docs/rules/WD8302.md,
        ///     stable).
        /// </summary>
        public bool StoreKeepsSize()
        {
            if (_fixedSize || _collectionPath is not { } path || StoreOf(_use) is not { } store)
                return true;

            if (RunsUserCode(store))
                return false;

            var end = store.Syntax.Span.End;
            var preserve = HasDirectSize(_collection?.Type);
            if (Left(_use, end) || Changed(_use, path, preserve, end))
                return false;

            // A value-type receiver passes its address before the right side runs (e.g. seg[0] = Reset(ref seg)), so
            // reassigning the struct variable on the right side changes the size the setter observes.
            if (_collection?.Type is { IsValueType: true }
                && WrittenAs(path).Any(symbol => Between(_body.Of(symbol), _use, end).Any()))
                return false;

            // A deconstruction stores its targets from left to right, so the store of an earlier target runs before
            // this one: a virtual or eventing setter there can change the collection.
            return store is not IDeconstructionAssignmentOperation
                   || !_body.Events.All.Any(change => change.Kind == EventKind.Change && change.Operation == store
                                                      && EarlierTargets(change) is { IsEmpty: false } earlier
                                                      && !_body.Independent(new Event(change.Operation, change.End, change.Kind,
                                                          change.Function, earlier, change.WritesStorage, change.Anytime), path.Root, preserve));
        }

        private ImmutableArray<IOperation> EarlierTargets(Event change)
        {
            var start = _use.Syntax.SpanStart;
            return change.Targets.Where(target => target.Syntax.Span.End <= start).ToImmutableArray();
        }

        // The assignment that stores into the use after it evaluates other code: c[i] = v, c[i] op= v, c[i] ??= v, or
        // a deconstruction with c[i] among its targets, and a ++ or -- whose operator is user code. A built-in ++ or
        // -- and a ref or out argument run nothing in between.
        private static IOperation? StoreOf(IOperation use)
        {
            if (use.Parent is IAssignmentOperation assignment && assignment.Target == use)
                return assignment;

            if (use.Parent is IIncrementOrDecrementOperation step && RunsUserCode(step))
                return step;

            var current = use;
            while (current.Parent is ITupleOperation tuple)
                current = tuple;

            return current != use && current.Parent is IDeconstructionAssignmentOperation deconstruction
                                  && deconstruction.Target == current
                ? deconstruction
                : null;
        }

        // The symbols whose writes change the path: its own, and for storage of a struct instance, this. That is a
        // field reached through this, or a primary-constructor parameter that the struct keeps.
        private IEnumerable<ISymbol> WrittenAs(Path path)
        {
            foreach (var symbol in path.Symbols)
                yield return symbol;

            if (path.Root is null && path.Members.FirstOrDefault() is { IsStatic: false, ContainingType: { IsValueType: true } self })
                yield return ThisKey(self);

            if (path.Root is IParameterSymbol { ContainingSymbol.ContainingType: { IsValueType: true } owner } parameter
                && IsCapturedPrimaryParameter(parameter))
                yield return ThisKey(owner);
        }

        /// <summary>
        ///     True when an await, a yield return or a function pointer call runs between the test and the use, or the
        ///     text position <paramref name="useEnd" /> where the use reads what the test read.
        /// </summary>
        private bool Left(IOperation test, int? useEnd = null)
        {
            return Between(_body.Events, test, useEnd).Any(static e => e.Kind == EventKind.Leave);
        }

        /// <summary>
        ///     True when the member writes storage, or makes a mutating call, that may hold what a size or a getter
        ///     on <paramref name="path" /> reads: between the test and the use, or anywhere in a lambda, local function
        ///     or delegate of the member other than the function that holds the use, since a call can run it at any
        ///     time. A write to a fresh local other than the path's root, or to the own storage of a value-type local or
        ///     parameter, reaches nothing the path reads.
        /// </summary>
        private bool Changed(IOperation test, Path path, bool preserveDirectSize = false, int? useEnd = null)
        {
            var own = FunctionOf(_use);
            return _body.Events.All.Any(e => e.Kind == EventKind.Change
                                             && (e.Anytime || !SymbolEqualityComparer.Default.Equals(e.Function, own))
                                             && !_body.Independent(e, path.Root, preserveDirectSize))
                   || Between(_body.Events, test, useEnd).Any(e => e.Kind == EventKind.Change
                                                                    && !_body.Independent(e, path.Root, preserveDirectSize));
        }

        /// <summary>The kinds of storage on <paramref name="path" /> that a write to its own symbols does not show.</summary>
        private Storage StorageOf(Path path)
        {
            var storage = new Storage();
            if (path.Root is IParameterSymbol parameter && IsCapturedPrimaryParameter(parameter))
                storage.Shared = true;

            var receiverType = path.Root switch
            {
                ILocalSymbol local => local.Type,
                IParameterSymbol rootParameter => rootParameter.Type,
                _ => path.Members.FirstOrDefault()?.ContainingType
            };
            var sharedReceiver = path.Root is null;
            foreach (var member in path.Members)
            {
                var shared = member.IsStatic || sharedReceiver || receiverType is { IsReferenceType: true };
                switch (member)
                {
                    case IFieldSymbol { IsReadOnly: false, IsConst: false } when shared:
                        storage.Shared = true;
                        break;
                    case IPropertySymbol property when SystemTypes.IsDeclaredInSystem(property.ContainingType)
                                                       && !property.ContainingType.IsExtension:
                        // A System property of an object reads state that the object's methods change, unless
                        // its size is fixed. A struct's property reads the struct's own storage.
                        if (property.IsStatic)
                            storage.Volatile = true;
                        else if (!IsFixedSize(receiverType) && receiverType is not { IsValueType: true, TypeKind: not TypeKind.TypeParameter })
                        {
                            if (property is { Name: "Count" or "Length", IsVirtual: false, IsOverride: false, IsAbstract: false, Parameters.IsEmpty: true }
                                && HasDirectSize(receiverType))
                                storage.DirectSize = true;
                            else
                                storage.Dynamic = true;
                        }
                        break;
                    case IPropertySymbol property when !_body.IsAutomatic(property):
                        storage.Dynamic = true;
                        break;
                    case IPropertySymbol { SetMethod.IsInitOnly: false } when shared:
                        storage.Shared = true;
                        break;
                }

                receiverType = member switch
                {
                    IFieldSymbol field => field.Type,
                    IPropertySymbol property => property.Type,
                    _ => null
                };
                sharedReceiver = false;
            }

            return storage;
        }

        // A primary-constructor parameter that a member other than the constructor reads is a field of the instance.
        private bool IsCapturedPrimaryParameter(IParameterSymbol parameter)
        {
            return parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
                   && constructor.DeclaringSyntaxReferences.Any(static reference => reference.GetSyntax() is TypeDeclarationSyntax)
                   && _body.Root is not (IFieldInitializerOperation or IPropertyInitializerOperation or IParameterInitializerOperation)
                   && !_body.Root.Syntax.AncestorsAndSelf().Any(static node => node is PrimaryConstructorBaseTypeSyntax);
        }

        // ---- Order ---------------------------------------------------------------------------------------------

        /// <summary>
        ///     The marks that can run after <paramref name="test" /> and before the use, or before the text position
        ///     <paramref name="useEnd" /> when the use reads what the test read later than where it ends.
        /// </summary>
        private IEnumerable<T> Between<T>(Timeline<T> timeline, IOperation test, int? useEnd = null) where T : Mark
        {
            if (timeline.Count == 0)
                yield break;

            var last = useEnd ?? _use.Syntax.Span.End;
            var seen = new HashSet<T>();
            foreach (var (start, end) in Ranges(test, last))
                foreach (var mark in timeline.EndingWithin(start, end))
                    if (seen.Add(mark) && Between(mark.Operation, mark.End, test, last))
                        yield return mark;
        }

        // The spans that can hold such marks: the text between the test and the use, the loops around the use that
        // repeat without the test, a for body before its incrementor, and the try block before a catch filter.
        private IEnumerable<(int Start, int End)> Ranges(IOperation test, int last)
        {
            yield return (test.Syntax.Span.End, last);
            foreach (var ancestor in _useAncestors)
            {
                if (ancestor is ILoopOperation loop && !InsideRepeated(test, loop))
                    yield return (loop.Syntax.Span.Start, loop.Syntax.Span.End);

                if (ancestor is IForLoopOperation forLoop && forLoop.AtLoopBottom.Any(step => Inside(_use, step))
                                                          && !Inside(test, forLoop.Body))
                    yield return (forLoop.Body.Syntax.Span.Start, forLoop.Body.Syntax.Span.End);

                if (CatchFilterTry(ancestor, test) is { } tryBlock)
                    yield return (tryBlock.Syntax.Span.Start, tryBlock.Syntax.Span.End);
            }
        }

        /// <summary>
        ///     True when <paramref name="operation" />, ending at <paramref name="end" />, can run after
        ///     <paramref name="test" /> and before the use, outside the test and the subjects the use reads: it ends
        ///     between them in the text, or a loop around the use
        ///     repeats it without repeating the test, or a <c>finally</c> runs it between a catch filter and its
        ///     handler. A <c>for</c> incrementor runs after the body.
        /// </summary>
        private bool Between(IOperation operation, int end, IOperation test, int last)
        {
            // Reading the subject, in the test or in the use, is no change between them.
            if (Inside(operation, test) || _subjectOperands.Any(operand => Inside(operation, operand)))
                return false;

            // A ref/out argument of _use itself is written when _use executes, not before _use reads its arguments;
            // an enclosing loop still catches it via InsideRepeated below.
            var between = test.Syntax.Span.End <= end && end <= last && !Inside(_use, operation)
                          && !(operation is IArgumentOperation && operation.Parent == _use);
            foreach (var ancestor in _useAncestors)
            {
                if (ancestor is IForLoopOperation loop)
                {
                    if (loop.Condition is { } condition && Inside(test, condition) && Inside(_use, loop.Body)
                        && loop.AtLoopBottom.Any(step => Inside(operation, step)))
                        between = false;

                    if (loop.AtLoopBottom.Any(step => Inside(_use, step)) && Inside(operation, loop.Body) && !Inside(test, loop.Body))
                        between = true;
                }

                if (ancestor is ILoopOperation repeated && InsideRepeated(operation, repeated) && !InsideRepeated(test, repeated))
                    return true;

                if (CatchFilterTry(ancestor, test) is { } tryBlock && Inside(operation, tryBlock))
                    return true;
            }

            return between;
        }

        // The try block whose finally clauses run after the catch filter that holds the test, before its handler.
        private IOperation? CatchFilterTry(IOperation ancestor, IOperation test)
        {
            return ancestor is ICatchClauseOperation { Filter: { } filter, Parent: ITryOperation tryOperation } clause
                   && Inside(test, filter) && Inside(_use, clause.Handler)
                ? tryOperation.Body
                : null;
        }

        // Inside the part of a loop that runs again: not the initializer of a for loop, not the collection of a foreach.
        private static bool InsideRepeated(IOperation operation, ILoopOperation loop)
        {
            if (!Inside(operation, loop))
                return false;

            return loop switch
            {
                IForLoopOperation forLoop => !forLoop.Before.Any(before => Inside(operation, before)),
                IForEachLoopOperation forEach => !Inside(operation, forEach.Collection),
                _ => true
            };
        }

        private static bool Inside(IOperation operation, IOperation container)
        {
            return operation.Syntax.SyntaxTree == container.Syntax.SyntaxTree
                   && container.Syntax.Span.Contains(operation.Syntax.Span);
        }

        private static bool SameFunction(IOperation first, IOperation second)
        {
            return SymbolEqualityComparer.Default.Equals(FunctionOf(first), FunctionOf(second));
        }
    }

    /// <summary>What a subject's path holds besides locals, by-value parameters and readonly storage.</summary>
    private sealed class Storage
    {
        // A field without readonly, a property with a set accessor or a captured primary-constructor parameter,
        // reachable from code outside the member.
        public bool Shared { get; set; }

        // A getter that computes its value, or a System property of an object whose size is not fixed: it reads
        // state that a write or a mutating call elsewhere can change.
        public bool Dynamic { get; set; }

        // A non-virtual Count or Length on a direct-size System collection (List<T>, builders, BitArray,
        // StringCollection, StringBuilder): unchanged by plain positional element writes.
        public bool DirectSize { get; set; }

        // A static property of a System type, such as DateTime.Now.
        public bool Volatile { get; set; }
    }

    private static bool IsDynamic(IOperation operation)
    {
        return operation.Type?.TypeKind == TypeKind.Dynamic;
    }

    /// <summary>
    ///     User code that a write runs after the access and before the setter: an operator of <c>op=</c>, <c>++</c> or
    ///     <c>--</c>, a conversion or implicit string formatting/concatenation inside the stored value or compound
    ///     operand, or a <c>Deconstruct</c> method, when user code declares it or <c>dynamic</c> binds it at run time.
    ///     An operator or conversion that a System type declares, as <c>TimeSpan + TimeSpan</c> or <c>int</c> to
    ///     <c>BigInteger</c>, runs none, unless it is an abstract or virtual member of a generic math interface, which
    ///     runs the type argument's own operator.
    /// </summary>
    private static bool RunsUserCode(IOperation write)
    {
        return write switch
        {
            ICompoundAssignmentOperation compound => IsUserMethod(compound.OperatorMethod) || IsUserConversion(compound.InConversion)
                                                                                            || IsUserConversion(compound.OutConversion)
                                                                                            || IsDynamic(compound.Target)
                                                                                            || IsDynamic(compound.Value)
                                                                                            || RunsImplicitUserCode(compound.Value)
                                                                                            || CallsUserToStringOnConcat(compound),
            IIncrementOrDecrementOperation step => IsUserMethod(step.OperatorMethod) || IsDynamic(step.Target),
            ISimpleAssignmentOperation simple => RunsImplicitUserCode(simple.Value),
            ICoalesceAssignmentOperation coalesce => RunsImplicitUserCode(coalesce.Value),
            IDeconstructionAssignmentOperation deconstruction => CallsUserCode(deconstruction),
            _ => false
        };
    }

    // The Deconstruct that the compiler writes for a positional record reads the record's positional properties; when
    // the compiler writes their getters too, they read the backing fields and run no user code. A property the record
    // declares with a getter of its own, or one from metadata, counts as user code.
    private static bool IsSynthesizedRecordDeconstruct(IMethodSymbol method)
    {
        return method is { IsImplicitlyDeclared: true, Name: "Deconstruct", ContainingType: { IsRecord: true } record }
               && method.Parameters.All(parameter => record.GetMembers(parameter.Name).OfType<IPropertySymbol>()
                                                        .Any(static property => property.GetMethod is { IsImplicitlyDeclared: true }));
    }

    private static bool IsUserMethod(IMethodSymbol? method)
    {
        return method is not null && (method.IsAbstract || method.IsVirtual || !SystemTypes.IsDeclaredInSystem(method.ContainingType));
    }

    private static bool IsUserConversion(CommonConversion conversion)
    {
        return conversion.IsUserDefined && (conversion.MethodSymbol is null || IsUserMethod(conversion.MethodSymbol));
    }

    private static bool IsDirectUserConversion(IConversionOperation conversion)
    {
        return conversion.Conversion.IsUserDefined && IsUserConversion(conversion.Conversion)
               || conversion.Operand.Type?.TypeKind == TypeKind.Dynamic
               && conversion.Type is { SpecialType: not SpecialType.System_Object, TypeKind: not TypeKind.Dynamic };
    }

    // Any user-defined conversion, conversion from dynamic to a type other than object, or implicit string
    // concatenation / interpolation calling user ToString() or IFormattable / ISpanFormattable, executed while
    // evaluating value (stopping at nested lambdas and local functions, whose bodies do not run during the store).
    private static bool RunsImplicitUserCode(IOperation value)
    {
        var pending = new Stack<(IOperation Node, int Depth)>();
        pending.Push((value, 0));
        while (pending.Count > 0)
        {
            var (node, depth) = pending.Pop();
            if (depth > NestingDepth)
                return true;

            if (node is IAnonymousFunctionOperation or ILocalFunctionOperation)
                continue;

            if (node is IConversionOperation conversion && IsDirectUserConversion(conversion))
                return true;

            // The conversion of what stands left of ?? is no operation of its own.
            if (node is ICoalesceOperation coalesce && IsUserConversion(coalesce.ValueConversion))
                return true;

            if (node is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.SpecialType: SpecialType.System_String } binary
                && (CallsUserToString(binary.LeftOperand, false, 0) || CallsUserToString(binary.RightOperand, false, 0)))
                return true;

            if (node is IInterpolationOperation { Parent: IInterpolatedStringOperation { Type.SpecialType: SpecialType.System_String } } interpolation
                && CallsUserToString(interpolation.Expression, true, 0))
                return true;

            foreach (var child in node.ChildOperations)
                pending.Push((child, depth + 1));
        }

        return false;
    }

    // string += operand lowers to string.Concat(object, object) when operand is not a string, calling virtual ToString().
    private static bool CallsUserToStringOnConcat(ICompoundAssignmentOperation compound)
    {
        return compound is { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.SpecialType: SpecialType.System_String }
               && CallsUserToString(compound.Value, false, 0);
    }

    private static bool CallsUserToString(IOperation operand, bool forInterpolation, int depth)
    {
        if (depth > 8)
            return true;

        var current = operand;
        while (true)
        {
            if (current is IParenthesizedOperation parenthesized)
            {
                current = parenthesized.Operand;
                continue;
            }

            if (current.ConstantValue is { HasValue: true, Value: null }
                || current is IDefaultValueOperation { Type: { } defaultType }
                   && (defaultType.IsReferenceType
                       || defaultType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }))
                return false;

            if (HasKnownSafeToString(current.Type, forInterpolation, 0))
                return false;

            if (current is IConversionOperation { OperatorMethod: null, IsTryCast: false, Conversion.IsUserDefined: false } conversion
                && (conversion.Conversion.IsIdentity
                    || conversion.Operand.Type is { IsValueType: true } && conversion.Type is { IsReferenceType: true }
                    || conversion.IsImplicit && conversion.Operand.Type is ITypeParameterSymbol
                    || conversion.Conversion.IsReference
                       && (conversion.IsImplicit || conversion.Operand.Type is { IsSealed: true })))
            {
                current = conversion.Operand;
                continue;
            }

            var alternatives = SyntaxFacts.Alternatives(current);
            return alternatives.IsEmpty
                   || alternatives.Any(alternative => CallsUserToString(alternative, forInterpolation, depth + 1));
        }
    }

    private static bool HasKnownSafeToString(ITypeSymbol? type, bool forInterpolation, int depth)
    {
        if (type is null || depth > 8)
            return false;

        if (type.TypeKind == TypeKind.Enum || type.SpecialType == SpecialType.System_Enum
            || type is IArrayTypeSymbol or { TypeKind: TypeKind.Delegate })
            return true;

        if (type is ITypeParameterSymbol typeParameter)
            return HasEnumConstraint(typeParameter, 0);

        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } nullable)
            return HasKnownSafeToString(nullable.TypeArguments[0], forInterpolation, depth + 1);

        if (SystemTypes.IsBuiltInIntegral(type)
            || type.SpecialType is SpecialType.System_String or SpecialType.System_Char or SpecialType.System_Boolean
                or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal)
            return true;

        if (type is not INamedTypeSymbol named)
            return false;

        if (named.IsTupleType)
            return named.TupleElements.All(element => HasKnownSafeToString(element.Type, false, depth + 1));

        if (SystemTypes.IsSystemNamespace(named.ContainingNamespace) && named.Name == "ValueTuple")
            return named.TypeArguments.All(argument => HasKnownSafeToString(argument, false, depth + 1));

        if (!named.IsValueType && !named.IsSealed)
            return false;

        // DefaultInterpolatedStringHandler.AppendFormatted<T> calls ISpanFormattable.TryFormat / IFormattable.ToString
        // even when object.ToString() is not overridden.
        if (forInterpolation && !SystemTypes.IsDeclaredInSystem(named) && ImplementsFormattable(named))
            return false;

        var toString = EffectiveToString(named);
        if (toString is null || toString.ContainingType.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType)
            return true;

        if (toString.IsImplicitlyDeclared && toString.ContainingType.IsRecord)
            return HasSafeSynthesizedRecordToString(named, depth + 1);

        if (!SystemTypes.IsDeclaredInSystem(toString.ContainingType))
            return false;

        if (SystemTypes.IsNamed(named, "System.Collections.Generic", "KeyValuePair", 2))
            return HasKnownSafeToString(named.TypeArguments[0], false, depth + 1)
                   && HasKnownSafeToString(named.TypeArguments[1], false, depth + 1);

        if (SystemTypes.IsSystemNamespace(named.ContainingNamespace)
            && named.Arity == 1
            && named.Name is "Span" or "ReadOnlySpan" or "Memory" or "ReadOnlyMemory")
            return true;

        return IsSafeSystemToString(named);
    }

    private static bool HasEnumConstraint(ITypeParameterSymbol parameter, int depth)
    {
        if (depth > 16)
            return false;

        foreach (var constraint in parameter.ConstraintTypes)
        {
            if (constraint.SpecialType == SpecialType.System_Enum)
                return true;

            if (constraint is ITypeParameterSymbol chained && HasEnumConstraint(chained, depth + 1))
                return true;
        }

        return false;
    }

    private static bool ImplementsFormattable(INamedTypeSymbol type)
    {
        foreach (var iface in type.AllInterfaces)
            if (SystemTypes.IsSystemNamespace(iface.ContainingNamespace)
                && iface.Name is "IFormattable" or "ISpanFormattable" or "IUtf8SpanFormattable"
                && iface.Arity == 0)
                return true;

        return false;
    }

    private static IMethodSymbol? EffectiveToString(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers("ToString"))
                if (member is IMethodSymbol
                    {
                        IsStatic: false,
                        Parameters.IsEmpty: true,
                        Arity: 0,
                        ReturnType.SpecialType: SpecialType.System_String,
                        IsAbstract: false
                    } method
                    && (method.IsOverride || current.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType))
                    return method;
        }

        return null;
    }

    // A compiler-synthesized record ToString() calls PrintMembers(StringBuilder), which reads every public instance
    // field and readable non-indexer property in the hierarchy and formats each value through ToString().
    private static bool HasSafeSynthesizedRecordToString(INamedTypeSymbol record, int depth)
    {
        for (var current = record;
             current is not null && current.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);
             current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member.IsStatic)
                    continue;

                switch (member)
                {
                    case IMethodSymbol { Name: "PrintMembers", Parameters.Length: 1 } print
                        when Mutators.IsStringBuilder(print.Parameters[0].Type) && !print.IsImplicitlyDeclared:
                        return false;
                    case IPropertySymbol { Name: "EqualityContract" } contract
                        when contract.GetMethod is not { IsImplicitlyDeclared: true }:
                        return false;
                    case IPropertySymbol { DeclaredAccessibility: Accessibility.Public, IsIndexer: false, GetMethod: { } getter } property:
                        // A positional property or an automatic one ({ get; init; }) reads its backing field.
                        if (!getter.IsImplicitlyDeclared && !Body.ComputeAutomatic(property.OriginalDefinition.PartialImplementationPart ?? property.OriginalDefinition)
                            || !HasKnownSafeToString(property.Type, false, depth))
                            return false;
                        break;
                    case IFieldSymbol { DeclaredAccessibility: Accessibility.Public, IsConst: false } field:
                        if (!HasKnownSafeToString(field.Type, false, depth))
                            return false;
                        break;
                }
            }
        }

        return true;
    }

    private static bool IsSafeSystemToString(INamedTypeSymbol named)
    {
        return SystemTypes.IsSystemNamespace(named.ContainingNamespace)
               && named.Arity == 0
               && named.Name is "Guid" or "DateTime" or "DateTimeOffset" or "TimeSpan" or "DateOnly" or "TimeOnly"
                   or "Int128" or "UInt128" or "Half" or "Version" or "Range" or "Index"
               || Mutators.IsStringBuilder(named)
               || SystemTypes.IsNamed(named, "System.Text", "Rune")
               || SystemTypes.IsNamed(named, "System.Numerics", "BigInteger")
               || SystemTypes.IsNamed(named, "System.Numerics", "Complex")
               || SystemTypes.IsNamed(named, "System.Numerics", "BFloat16")
               || SystemTypes.IsNamed(named, "System.Numerics", "Decimal32")
               || SystemTypes.IsNamed(named, "System.Numerics", "Decimal64")
               || SystemTypes.IsNamed(named, "System.Numerics", "Decimal128")
               || SystemTypes.IsNamed(named, "System.Numerics", "Vector2")
               || SystemTypes.IsNamed(named, "System.Numerics", "Vector3")
               || SystemTypes.IsNamed(named, "System.Numerics", "Vector4")
               || SystemTypes.IsNamed(named, "System.Numerics", "Matrix3x2")
               || SystemTypes.IsNamed(named, "System.Numerics", "Matrix4x4")
               || SystemTypes.IsNamed(named, "System.Numerics", "Quaternion")
               || SystemTypes.IsNamed(named, "System.Numerics", "Plane")
               || SystemTypes.IsNamed(named, "System.Runtime.InteropServices", "NFloat")
               || SystemTypes.IsNamed(named, "System.Text.Json", "JsonElement")
               || SystemTypes.IsNamed(named, "System.Text.Json", "JsonEncodedText");
    }

    // A deconstruction that calls a Deconstruct method of user code, or converts/formats an element by user code, on
    // any level. A tuple value is taken apart by its fields, and a Deconstruct method of a System type, as of
    // KeyValuePair, runs no user code. GetDeconstructionInfo leaves out target-typed element conversions inside tuple
    // literals, so the right side is scanned as well.
    private static bool CallsUserCode(IDeconstructionAssignmentOperation deconstruction)
    {
        if (deconstruction.Syntax is not AssignmentExpressionSyntax syntax || deconstruction.SemanticModel is not { } model)
            return true;

        if (RunsImplicitUserCode(deconstruction.Value))
            return true;

        return Calls(Microsoft.CodeAnalysis.CSharp.CSharpExtensions.GetDeconstructionInfo(model, syntax), 0);

        static bool Calls(Microsoft.CodeAnalysis.CSharp.DeconstructionInfo info, int depth)
        {
            if (depth > NestingDepth || IsUserMethod(info.Method) && !IsSynthesizedRecordDeconstruct(info.Method!)
                || info.Conversion is { IsDynamic: true }
                || info.Conversion is { IsUserDefined: true, MethodSymbol: var method } && (method is null || IsUserMethod(method)))
                return true;

            foreach (var nested in info.Nested)
                if (Calls(nested, depth + 1))
                    return true;

            return false;
        }
    }

    private const int NestingDepth = 100;

    // The size of these collections never changes; only a new value in the variable changes it.
    private static bool IsFixedSize(ITypeSymbol? type)
    {
        if (type is IArrayTypeSymbol || type?.SpecialType == SpecialType.System_String
                                     || Mutators.IsSystemType(type, "Span", 1) || Mutators.IsSystemType(type, "ReadOnlySpan", 1))
            return true;

        if (type is null || Mutators.IsNestedBuilder(type))
            return false;

        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
            if (Mutators.IsCollectionsChild(ns, "Immutable") || Mutators.IsCollectionsChild(ns, "Frozen"))
                return true;

        return false;
    }

    // Concrete System collections whose Count/Length and int indexer are non-virtual direct storage operations:
    // an in-range positional write replaces an element without running user code or changing any collection's size.
    private static bool HasDirectSize(ITypeSymbol? type)
    {
        if (type is null)
            return false;

        return SystemTypes.IsNamed(type, "System.Collections.Generic", "List", 1)
               || SystemTypes.IsNamed(type, "System.Collections", "BitArray")
               || SystemTypes.IsNamed(type, "System.Collections.Specialized", "StringCollection")
               || Mutators.IsStringBuilder(type)
               || type is INamedTypeSymbol { Name: "Builder", ContainingType: { } owner }
                  && (SystemTypes.IsNamed(owner, "System.Collections.Immutable", "ImmutableArray", 1)
                      || SystemTypes.IsNamed(owner, "System.Collections.Immutable", "ImmutableList", 1));
    }
}
