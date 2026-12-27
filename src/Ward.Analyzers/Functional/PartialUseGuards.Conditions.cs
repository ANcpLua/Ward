using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

// Reading conditions: comparisons, patterns and tests become formulas over the variables of the search.
internal static partial class PartialUseGuards
{
    private sealed partial class Guard
    {
        // Counts an atom of the path condition; past the limit the guard gives up.
        private bool Atom()
        {
            if (++_atoms > AtomLimit)
                _gaveUp = true;

            return !_gaveUp;
        }

        private Formula Read(IOperation condition)
        {
            // Past this nesting a condition is unknown, which only adds reports.
            if (_gaveUp || _depth >= NestingLimit)
                return Formula.Unknown;

            _depth++;
            try
            {
                return ReadNested(condition);
            }
            finally
            {
                _depth--;
            }
        }

        private Formula ReadNested(IOperation condition)
        {
            var operation = UnwrapValue(condition) ?? condition;
            switch (operation)
            {
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, IsLifted: false, OperatorMethod: null } not:
                    return Formula.Not(Read(not.Operand));
                case IBinaryOperation
                    {
                        OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr, OperatorMethod: null
                    } chain:
                    // a && b && c nests to the left; read its operands one after another.
                    var operands = new Stack<IOperation>();
                    IOperation current = chain;
                    while (UnwrapValue(current) is IBinaryOperation { OperatorMethod: null } link && link.OperatorKind == chain.OperatorKind)
                    {
                        operands.Push(link.RightOperand);
                        current = link.LeftOperand;
                    }

                    operands.Push(current);
                    return Formula.All(operands.Select(Read).ToList(), chain.OperatorKind == BinaryOperatorKind.ConditionalAnd);
                case IConditionalAccessOperation access when NonNull(InputOf(access.Operation)):
                    return Read(access.WhenNotNull);
                case IIsPatternOperation isPattern:
                    return Match(InputOf(isPattern.Value), isPattern.Pattern);
            }

            if (!Atom())
                return Formula.Unknown;

            if (operation.ConstantValue is { HasValue: true, Value: bool constant })
                return Formula.Constant(constant);

            return operation switch
            {
                IBinaryOperation comparison when IsComparison(comparison.OperatorKind) && UnsignedComparison(comparison) is { } unsigned
                    => unsigned,
                IBinaryOperation comparison when IsComparison(comparison.OperatorKind)
                                                 && (comparison.OperatorMethod is null
                                                     || SystemTypes.IsWideInteger(comparison.OperatorMethod.ContainingType))
                    => CompareInputs(InputOf(comparison.LeftOperand), comparison.OperatorKind, InputOf(comparison.RightOperand)),
                IIsTypeOperation { IsNegated: false } isType => TypeTest(InputOf(isType.ValueOperand), isType.TypeOperand),
                IPropertyReferenceOperation { Property.Name: "IsEmpty" or "IsDefaultOrEmpty", Arguments.IsEmpty: true } empty
                    when IsOwnSystemProperty(empty.Property)
                    => InputOf(empty.Instance) is { Kind: InputKind.Collection } collection
                        ? SizeTest(collection, BinaryOperatorKind.Equals, 0)
                        : Formula.Unknown,
                IPropertyReferenceOperation { Property.Name: "HasValue", Instance: { } instance } hasValue
                    when hasValue.Property.ContainingType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                    => InputOf(instance).Kind switch
                    {
                        InputKind.Null => Formula.False,
                        InputKind.Numeric => Formula.True,
                        _ => Formula.Unknown
                    },
                IInvocationOperation { TargetMethod.Name: "Any", Arguments.Length: 1 } any
                    when SystemTypes.IsLinqOperatorClass(any.TargetMethod.ContainingType)
                    => InputOf(any.Arguments[0].Value) is { Kind: InputKind.Collection } sequence
                        ? SizeTest(sequence, BinaryOperatorKind.GreaterThan, 0)
                        : Formula.Unknown,
                _ => Formula.Unknown
            };
        }

