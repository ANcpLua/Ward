using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     Decides whether the conditions on the way to a partial operation keep every failing value of its subjects
///     away from it (docs/rules/WD8302.md). A use is guarded when its subjects are stable and no
///     bad state that agrees with the known facts satisfies the path condition, read in three-valued logic.
///     This file holds the subjects, the bad states and the known facts. The other parts: the path condition
///     (<c>PathCondition</c>), the reading of conditions (<c>Conditions</c>), stability (<c>Stability</c>), the index
///     of a member body (<c>Body</c>) and the search for a bad state (<c>Search</c>).
/// </summary>
internal static partial class PartialUseGuards
{
    /// <summary>A positional read <c>c[i]</c>, <c>c[^k]</c> or <c>c[a..b]</c>, or a write to <c>c[i]</c> or <c>c[^k]</c>.</summary>
    public static bool GuardsPosition(IOperation use, IOperation? collection, ImmutableArray<IOperation> indices)
    {
        if (collection is null || indices.Length != 1)
            return false;

        var guard = new Guard(use, collection);
        return guard.PositionFailure(indices[0]) is { } bad && guard.StoreKeepsSize() && guard.Excludes(bad);
    }

    /// <summary>
    ///     True when no array of a derived element type can stand in for <paramref name="array" /> where the use needs
    ///     it as <paramref name="required" />: the element type admits none, or the array is a local that holds, from its
    ///     only assignment, its initializer, an array that the initializer creates with exactly that type
    ///     (<c>new T[n]</c>, an array initializer or a collection expression), while nothing aliases the local
    ///     (docs/rules/WD8302.md, covariant arrays). A conversion between the creation and the use, as in
    ///     <c>((object[])names)[0]</c>, leaves the array of its created type.
    /// </summary>
    public static bool IsExactArray(IOperation use, IOperation array, IArrayTypeSymbol required)
    {
        if (!AdmitsDerivedArray(required.ElementType))
            return true;

        // The null constant is no array, and an array created in place has the type it is created with.
        var operand = Unwrap(array);
        if (operand is { ConstantValue: { HasValue: true, Value: null } })
            return true;

        return operand switch
        {
            IArrayCreationOperation or ICollectionExpressionOperation => SymbolEqualityComparer.Default.Equals(operand.Type, required),
            IFieldReferenceOperation { Field: { IsReadOnly: true, RefKind: RefKind.None } field }
                when SymbolEqualityComparer.Default.Equals(field.Type, required) => IsCreatedReadonlyField(use, field),
            _ => new Guard(use, array).CreatedAs(required)
        };
    }

    // Per field definition: whether every value it receives is an array created with exactly its declared type.
    private static readonly ConditionalWeakTable<IFieldSymbol, StrongBox<bool>> CreatedFields = new();

    /// <summary>
    ///     True when every value the readonly <paramref name="field" /> receives is an array that its initializer or a
    ///     plain assignment creates with exactly the field's declared type (<c>new T[n]</c>, an array initializer or a
    ///     collection expression), and nothing takes a reference to it. The compiler admits a write to a readonly field
    ///     only in its initializer and in the constructors and init accessors of its own type, and a copy of an instance
    ///     (<c>this = other</c> in a struct, <c>with</c>, a memberwise clone) carries a field of another instance that
    ///     held to the same, so the declarations of the type, in every file of the compilation, hold every write. A
    ///     field of a referenced assembly is not read (docs/rules/WD8302.md, covariant arrays).
    /// </summary>
    private static bool IsCreatedReadonlyField(IOperation use, IFieldSymbol field)
    {
        var definition = field.OriginalDefinition;
        if (use.SemanticModel is not { } model || definition.IsImplicitlyDeclared
            || definition.ContainingType.DeclaringSyntaxReferences.IsEmpty)
            return false;

        return CreatedFields.GetValue(definition, _ => new StrongBox<bool>(ReceivesOnlyCreations(model, definition))).Value;
    }