        /// <summary>
        ///     <c>(uint)a OP (uint)b</c> for <c>int</c> values, likewise <c>(ulong)</c> of <c>long</c> and <c>(nuint)</c>
        ///     of <c>nint</c>: equality is equality of the signed values. <c>a &lt; b</c> as unsigned holds when both have
        ///     the same sign and <c>a &lt; b</c>, or when <c>a &gt;= 0 &gt; b</c>. Null when no side is such a cast.
        /// </summary>
        private Formula? UnsignedComparison(IBinaryOperation comparison)
        {
            if (comparison.OperatorMethod is not null || comparison.IsLifted
                                                      || SignedPartner(comparison.LeftOperand.Type) is not { } signed
                                                      || !SymbolEqualityComparer.Default.Equals(comparison.LeftOperand.Type,
                                                          comparison.RightOperand.Type))
                return null;

            var left = SignedOperand(comparison.LeftOperand, signed, out var leftCast);
            var right = SignedOperand(comparison.RightOperand, signed, out var rightCast);
            if (!leftCast && !rightCast)
                return null;

            if (left is null || right is null)
                return Formula.Unknown;

            return comparison.OperatorKind switch
            {
                BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals => Compare(left, comparison.OperatorKind, right),
                BinaryOperatorKind.LessThan => UnsignedLess(left, right, false),
                BinaryOperatorKind.LessThanOrEqual => UnsignedLess(left, right, true),
                BinaryOperatorKind.GreaterThan => UnsignedLess(right, left, false),
                BinaryOperatorKind.GreaterThanOrEqual => UnsignedLess(right, left, true),
                _ => Formula.Unknown
            };
        }

        private Formula UnsignedLess(Linear left, Linear right, bool orEqual)
        {
            var ordered = Compare(left, orEqual ? BinaryOperatorKind.LessThanOrEqual : BinaryOperatorKind.LessThan, right);
            var leftNatural = Compare(left, BinaryOperatorKind.GreaterThanOrEqual, Linear.Zero);
            var rightNatural = Compare(right, BinaryOperatorKind.GreaterThanOrEqual, Linear.Zero);
            var leftNegative = Compare(left, BinaryOperatorKind.LessThan, Linear.Zero);
            var rightNegative = Compare(right, BinaryOperatorKind.LessThan, Linear.Zero);
            return Formula.Or(Formula.And(leftNatural, rightNatural, ordered), Formula.And(leftNegative, rightNegative, ordered),
                Formula.And(leftNatural, rightNegative));
        }

        private static SpecialType? SignedPartner(ITypeSymbol? unsigned)
        {
            return unsigned?.SpecialType switch
            {
                SpecialType.System_UInt32 => SpecialType.System_Int32,
                SpecialType.System_UInt64 => SpecialType.System_Int64,
                SpecialType.System_UIntPtr => SpecialType.System_IntPtr,
                _ => null
            };
        }

        // The signed value behind a cast to the unsigned type, or a constant within the signed range.
        private Linear? SignedOperand(IOperation operand, SpecialType signed, out bool cast)
        {
            cast = false;
            var value = operand;
            while (value is IParenthesizedOperation parenthesized)
                value = parenthesized.Operand;

            if (value is IConversionOperation { IsImplicit: false, OperatorMethod: null, Conversion.IsNumeric: true } conversion
                && conversion.Operand.Type?.SpecialType == signed)
            {
                cast = true;
                return Numeric(conversion.Operand);
            }

            return operand.ConstantValue is { HasValue: true, Value: { } constant } && Linear.ToDecimal(constant) is { } number
                                                                                    && number <= int.MaxValue
                                                                                    && Linear.InRange(number)
                ? Linear.Constant(number)
                : null;
        }

        private Formula SizeTest(Input collection, BinaryOperatorKind kind, int size)
        {
            return collection.SizeStable
                ? Compare(Linear.Of(SizeVariable), kind, Linear.Constant(size))
                : Formula.Unknown;
        }