    private static bool ReceivesOnlyCreations(SemanticModel useModel, IFieldSymbol field)
    {
        // The type can be declared in several files (a partial class); each is read through its own semantic model, as
        // EntryRule reads a declaration in another file.
        var models = new Dictionary<SyntaxTree, SemanticModel> { [useModel.SyntaxTree] = useModel };
        SemanticModel ModelOf(SyntaxTree tree)
        {
            if (!models.TryGetValue(tree, out var model))
                models[tree] = model = useModel.Compilation.GetSemanticModel(tree);

            return model;
        }

        foreach (var reference in field.DeclaringSyntaxReferences)
            if (reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: { } initializer }
                && (ModelOf(reference.SyntaxTree).GetOperation(initializer) is not IFieldInitializerOperation { Value: var value }
                    || !CreatesExactly(value, field.Type)))
                return false;

        foreach (var reference in field.ContainingType.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax() is not TypeDeclarationSyntax type)
                return false;

            var model = ModelOf(reference.SyntaxTree);
            foreach (var member in type.Members)
                foreach (var root in Roots(member))
                {
                    if (model.GetOperation(root) is not { } operation)
                        continue;

                    var body = new Body(operation);
                    if (body.Aliased.Contains(field))
                        return false;

                    foreach (var write in body.Of(field).All)
                        if (write.Operation is not ISimpleAssignmentOperation { IsRef: false } assignment
                            || Unwrap(assignment.Target) is not IFieldReferenceOperation
                            || !CreatesExactly(assignment.Value, field.Type))
                            return false;
                }
        }

        return true;
    }

    // The syntax of a member whose operations can write a field of its type: a body or an initializer. A nested type
    // cannot write a readonly field of the type around it.
    private static IEnumerable<SyntaxNode> Roots(MemberDeclarationSyntax member)
    {
        switch (member)
        {
            case BaseMethodDeclarationSyntax method:
                yield return method;
                break;
            case BasePropertyDeclarationSyntax property:
                if (property.AccessorList is { } accessors)
                    foreach (var accessor in accessors.Accessors)
                        yield return accessor;

                if (property is PropertyDeclarationSyntax { ExpressionBody: { } arrow })
                    yield return arrow;
                else if (property is IndexerDeclarationSyntax { ExpressionBody: { } indexerArrow })
                    yield return indexerArrow;

                if (property is PropertyDeclarationSyntax { Initializer: { } propertyInitializer })
                    yield return propertyInitializer;
                break;
            case BaseFieldDeclarationSyntax fields:
                foreach (var variable in fields.Declaration.Variables)
                    if (variable.Initializer is { } fieldInitializer)
                        yield return fieldInitializer;
                break;
        }
    }

    private static bool CreatesExactly(IOperation value, ITypeSymbol type)
    {
        var created = Unwrap(value);
        return created is IArrayCreationOperation or ICollectionExpressionOperation
               && SymbolEqualityComparer.Default.Equals(created.Type, type);
    }

    /// <summary>An array of <paramref name="element" /> is exactly of its static type at run time, whatever holds it.</summary>
    public static bool AdmitsNoDerivedArray(ITypeSymbol element)
    {
        return !AdmitsDerivedArray(element);
    }

    /// <summary>
    ///     True when the array behind an <see cref="ArraySegment{T}" /> cannot be an array of a derived element type:
    ///     <paramref name="elementType" /> admits none, or <paramref name="segment" /> is (directly, or through a local
    ///     assigned only by its initializer and not aliased) <c>default</c>, <c>new ArraySegment&lt;T&gt;()</c>,
    ///     <c>ArraySegment&lt;T&gt;.Empty</c>, or constructed or implicitly converted from an array that
    ///     <see cref="IsExactArray" /> proves exact.
    /// </summary>
    public static bool IsExactArraySegment(IOperation use, IOperation segment, ITypeSymbol elementType, Compilation compilation)
    {
        return !AdmitsDerivedArray(elementType)
               || new Guard(use, null).CreatedAsExactSegment(segment, compilation.CreateArrayTypeSymbol(elementType));
    }

    // Arrays of reference types are covariant: an E[] can be an array of a type derived from E or implementing it, and
    // the runtime checks each write into it and each writable span or memory over it. A sealed class, a value type, a
    // type parameter constrained to value types and System.Enum, from which only value types derive, admit no such array.
    private static bool AdmitsDerivedArray(ITypeSymbol element)
    {
        return element switch
        {
            IArrayTypeSymbol inner => AdmitsDerivedArray(inner.ElementType),
            ITypeParameterSymbol parameter => !HasNonCovariantConstraint(parameter, 0),
            { SpecialType: SpecialType.System_Enum } => false,
            { IsReferenceType: true } => !element.IsSealed,
            _ => false
        };
    }

    private static bool HasNonCovariantConstraint(ITypeParameterSymbol parameter, int depth)
    {
        if (depth > 16)
            return false;

        if (parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint)
            return true;

        foreach (var constraint in parameter.ConstraintTypes)
        {
            if (constraint.SpecialType == SpecialType.System_Enum || constraint.IsValueType)
                return true;

            if (constraint is ITypeParameterSymbol chained && HasNonCovariantConstraint(chained, depth + 1))
                return true;
        }

        return false;
    }

    /// <summary>Integer or <c>decimal</c> division and remainder: the bad state is a zero divisor.</summary>
    public static bool GuardsDivisor(IOperation use, IOperation divisor)
    {
        var guard = new Guard(use, null);
        return guard.DivisorFailure(divisor) is { } bad && guard.Excludes(bad);
    }

    /// <summary>An array creation <c>new T[size]</c>: the bad state is a negative size.</summary>
    public static bool GuardsArraySize(IOperation use, IOperation size)
    {
        var guard = new Guard(use, null);
        return guard.SizeFailure(size) is { } bad && guard.Excludes(bad);
    }

    /// <summary><c>Nullable&lt;T&gt;.Value</c>: the bad state is a null receiver.</summary>
    private static bool GuardsNullableValue(IPropertyReferenceOperation use)
    {
        var guard = new Guard(use, null);
        return guard.NullSubject(use.Instance) && guard.Excludes(Formula.True);
    }

    /// <summary>The model of one use: its subjects, the body that holds it and the conditions that lead to it.</summary>
    private sealed partial class Guard
    {
        private const int SizeVariable = 1;

        // How deeply conditions, patterns and values may nest before the rule reads them as unknown.
        private const int NestingLimit = 100;

        // How many atoms the path condition may hold before the rule gives up and reports the use.
        private const int AtomLimit = 1024;

        private readonly IOperation _use;
        private readonly Compilation _compilation;
        private readonly ImmutableArray<IOperation> _useAncestors;
        private readonly Body _body;

        // Variable 0 is the constant zero. With a collection, variable 1 is its size n.
        private readonly List<Variable> _variables = [new(null, null)];
        // The operands the use reads its subjects from. Reading a subject is not a change between test and use.
        private readonly List<IOperation> _subjectOperands = [];
        private readonly IOperation? _collection;
        private readonly Path? _collectionPath;
        private readonly bool _fixedSize;
        private readonly bool _hasSize;
        // What the creation of the collection states about its size: the size operand of new T[size], or the
        // number of elements it lists.
        private readonly IOperation? _createdSize;
        private readonly int? _createdCount;
        private IOperation? _nullSubject;
        private Path? _nullPath;
        private Dictionary<ILocalSymbol, Linear?>? _hoisted;
        private bool _registering;
        private int _depth;
        private int _atoms;
        private bool _gaveUp;

        public Guard(IOperation use, IOperation? collection)
        {
            _use = use;
            _compilation = use.SemanticModel?.Compilation
                           ?? throw new InvalidOperationException("An analyzed operation has a semantic model.");
            var ancestors = ImmutableArray.CreateBuilder<IOperation>();
            var root = use;
            for (var parent = use.Parent; parent is not null; parent = parent.Parent)
            {
                ancestors.Add(parent);
                root = parent;
            }

            _useAncestors = ancestors.ToImmutable();
            _body = Bodies.GetValue(root, static body => new Body(body));
            if (collection is null)
                return;

            _variables.Add(new Variable(null, null));
            _hasSize = true;
            _subjectOperands.Add(collection);
            var unwrapped = Unwrap(collection);
            if (unwrapped is not null && PathOf(unwrapped) is { } path)
            {
                _collection = unwrapped;
                _collectionPath = path;
            }

            _fixedSize = IsFixedSize(collection.Type);
            (_createdSize, _createdCount) = Creation();
            if (_createdSize is null)
                return;

            // The size operand joins the variables of the search, as an index does.
            _registering = true;
            try
            {
                Numeric(_createdSize);
            }
            finally
            {
                _registering = false;
            }
        }

        // ---- Subjects ----------------------------------------------------------------------------------------

        /// <summary>The bad states of a positional read through <paramref name="index" />, or null if not understood.</summary>
        public Formula? PositionFailure(IOperation index)
        {
            var n = Linear.Of(SizeVariable);
            _subjectOperands.Add(index);
            _registering = true;
            try
            {
                switch (index)
                {
                    case IRangeOperation range:
                        if (Endpoint(range.LeftOperand, Linear.Zero) is not { } start
                            || Endpoint(range.RightOperand, n) is not { } end)
                            return null;

                        return Formula.Or(Compare(start, BinaryOperatorKind.LessThan, Linear.Zero),
                            Compare(end, BinaryOperatorKind.GreaterThan, n),
                            Compare(start, BinaryOperatorKind.GreaterThan, end));
                    case IUnaryOperation { OperatorKind: UnaryOperatorKind.Hat } fromEnd:
                        return Numeric(fromEnd.Operand) is { } k
                            ? Formula.Or(Compare(k, BinaryOperatorKind.LessThan, Linear.Constant(1)),
                                Compare(k, BinaryOperatorKind.GreaterThan, n))
                            : null;
                    default:
                        return FromStart(index) is { } i
                            ? Formula.Or(Compare(i, BinaryOperatorKind.LessThan, Linear.Zero),
                                Compare(i, BinaryOperatorKind.GreaterThanOrEqual, n))
                            : null;
                }
            }
            finally
            {
                _registering = false;
            }

            Linear? Endpoint(IOperation? operand, Linear omitted)
            {
                return operand switch
                {
                    null => omitted,
                    IUnaryOperation { OperatorKind: UnaryOperatorKind.Hat } hat => Numeric(hat.Operand) is { } k ? n.Minus(k) : null,
                    _ => FromStart(operand)
                };
            }
        }

        private Linear? FromStart(IOperation index)
        {
            if (index is IConversionOperation { OperatorMethod.ContainingType: { } owner } conversion
                && Mutators.IsSystemType(owner, "Index"))
                return Numeric(conversion.Operand);

            return SystemTypes.IsBuiltInIntegral(index.Type) ? Numeric(index) : null;
        }

        /// <summary>
        ///     What the creation of an array states about its size, when the collection is a local that holds the
        ///     array from its only assignment, its initializer, and nothing aliases the local: the size operand of
        ///     <c>new T[size]</c>, or the number of elements that an array initializer or a collection expression
        ///     without a spread lists. An array keeps its size, so the local has that size wherever it is read.
        /// </summary>
        private (IOperation? Size, int? Count) Creation()
        {
            if (_collection is not ILocalReferenceOperation { Local: { IsRef: false } local }
                || !_body.Declarators.TryGetValue(local, out var declarator)
                || _body.Of(local).Count != 0 || _body.Aliased.Contains(local))
                return default;

            return Unwrap(DeclaredValue(declarator)) switch
            {
                IArrayCreationOperation { DimensionSizes.Length: 1, Initializer: { } initializer } => (null, initializer.ElementValues.Length),
                IArrayCreationOperation { DimensionSizes.Length: 1 } creation => (creation.DimensionSizes[0], null),
                ICollectionExpressionOperation { Type: IArrayTypeSymbol { IsSZArray: true } } expression
                    when !expression.Elements.Any(static element => element is ISpreadOperation) => (null, expression.Elements.Length),
                _ => default
            };
        }

        /// <summary>The array of the use is a local created with exactly <paramref name="required" /> (<see cref="PartialUseGuards.IsExactArray" />).</summary>
        public bool CreatedAs(IArrayTypeSymbol required)
        {
            if (_collection is not ILocalReferenceOperation { Local: { IsRef: false } local }
                || !_body.Declarators.TryGetValue(local, out var declarator)
                || _body.Of(local).Count != 0 || _body.Aliased.Contains(local))
                return false;

            var created = Unwrap(DeclaredValue(declarator));
            return created is IArrayCreationOperation or ICollectionExpressionOperation
                   && SymbolEqualityComparer.Default.Equals(created.Type, required);
        }

        /// <summary>The segment is empty or built from an exact <paramref name="required" /> array (<see cref="PartialUseGuards.IsExactArraySegment" />).</summary>
        public bool CreatedAsExactSegment(IOperation segment, IArrayTypeSymbol required)
        {
            var candidate = Unwrap(segment);
            if (candidate is ILocalReferenceOperation { Local: { IsRef: false } local })
            {
                if (!_body.Declarators.TryGetValue(local, out var declarator)
                    || _body.Of(local).Count != 0 || _body.Aliased.Contains(local))
                    return false;

                candidate = Unwrap(DeclaredValue(declarator));
            }

            switch (candidate)
            {
                case IDefaultValueOperation:
                    return true;
                case IPropertyReferenceOperation { Instance: null, Property: { Name: "Empty", ContainingType: { } emptyOwner } }
                    when Mutators.IsSystemType(emptyOwner, "ArraySegment", 1):
                    return true;
                case IObjectCreationOperation { Constructor.ContainingType: { } ctorOwner } creation
                    when Mutators.IsSystemType(ctorOwner, "ArraySegment", 1):
                    if (creation.Arguments.IsEmpty)
                        return true;

                    foreach (var argument in creation.Arguments)
                        if (argument.Parameter?.Name == "array")
                            return IsExactArray(_use, argument.Value, required);

                    return false;
                case IConversionOperation
                    {
                        OperatorMethod: { Name: "op_Implicit", ContainingType: { } convOwner },
                        Operand: { Type: IArrayTypeSymbol } operand
                    } when Mutators.IsSystemType(convOwner, "ArraySegment", 1):
                    return IsExactArray(_use, operand, required);
                default:
                    return false;
            }
        }

        // The size the creation states, read as a condition reads a value: a size operand that the member writes
        // between the creation and the use says nothing.
        private Linear? CreatedSize()
        {
            if (_createdCount is { } count)
                return Linear.Constant(count);

            return _createdSize is null ? null : Numeric(_createdSize);
        }

        /// <summary>The bad state of a division: the divisor is zero. Null if the divisor is not understood.</summary>
        public Formula? DivisorFailure(IOperation divisor)
        {
            Linear? value;
            _subjectOperands.Add(divisor);
            _registering = true;
            try
            {
                value = Numeric(divisor);
            }
            finally
            {
                _registering = false;
            }

            // A decimal variable keeps its exact bounds, so d - 0.5m == 0 is the state d = 0.5.
            return value is { VariableCount: <= 1 } ? Compare(value, BinaryOperatorKind.Equals, Linear.Zero) : null;
        }

        /// <summary>The bad state of an array creation: the size is negative. Null if the size is not understood.</summary>
        public Formula? SizeFailure(IOperation size)
        {
            _subjectOperands.Add(size);
            _registering = true;
            try
            {
                if (Numeric(size) is not { } value)
                    return null;

                // The search bounds differences of two variables, so it cannot add up a sum of sizes such as
                // a.Length + b.Length; each term is at least its known lower bound.
                return value.VariableCount > 1 && LowerBound(value) is >= 0
                    ? Formula.False
                    : Compare(value, BinaryOperatorKind.LessThan, Linear.Zero);
            }
            finally
            {
                _registering = false;
            }
        }

        // The least value of a sum whose variables all have a positive coefficient and a known lower bound: 0 for a
        // size or an unsigned value, k for a local that holds a size plus k. Null for any other sum.
        private decimal? LowerBound(Linear value)
        {
            var low = value.Offset;
            foreach (var term in value.Terms)
            {
                if (term.Value <= 0 || _variables[term.Key] is not { Path: { } path } variable)
                    return null;

                decimal? bound = SystemTypes.IsUnsigned(variable.Reference?.Type) || IsSize(path)
                    ? 0
                    : path is { Root: ILocalSymbol local, Members.IsEmpty: true } ? HeldSizeOffset(local) : null;
                if (bound is not { } known)
                    return null;

                low += term.Value * known;
            }

            return low;
        }

        /// <summary>Registers the receiver of <c>Value</c> as the subject whose bad state is null.</summary>
        public bool NullSubject(IOperation? receiver)
        {
            if (Unwrap(receiver) is not { } subject || PathOf(subject) is not { } path)
                return false;

            _nullSubject = subject;
            _nullPath = path;
            _subjectOperands.Add(subject);
            return true;
        }

        // ---- Deciding ----------------------------------------------------------------------------------------

        /// <summary>True when no state in <paramref name="bad" /> that agrees with the known facts can reach the use.</summary>
        public bool Excludes(Formula bad)
        {
            if (_body.HasGoto)
                return false;

            var path = PathCondition();
            if (_gaveUp)
                return false;

            var claim = Formula.And(Facts(), bad, path);
            var isIntegral = new bool[_variables.Count];
            for (var index = 0; index < isIntegral.Length; index++)
                isIntegral[index] = _variables[index].IsIntegral;

            return !Satisfiable(Possible(claim, true), isIntegral);
        }

        private Formula Facts()
        {
            var facts = new List<Formula>();
            if (_hasSize)
                facts.Add(Compare(Linear.Of(SizeVariable), BinaryOperatorKind.GreaterThanOrEqual, Linear.Zero));

            if (CreatedSize() is { } created)
                facts.Add(Compare(Linear.Of(SizeVariable), BinaryOperatorKind.Equals, created));

            for (var index = 1; index < _variables.Count; index++)
            {
                if (_variables[index] is not { Path: { } path } variable)
                    continue;

                var value = Linear.Of(index);
                if (SystemTypes.IsUnsigned(variable.Reference?.Type) || IsSize(path))
                    facts.Add(Compare(value, BinaryOperatorKind.GreaterThanOrEqual, Linear.Zero));

                if (path is { Root: ILocalSymbol local, Members.IsEmpty: true })
                {
                    if (HeldSizeOffset(local) is { } offset)
                        facts.Add(Compare(value, BinaryOperatorKind.GreaterThanOrEqual, Linear.Constant(offset)));

                    facts.Add(LoopVariableFacts(local, value));
                }
            }

            // Last, since reading a loop variable's start can read a search.
            facts.AddRange(_positionFacts);
            return Formula.All(facts, true);
        }

        /// <summary>
        ///     A local assigned once, by its initializer, and not aliased holds the value it got there. When that is the
        ///     <c>Length</c> or <c>Count</c> of a System collection, string or span plus or minus a constant k, the local
        ///     is at least k wherever it is read, whatever happens to the collection afterwards.
        /// </summary>
        private decimal? HeldSizeOffset(ILocalSymbol local)
        {
            if (local.IsRef || local.IsConst || !_body.Declarators.TryGetValue(local, out var declarator)
                || _body.Of(local).Count != 0 || _body.Aliased.Contains(local) || DeclaredValue(declarator) is not { } initializer)
                return null;

            // A fractional constant, as in decimal max = values.Length - 0.5m, keeps its exact value: a decimal variable
            // keeps exact bounds in the search.
            return SizePlusConstant(initializer, 0);

            static decimal? SizePlusConstant(IOperation operation, int depth)
            {
                if (depth >= NestingLimit)
                    return null;

                switch (UnwrapValue(operation))
                {
                    case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract, OperatorMethod: null } sum
                        when !SystemTypes.IsUnsigned(sum.Type):
                        var subtract = sum.OperatorKind == BinaryOperatorKind.Subtract;
                        if (ConstantOf(sum.RightOperand) is { } right && SizePlusConstant(sum.LeftOperand, depth + 1) is { } left)
                            return subtract ? left - right : left + right;

                        return !subtract && ConstantOf(sum.LeftOperand) is { } first && SizePlusConstant(sum.RightOperand, depth + 1) is { } second
                            ? first + second
                            : null;
                    case { } value when PathOf(value) is { } path && IsSize(path):
                        return 0;
                    default:
                        return null;
                }
            }

            static decimal? ConstantOf(IOperation operation)
            {
                return operation.ConstantValue is { HasValue: true, Value: { } constant } && Linear.ToDecimal(constant) is { } number
                                                                                         && Linear.InRange(number)
                    ? number
                    : null;
            }
        }

        // The Length or Count of a System collection, string or span is a size, so it is not negative.
        private static bool IsSize(Path path)
        {
            return path.Members.Length > 0
                   && path.Members[path.Members.Length - 1] is IPropertySymbol { Name: "Length" or "Count", Parameters.IsEmpty: true } property
                   && SystemTypes.IsBuiltInIntegral(property.Type)
                   && IsOwnSystemProperty(property);
        }

        /// <summary>
        ///     A <c>for</c> variable of at least 32 bits that starts at a constant k and only grows by <c>++</c> or
        ///     <c>+=</c> a positive constant is at least k. One that starts at <c>n - k</c> and only shrinks by
        ///     <c>--</c> or <c>-=</c> a positive constant is at most <c>n - k</c>, while the size stays the same from
        ///     the initializer to the use. One that starts at a search position plus a constant is at least that value
        ///     when it grows and at most that value when it shrinks.
        /// </summary>
        private Formula LoopVariableFacts(ILocalSymbol local, Linear value)
        {
            var loop = _useAncestors.OfType<IForLoopOperation>()
                .FirstOrDefault(candidate => candidate.Locals.Contains(local, SymbolEqualityComparer.Default));
            if (loop is null || !WrapsOnlyAtTheLimit(local.Type) || _body.Aliased.Contains(local)
                || !_body.Declarators.TryGetValue(local, out var declarator)
                || !loop.Before.Any(before => Inside(declarator, before))
                || DeclaredValue(declarator) is not { } start)
                return Formula.True;

            var direction = Direction(local);
            var facts = new List<Formula>();
            var initial = direction is null ? null : Numeric(start);
            if (direction >= 0 && initial is { } low && (start.ConstantValue.HasValue && low.VariableCount == 0 || IsPositionPlusConstant(low)))
                facts.Add(Compare(value, BinaryOperatorKind.GreaterThanOrEqual, low));

            // The size or the search in the initializer is read there, so its facts hold from there to the use.
            if (direction <= 0 && initial is { } high
                               && (_collectionPath is not null && high.IsSizeMinusConstant(SizeVariable) || IsPositionPlusConstant(high)))
                facts.Add(Compare(value, BinaryOperatorKind.LessThanOrEqual, high));

            return Formula.All(facts, true);
        }

        // A narrower variable, such as a byte, wraps around while it counts up to the size of a collection.
        private static bool WrapsOnlyAtTheLimit(ITypeSymbol type)
        {
            return type.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
                       or SpecialType.System_UInt64 or SpecialType.System_IntPtr or SpecialType.System_UIntPtr
                       or SpecialType.System_Decimal
                   || SystemTypes.IsWideInteger(type);
        }

        // +1 when every write increments, -1 when every write decrements, 0 for none, null for any other write.
        private int? Direction(ILocalSymbol local)
        {
            var direction = 0;
            foreach (var write in _body.Of(local).All)
            {
                var step = write.Operation switch
                {
                    IIncrementOrDecrementOperation { Kind: OperationKind.Increment } => 1,
                    IIncrementOrDecrementOperation { Kind: OperationKind.Decrement } => -1,
                    ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add, Value: var amount } when IsPositive(amount) => 1,
                    ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Subtract, Value: var amount } when IsPositive(amount) => -1,
                    _ => 0
                };
                if (step == 0 || direction == -step)
                    return null;

                direction = step;
            }

            return direction;

            static bool IsPositive(IOperation amount)
            {
                return amount.ConstantValue is { HasValue: true, Value: { } constant } && Linear.ToDecimal(constant) is > 0;
            }
        }
    }

    /// <summary>A variable of the bad-state search: a subject's storage, or the zero and size variables.</summary>
    private sealed class Variable(IOperation? reference, Path? path, bool isIntegral = true)
    {
        public IOperation? Reference { get; } = reference;
        public Path? Path { get; } = path;
        public bool IsIntegral { get; } = isIntegral;
    }

    // ---- Storage paths ---------------------------------------------------------------------------------------------

    /// <summary>A local, parameter, <c>this</c> or static root followed by fields and properties.</summary>
    private sealed class Path(ISymbol? root, ImmutableArray<ISymbol> members)
    {
        public ISymbol? Root { get; } = root;
        public ImmutableArray<ISymbol> Members { get; } = members;

        public IEnumerable<ISymbol> Symbols => Root is null ? Members : Members.Prepend(Root);

        public bool SameAs(Path other)
        {
            return SymbolEqualityComparer.Default.Equals(Root, other.Root)
                   && Members.SequenceEqual(other.Members, SymbolEqualityComparer.Default);
        }
    }

    private static Path? PathOf(IOperation operation)
    {
        var members = ImmutableArray.CreateBuilder<ISymbol>();
        var current = operation;
        while (true)
        {
            switch (current)
            {
                case ILocalReferenceOperation local:
                    return new Path(local.Local, members.ToImmutable());
                case IParameterReferenceOperation parameter:
                    return new Path(parameter.Parameter, members.ToImmutable());
                case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                    return new Path(null, members.ToImmutable());
                case IFieldReferenceOperation field:
                    members.Insert(0, field.Field);
                    if (field.Instance is null)
                        return new Path(null, members.ToImmutable());

                    current = Unwrap(field.Instance);
                    break;
                case IPropertyReferenceOperation { Arguments.IsEmpty: true } property:
                    members.Insert(0, property.Property);
                    if (property.Instance is null)
                        return new Path(null, members.ToImmutable());

                    current = Unwrap(property.Instance);
                    break;
                default:
                    return null;
            }
        }
    }

    private static bool SameReference(IOperation? left, IOperation? right)
    {
        return Unwrap(left) is { } first && Unwrap(right) is { } second
                                         && PathOf(first) is { } firstPath && PathOf(second) is { } secondPath
                                         && firstPath.SameAs(secondPath);
    }

    private static IOperation? Unwrap(IOperation? operation)
    {
        while (true)
        {
            switch (operation)
            {
                // An as conversion gives null for a value of another type, so it is a value of its own.
                case IConversionOperation { OperatorMethod: null, IsTryCast: false } conversion:
                    operation = conversion.Operand;
                    break;
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    break;
                case IConditionalAccessInstanceOperation receiver:
                    operation = ConditionalReceiver(receiver);
                    break;
                default:
                    return operation;
            }
        }
    }

    private static IOperation? ConditionalReceiver(IOperation receiver)
    {
        for (var child = receiver; child.Parent is { } parent; child = parent)
            if (parent is IConditionalAccessOperation access && child == access.WhenNotNull)
                return access.Operation;

        return null;
    }
}