        private Formula CompareInputs(Input left, BinaryOperatorKind kind, Input right)
        {
            if (!IsComparison(kind))
                return Formula.Unknown;

            var equality = kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals;
            var equal = kind == BinaryOperatorKind.Equals;
            switch (left.Kind, right.Kind)
            {
                case (InputKind.Bool, InputKind.Bool) when equality:
                    var same = Formula.Or(Formula.And(left.Truth!, right.Truth!),
                        Formula.And(Formula.Not(left.Truth!), Formula.Not(right.Truth!)));
                    return equal ? same : Formula.Not(same);
                case (InputKind.NullConstant, _):
                case (_, InputKind.NullConstant):
                    // A lifted relational comparison with null is false.
                    var other = left.Kind == InputKind.NullConstant ? right : left;
                    if (!equality)
                        return Formula.False;

                    if (other.Kind is InputKind.Null or InputKind.NullConstant)
                        return Formula.Constant(equal);

                    return NonNull(other) ? Formula.Constant(!equal) : Formula.Unknown;
                case (InputKind.Null, InputKind.Null):
                    return Formula.Constant(equal);
                case (InputKind.Null, InputKind.Numeric):
                case (InputKind.Numeric, InputKind.Null):
                    // A lifted comparison with null is false, except for !=.
                    return Formula.Constant(kind == BinaryOperatorKind.NotEquals);
                case (InputKind.Numeric, InputKind.Numeric):
                    return Compare(left.Value!, kind, right.Value!);
                default:
                    return Formula.Unknown;
            }
        }

        private Formula Match(Input input, IPatternOperation pattern)
        {
            if (_gaveUp || _depth >= NestingLimit)
                return Formula.Unknown;

            _depth++;
            try
            {
                return MatchNested(input, pattern);
            }
            finally
            {
                _depth--;
            }
        }

        private Formula MatchNested(Input input, IPatternOperation pattern)
        {
            switch (pattern)
            {
                case INegatedPatternOperation negated:
                    return Formula.Not(Match(input, negated.Pattern));
                case IBinaryPatternOperation binary:
                    // a or b or c nests to the left; read its sides one after another.
                    var sides = new Stack<IPatternOperation>();
                    IPatternOperation current = binary;
                    while (current is IBinaryPatternOperation link && link.OperatorKind == binary.OperatorKind)
                    {
                        sides.Push(link.RightPattern);
                        current = link.LeftPattern;
                    }

                    sides.Push(current);
                    return Formula.All(sides.Select(side => Match(input, side)).ToList(),
                        binary.OperatorKind == BinaryOperatorKind.And);
            }

            if (!Atom())
                return Formula.Unknown;

            switch (pattern)
            {
                case IDiscardPatternOperation:
                case IDeclarationPatternOperation { MatchesNull: true }:
                    return Formula.True;
                case IConstantPatternOperation constant:
                    return CompareInputs(input, BinaryOperatorKind.Equals, InputOf(constant.Value));
                case IRelationalPatternOperation relational:
                    return input.Kind == InputKind.Null
                        ? Formula.False
                        : CompareInputs(input, relational.OperatorKind, InputOf(relational.Value));
                case IDeclarationPatternOperation { MatchedType: { } matched }:
                    return TypeTest(input, matched);
                case ITypePatternOperation typePattern:
                    return TypeTest(input, typePattern.MatchedType);
                case IRecursivePatternOperation recursive:
                    return RecursiveMatch(input, recursive);
                case IListPatternOperation list when input.Kind == InputKind.Collection:
                    var length = 0;
                    var slice = false;
                    var parts = new List<Formula>();
                    foreach (var element in list.Patterns)
                    {
                        if (element is ISlicePatternOperation sliced)
                        {
                            slice = true;
                            if (sliced.Pattern is { } rest)
                                parts.Add(Match(Input.Unknown, rest));
                            continue;
                        }

                        length++;
                        parts.Add(Match(Input.Unknown, element));
                    }

                    parts.Add(SizeTest(input, slice ? BinaryOperatorKind.GreaterThanOrEqual : BinaryOperatorKind.Equals, length));
                    return Formula.All(parts, true);
                default:
                    return input.Kind == InputKind.Null ? Formula.False : Formula.Unknown;
            }
        }

        private Formula RecursiveMatch(Input input, IRecursivePatternOperation recursive)
        {
            if (input.Kind == InputKind.Null)
                return Formula.False;

            if (!NonNull(input))
                return Formula.Unknown;

            var parts = new List<Formula> { recursive.MatchedType is { } type ? TypeTest(input, type) : Formula.True };
            foreach (var position in recursive.DeconstructionSubpatterns)
                parts.Add(Match(Input.Unknown, position));

            // A property subpattern reads the member, so { Length: > 0 } is n > 0 and { IsEmpty: false } is n != 0.
            foreach (var property in recursive.PropertySubpatterns)
                parts.Add((input.Kind, property.Member) switch
                {
                    (InputKind.Collection, IPropertyReferenceOperation
                        {
                            Property.Name: "Length" or "Count",
                            Arguments.IsEmpty: true,
                            Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.PatternInput }
                        } size) when input.SizeStable && IsOwnSystemProperty(size.Property)
                        => Match(Input.Numeric(Linear.Of(SizeVariable), null), property.Pattern),
                    (InputKind.Collection, IPropertyReferenceOperation
                        {
                            Property.Name: "IsEmpty" or "IsDefaultOrEmpty",
                            Arguments.IsEmpty: true,
                            Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.PatternInput }
                        } empty) when IsOwnSystemProperty(empty.Property)
                        => Match(Input.Bool(SizeTest(input, BinaryOperatorKind.Equals, 0)), property.Pattern),
                    _ => Match(Input.Unknown, property.Pattern)
                });

            return Formula.All(parts, true);
        }

        private Formula TypeTest(Input input, ITypeSymbol? matched)
        {
            if (input.Kind == InputKind.Null)
                return Formula.False;

            if (!NonNull(input) || matched is null || input.Type is not { } type)
                return Formula.Unknown;

            type = SystemTypes.UnderlyingType(type)!;
            if (SymbolEqualityComparer.Default.Equals(type, matched))
                return Formula.True;

            var conversion = _compilation.ClassifyConversion(type, matched);
            return conversion.IsImplicit && (conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing)
                ? Formula.True
                : Formula.Unknown;
        }

        private static bool NonNull(Input input)
        {
            return input.Kind is InputKind.Numeric or InputKind.Collection;
        }

        // ---- Values --------------------------------------------------------------------------------------------

        private Linear? Numeric(IOperation operation)
        {
            return InputOf(operation) is { Kind: InputKind.Numeric, Value: { } value } ? value : null;
        }

        private Input InputOf(IOperation? operation)
        {
            if (operation is null || _depth >= NestingLimit)
                return Input.Unknown;

            _depth++;
            try
            {
                return InputOfNested(operation);
            }
            finally
            {
                _depth--;
            }
        }

        private Input InputOfNested(IOperation operation)
        {
            if (ConstantInput(operation) is { } constant)
                return constant;

            // The collection keeps its identity through reference conversions, as in Any(IEnumerable<T>).
            if (IsCollection(operation) && Unwrap(operation) is { } collection)
                return Input.Collection(SizeStable(collection), collection.Type);

            // A constant lifted to a nullable type, as in number > 0 for int? number, has no constant value itself.
            var value = UnwrapValue(operation);
            if (value is not null && ConstantInput(value) is { } lifted)
                return lifted;

            switch (value)
            {
                case null:
                    return Input.Unknown;
                case IConversionOperation { Operand.ConstantValue: { HasValue: true, Value: null } }:
                    return Input.NullConstant;
                case IConversionOperation { OperatorMethod: { } method, Operand.ConstantValue: { HasValue: true, Value: { } wide } }
                    when SystemTypes.IsWideInteger(method.ContainingType):
                    return Linear.ToDecimal(wide) is { } number && Linear.InRange(number)
                        ? Input.Numeric(Linear.Constant(number), value.Type)
                        : Input.Unknown;
                case IConditionalAccessOperation access when NonNull(InputOf(access.Operation)):
                    return InputOf(access.WhenNotNull);
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract, OperatorMethod: null } sum
                    when !SystemTypes.IsUnsigned(sum.Type):
                    return InputOf(sum.LeftOperand) is { Kind: InputKind.Numeric, Value: { } left }
                           && InputOf(sum.RightOperand) is { Kind: InputKind.Numeric, Value: { } right }
                           && (sum.OperatorKind == BinaryOperatorKind.Add ? left.Plus(right) : left.Minus(right)) is { } result
                        ? Input.Numeric(result, sum.Type)
                        : Input.Unknown;
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus or UnaryOperatorKind.Plus, OperatorMethod: null } unary
                    when !SystemTypes.IsUnsigned(unary.Type):
                    return InputOf(unary.Operand) is { Kind: InputKind.Numeric, Value: { } operand }
                           && (unary.OperatorKind == UnaryOperatorKind.Minus ? Linear.Zero.Minus(operand) : operand) is { } signed
                        ? Input.Numeric(signed, unary.Type)
                        : Input.Unknown;
                case IPropertyReferenceOperation { Property.Name: "Length" or "Count", Arguments.IsEmpty: true } size
                    when _collection is not null && IsCollection(size.Instance) && IsOwnSystemProperty(size.Property):
                    return SizeStable(size) ? Input.Numeric(Linear.Of(SizeVariable), size.Type) : Input.Unknown;
                case IPropertyReferenceOperation { Property.Name: "Value", Instance: { } instance } nullableValue
                    when nullableValue.Property.ContainingType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T:
                    return InputOf(instance) is { Kind: InputKind.Numeric } inner ? inner : Input.Unknown;
                // The subject of Nullable<T>.Value keeps its own variable, which can be null.
                case ILocalReferenceOperation { Local: var local } when !(_nullSubject is not null && SameReference(_nullSubject, value))
                                                                       && Hoisted(local) is { } hoisted:
                    return Input.Numeric(hoisted, value.Type);
                case IInvocationOperation call when Position(call) is { } position:
                    return Input.Numeric(position, value.Type);
            }

            if (PathOf(value) is { } path)
            {
                for (var index = 1; index < _variables.Count; index++)
                    if (_variables[index].Reference is { } reference && SameReference(reference, value))
                        return Stable(_variables[index].Path!, value) ? Input.Numeric(Linear.Of(index), value.Type) : Input.Unknown;

                if (_nullSubject is not null && SameReference(_nullSubject, value))
                    return Stable(_nullPath!, value) ? Input.Null : Input.Unknown;

                if (_registering && (SystemTypes.IsBuiltInIntegralOrDecimal(value.Type)
                                     || SystemTypes.IsWideInteger(SystemTypes.UnderlyingType(value.Type))))
                {
                    _variables.Add(new Variable(value, path, !SystemTypes.IsDecimal(value.Type)));
                    return Input.Numeric(Linear.Of(_variables.Count - 1), value.Type);
                }
            }

            return value.Type?.SpecialType == SpecialType.System_Boolean ? Input.Bool(Read(value)) : Input.Unknown;
        }

        private static Input? ConstantInput(IOperation operation)
        {
            if (operation.ConstantValue is not { HasValue: true } constant)
                return null;

            return constant.Value switch
            {
                null => Input.NullConstant,
                bool truth => Input.Bool(Formula.Constant(truth)),
                { } boxed when Linear.ToDecimal(boxed) is { } number && Linear.InRange(number)
                    => Input.Numeric(Linear.Constant(number), operation.Type),
                _ => Input.Unknown
            };
        }

        /// <summary>
        ///     A local assigned once, by its initializer, stands for the initializer's value when that is
        ///     <c>c.Length</c> or <c>c.Count</c> plus or minus a constant, while the collection keeps its size from the
        ///     declaration to the use, or the result of a search plus or minus a constant, whose known facts the search
        ///     decides at the declaration.
        /// </summary>
        private Linear? Hoisted(ILocalSymbol local)
        {
            if (local.IsRef || local.IsConst)
                return null;

            _hoisted ??= new Dictionary<ILocalSymbol, Linear?>(SymbolEqualityComparer.Default);
            if (_hoisted.TryGetValue(local, out var known))
                return known;

            _hoisted[local] = null;
            Linear? hoisted = null;
            if (_body.Declarators.TryGetValue(local, out var declarator) && _body.Of(local).Count == 0
                                                                         && !_body.Aliased.Contains(local)
                                                                         && DeclaredValue(declarator) is { } initializer)
            {
                // The size or the search is read at the declaration, so its stability counts from there, also while
                // registering.
                var registering = _registering;
                _registering = false;
                try
                {
                    if (Numeric(initializer) is { } value
                        && (_collection is not null && value.IsSizePlusConstant(SizeVariable) || IsPositionPlusConstant(value)))
                        hoisted = value;
                }
                finally
                {
                    _registering = registering;
                }
            }

            return _hoisted[local] = hoisted;
        }

        private bool IsCollection(IOperation? operation)
        {
            return _collection is not null && Unwrap(operation) is { } candidate && SameReference(_collection, candidate);
        }

        /// <summary>
        ///     Builds the formula <c>left kind right</c>. Rounds bounds to integers only when both variables are
        ///     integral; keeps exact decimal value and strictness when either variable is <c>decimal</c>.
        /// </summary>
        private Formula Compare(Linear left, BinaryOperatorKind kind, Linear right)
        {
            if (left.Minus(right) is not { } difference || !difference.TrySplit(out var positive, out var negative))
                return Formula.Unknown;

            // positive - negative kind bound
            var bound = -difference.Offset;
            var bothIntegral = _variables[positive].IsIntegral && _variables[negative].IsIntegral;
            var whole = bound == decimal.Truncate(bound);
            return kind switch
            {
                BinaryOperatorKind.LessThanOrEqual => Formula.Bound(positive, negative, bound, false, bothIntegral),
                BinaryOperatorKind.LessThan => Formula.Bound(positive, negative, bound, true, bothIntegral),
                BinaryOperatorKind.GreaterThanOrEqual => Formula.Bound(negative, positive, -bound, false, bothIntegral),
                BinaryOperatorKind.GreaterThan => Formula.Bound(negative, positive, -bound, true, bothIntegral),
                BinaryOperatorKind.Equals => bothIntegral && !whole
                    ? Formula.False
                    : Formula.And(Formula.Bound(positive, negative, bound, false, bothIntegral),
                        Formula.Bound(negative, positive, -bound, false, bothIntegral)),
                BinaryOperatorKind.NotEquals => bothIntegral && !whole
                    ? Formula.True
                    : Formula.Or(Formula.Bound(positive, negative, bound, true, bothIntegral),
                        Formula.Bound(negative, positive, -bound, true, bothIntegral)),
                _ => Formula.Unknown
            };
        }
    }

    // The collection's own property, declared by its System type: not an extension property, and not a property of a
    // derived type that hides it with new.
    private static bool IsOwnSystemProperty(IPropertySymbol property)
    {
        return !property.IsStatic && !property.ContainingType.IsExtension && SystemTypes.IsDeclaredInSystem(property.ContainingType);
    }

    private static bool IsComparison(BinaryOperatorKind kind)
    {
        return kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals
            or BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual
            or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual;
    }

    /// <summary>Looks through parentheses and conversions that keep the value: identity, nullable wrapping, widening.</summary>
    private static IOperation? UnwrapValue(IOperation? operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    break;
                case IConversionOperation { OperatorMethod: null, Conversion.IsImplicit: true } conversion
                    when conversion.Conversion.IsIdentity || conversion.Conversion.IsNullable
                                                          || conversion.Conversion.IsNumeric
                                                          && SystemTypes.IsBuiltInIntegralOrDecimal(conversion.Type)
                                                          && SystemTypes.IsBuiltInIntegralOrDecimal(conversion.Operand.Type):
                    operation = conversion.Operand;
                    break;
                default:
                    return operation;
            }
        }
    }

    private enum InputKind
    {
        Unknown,
        Numeric,
        Collection,
        Null,
        NullConstant,
        Bool
    }

    /// <summary>What a condition knows about an operand: a value over the variables, the collection, null or a truth.</summary>
    private readonly struct Input
    {
        private Input(InputKind kind, Linear? value, Formula? truth, bool sizeStable, ITypeSymbol? type)
        {
            Kind = kind;
            Value = value;
            Truth = truth;
            SizeStable = sizeStable;
            Type = type;
        }

        public InputKind Kind { get; }
        public Linear? Value { get; }
        public Formula? Truth { get; }
        public bool SizeStable { get; }
        public ITypeSymbol? Type { get; }

        public static Input Unknown => new(InputKind.Unknown, null, null, false, null);
        public static Input Null => new(InputKind.Null, null, null, false, null);
        public static Input NullConstant => new(InputKind.NullConstant, null, null, false, null);

        public static Input Numeric(Linear value, ITypeSymbol? type)
        {
            return new Input(InputKind.Numeric, value, null, false, type);
        }

        public static Input Collection(bool sizeStable, ITypeSymbol? type)
        {
            return new Input(InputKind.Collection, null, null, sizeStable, type);
        }

        public static Input Bool(Formula truth)
        {
            return new Input(InputKind.Bool, null, truth, false, null);
        }
    }

    /// <summary>A sum of variables with coefficients and a constant offset within <see cref="Limit" />.</summary>
    private sealed class Linear
    {
        // The largest constant the search keeps. A larger constant, or a sum of constants beyond it, is unknown,
        // so no sum of two offsets can overflow.
        private const decimal Limit = 1L << 40;

        private readonly ImmutableSortedDictionary<int, int> _coefficients;

        private Linear(ImmutableSortedDictionary<int, int> coefficients, decimal offset)
        {
            _coefficients = coefficients;
            Offset = offset;
        }

        public static Linear Zero { get; } = Constant(0);

        public decimal Offset { get; }

        public int VariableCount => _coefficients.Count;

        public IEnumerable<int> Variables => _coefficients.Keys;

        public IEnumerable<KeyValuePair<int, int>> Terms => _coefficients;

        public static bool InRange(decimal value)
        {
            return Math.Abs(value) <= Limit;
        }

        public static Linear Constant(decimal value)
        {
            return new Linear(ImmutableSortedDictionary<int, int>.Empty, value);
        }

        public static Linear Of(int variable)
        {
            return new Linear(ImmutableSortedDictionary<int, int>.Empty.Add(variable, 1), 0);
        }

        public Linear? Plus(Linear other)
        {
            return Combine(other, 1);
        }

        public Linear? Minus(Linear other)
        {
            return Combine(other, -1);
        }

        private Linear? Combine(Linear other, int sign)
        {
            var coefficients = _coefficients;
            foreach (var pair in other._coefficients)
            {
                var sum = (coefficients.TryGetValue(pair.Key, out var existing) ? existing : 0) + sign * pair.Value;
                coefficients = sum == 0 ? coefficients.Remove(pair.Key) : coefficients.SetItem(pair.Key, sum);
            }

            return TryAddExact(Offset, sign * other.Offset, out var offset) && InRange(offset)
                ? new Linear(coefficients, offset)
                : null;
        }

        /// <summary>Splits the variables into <c>positive - negative</c>; variable 0 stands for an absent side.</summary>
        public bool TrySplit(out int positive, out int negative)
        {
            positive = 0;
            negative = 0;
            foreach (var pair in _coefficients)
            {
                switch (pair.Value)
                {
                    case 1 when positive == 0:
                        positive = pair.Key;
                        break;
                    case -1 when negative == 0:
                        negative = pair.Key;
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        public bool IsSizePlusConstant(int size)
        {
            return IsVariablePlusConstant(size);
        }

        public bool IsVariablePlusConstant(int variable)
        {
            return _coefficients.Count == 1 && _coefficients.TryGetValue(variable, out var coefficient) && coefficient == 1;
        }

        public bool IsSizeMinusConstant(int size)
        {
            return IsSizePlusConstant(size) && Offset <= 0;
        }

        public static decimal? ToDecimal(object value)
        {
            return value switch
            {
                sbyte number => number,
                byte number => number,
                short number => number,
                ushort number => number,
                int number => number,
                uint number => number,
                long number => number,
                ulong number => number,
                char number => number,
                decimal number => number,
                _ => null
            };
        }
    }
}
