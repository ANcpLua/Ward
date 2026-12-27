using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>
///     The fact <c>distinct(…)</c> of the precondition grammar (docs/model/purity.md, "The member table"): the keys that a
///     dictionary receives are constants that its key comparer tells apart, so no key arrives twice.
///     <list type="bullet">
///         <item>
///             <c>distinct(key)</c> on an <c>Add(key, value)</c>: the use is an element of a collection initializer
///             or a link of a chain of <c>Add</c> calls that starts at an empty dictionary, and its constant key differs
///             from every key added before it there.
///         </item>
///         <item>
///             <c>distinct(source, keySelector, comparer)</c> on a member that builds a dictionary from pairs: the
///             source is an array, a collection expression without spreads or a collection initializer, and the keys of
///             its elements are pairwise distinct constants. Without a selector the key is a pair's <c>Key</c> or a
///             tuple's first element; a selector returns its parameter or a member of it.
///         </item>
///     </list>
///     A known comparer decides equality: none, a null constant, <c>EqualityComparer&lt;T&gt;.Default</c>,
///     <c>Comparer&lt;T&gt;.Default</c>, <c>StringComparer.Ordinal</c> or <c>StringComparer.OrdinalIgnoreCase</c>. A sorted
///     dictionary orders text by the current culture by default, so its default comparer decides no text keys.
/// </summary>
internal static class DistinctKeys
{
    public static bool Holds(MemberUse use, ImmutableArray<string> arguments)
    {
        if (use.Member is not IMethodSymbol method || Parameter(method, arguments[0]) is not { } first)
            return false;

        IOperation? selector = null;
        IOperation? comparer = null;
        IParameterSymbol? selectorParameter = null;
        for (var index = 1; index < arguments.Length; index++)
        {
            if (Parameter(method, arguments[index]) is not { } parameter)
                return false;

            if (parameter.Type.TypeKind == TypeKind.Delegate)
            {
                selector = use.Argument(parameter.Name);
                selectorParameter = parameter;
            }
            else
                comparer = use.Argument(parameter.Name);
        }

        var sorted = IsSorted(method.ContainingType) || comparer?.Type is { } comparerType && IsComparerOfOrder(comparerType);
        if (first.OriginalDefinition.Type.TypeKind == TypeKind.TypeParameter)
            return AddsNewKey(use, method, first, sorted);

        var keyType = selectorParameter?.Type is INamedTypeSymbol { DelegateInvokeMethod.ReturnType: var selected }
            ? selected
            : PairKeyType(first.Type);
        if (keyType is null || Equality(sorted, comparer, keyType) is not { } equal
                            || use.Argument(first.Name) is not { } source || Elements(source) is not { Count: > 0 } elements)
            return false;

        var keys = new List<object>();
        foreach (var element in elements)
        {
            if (SelectedKey(element, selector) is not { } key || Constant(key, keyType) is not { } value || Contains(keys, value, equal))
                return false;

            keys.Add(value);
        }

        return true;
    }

    /// <summary>
    ///     The fact <c>samevalue(keySelector[, elementSelector][, keyComparer][, valueComparer])</c> for
    ///     <c>ImmutableDictionary</c> and <c>ImmutableSortedDictionary</c>: those collections throw
    ///     <see cref="ArgumentException" /> on a repeated key only when the value comparer says the new value differs
    ///     from the existing one. The fact holds when the value comparer is known reflexive and either the element
    ///     selector returns a constant or default value, or the key has canonical equality under an exact key comparer
    ///     and the element selector computes deterministically from the same immutable key path and constants.
    /// </summary>
    public static bool SameValueHolds(MemberUse use, ImmutableArray<string> arguments)
    {
        if (use.Member is not IMethodSymbol method)
            return false;

        IOperation? keySelector = null;
        IParameterSymbol? keySelectorParam = null;
        IOperation? elementSelector = null;
        IParameterSymbol? elementSelectorParam = null;
        IOperation? keyComparer = null;
        IOperation? valueComparer = null;
        foreach (var name in arguments)
        {
            if (Parameter(method, name) is not { } parameter)
                return false;

            if (parameter.Type.TypeKind == TypeKind.Delegate)
            {
                if (keySelectorParam is null)
                {
                    keySelectorParam = parameter;
                    keySelector = use.Argument(parameter.Name);
                }
                else if (elementSelectorParam is null)
                {
                    elementSelectorParam = parameter;
                    elementSelector = use.Argument(parameter.Name);
                }
                else
                    return false;
            }
            else if (keyComparer is null && valueComparer is null && IsKeyComparerParameter(parameter.Name))
                keyComparer = use.Argument(parameter.Name);
            else if (valueComparer is null)
                valueComparer = use.Argument(parameter.Name);
            else
                return false;
        }

        if (keySelectorParam?.Type is not INamedTypeSymbol { DelegateInvokeMethod: { Parameters.Length: 1, ReturnType: var keyType } invoke })
            return false;

        var valueType = elementSelectorParam is null
            ? invoke.Parameters[0].Type
            : (elementSelectorParam.Type as INamedTypeSymbol)?.DelegateInvokeMethod?.ReturnType;
        if (valueType is null)
            return false;

        var valueComparerKind = ClassifyValueComparer(valueComparer, valueType);
        if (valueComparerKind == ValueComparerKind.Unknown)
            return false;

        IParameterSymbol? elemParam = null;
        IOperation? elemReturned = null;
        if (elementSelectorParam is not null)
        {
            if (!TrySingleReturnLambda(elementSelector, out elemParam, out elemReturned))
                return false;

            if (IsConstantOrDefault(elemReturned, out var isNull))
                return isNull
                       || valueComparerKind is ValueComparerKind.Ordinal or ValueComparerKind.OrdinalIgnoreCase
                       || IsReflexiveValueType(valueType, 0);
        }

        if (!TrySingleReturnLambda(keySelector, out var keyParam, out var keyReturned)
            || !TryExtractKeyPath(keyReturned, keyParam, out var keyPath))
            return false;

        if (keyType.SpecialType == SpecialType.System_String
            && valueType.SpecialType == SpecialType.System_String
            && IsStringComparer(keyComparer, "OrdinalIgnoreCase")
            && valueComparerKind == ValueComparerKind.OrdinalIgnoreCase
            && elemParam is not null && elemReturned is not null
            && MatchesKeyPath(elemReturned, elemParam, keyPath))
            return true;

        var sorted = IsSorted(method.ContainingType) || keyComparer?.Type is { } comparerType && IsComparerOfOrder(comparerType);
        if (!IsCanonicalKeyType(keyType, 0) || !IsExactKeyComparer(sorted, keyComparer, keyType))
            return false;

        if (valueComparerKind == ValueComparerKind.Default && !IsReflexiveValueType(valueType, 0))
            return false;

        return elemParam is null || elemReturned is null
            ? keyPath.IsEmpty
            : IsPureFromKey(elemReturned, elemParam, keyPath, 0);
    }

    private enum ValueComparerKind
    {
        Unknown,
        Default,
        Ordinal,
        OrdinalIgnoreCase
    }

    private static bool IsKeyComparerParameter(string name)
    {
        return name is "keyComparer" or "comparer";
    }

    private static ValueComparerKind ClassifyValueComparer(IOperation? comparer, ITypeSymbol valueType)
    {
        var stripped = comparer is null ? null : MemberFacts.Strip(comparer);
        if (stripped is null || stripped.ConstantValue is { HasValue: true, Value: null } || IsDefaultEqualityComparer(stripped))
            return ValueComparerKind.Default;

        if (valueType.SpecialType == SpecialType.System_String)
        {
            if (IsStringComparer(stripped, "Ordinal"))
                return ValueComparerKind.Ordinal;

            if (IsStringComparer(stripped, "OrdinalIgnoreCase"))
                return ValueComparerKind.OrdinalIgnoreCase;
        }

        return ValueComparerKind.Unknown;
    }

    private static bool IsExactKeyComparer(bool sorted, IOperation? comparer, ITypeSymbol keyType)
    {
        var stripped = comparer is null ? null : MemberFacts.Strip(comparer);
        if (stripped is null || stripped.ConstantValue is { HasValue: true, Value: null } || IsDefaultKeyComparer(stripped))
            return !(sorted && ContainsString(keyType, 0));

        return keyType.SpecialType == SpecialType.System_String && IsStringComparer(stripped, "Ordinal");
    }

    private static bool IsDefaultEqualityComparer(IOperation operation)
    {
        return operation is IPropertyReferenceOperation { Instance: null, Property: { Name: "Default" } property }
               && SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "EqualityComparer", 1);
    }

    private static bool IsDefaultKeyComparer(IOperation operation)
    {
        return operation is IPropertyReferenceOperation { Instance: null, Property: { Name: "Default" } property }
               && (SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "EqualityComparer", 1)
                   || SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "Comparer", 1));
    }

    private static bool IsStringComparer(IOperation? comparer, string name)
    {
        return comparer is not null
               && MemberFacts.Strip(comparer) is IPropertyReferenceOperation { Instance: null, Property: { } property }
               && property.Name == name
               && SystemTypes.IsNamed(property.ContainingType, "System", "StringComparer");
    }

    private static bool ContainsString(ITypeSymbol type, int depth)
    {
        if (depth > 8)
            return true;

        if (type.SpecialType == SpecialType.System_String)
            return true;

        if (type is INamedTypeSymbol named && IsValueTupleType(named))
        {
            var parts = named.IsTupleType ? named.TupleUnderlyingType?.TypeArguments ?? named.TypeArguments : named.TypeArguments;
            foreach (var part in parts)
                if (ContainsString(part, depth + 1))
                    return true;
        }

        return false;
    }

    // Types whose exact equality leaves no observable representation differences (unlike decimal 1.0m/1.00m,
    // IEEE floats -0.0/0.0, DateTime.Kind, or DateTimeOffset.Offset).
    private static bool IsCanonicalKeyType(ITypeSymbol? type, int depth)
    {
        if (type is null || depth > 8)
            return false;

        if (type.TypeKind == TypeKind.Enum)
            return true;

        switch (type.SpecialType)
        {
            case SpecialType.System_String:
            case SpecialType.System_Boolean:
            case SpecialType.System_Char:
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_IntPtr:
            case SpecialType.System_UIntPtr:
                return true;
        }

        if (type is INamedTypeSymbol named)
        {
            if (IsValueTupleType(named))
            {
                var parts = named.IsTupleType ? named.TupleUnderlyingType?.TypeArguments ?? named.TypeArguments : named.TypeArguments;
                if (parts.IsEmpty)
                    return false;

                foreach (var part in parts)
                    if (!IsCanonicalKeyType(part, depth + 1))
                        return false;

                return true;
            }

            if (named.ContainingType is null && named.Arity == 0)
            {
                if (SystemTypes.IsSystemNamespace(named.ContainingNamespace)
                    && named.Name is "Guid" or "Int128" or "UInt128" or "TimeSpan" or "DateOnly" or "TimeOnly")
                    return true;

                if (SystemTypes.IsNamed(named, "System.Text", "Rune"))
                    return true;
            }
        }

        return false;
    }

    // Types where EqualityComparer<T>.Default.Equals(v, v) is guaranteed true (including NaN for floating-point types).
    private static bool IsReflexiveValueType(ITypeSymbol? type, int depth)
    {
        if (type is null || depth > 8)
            return false;

        if (IsCanonicalKeyType(type, depth))
            return true;

        if (type.SpecialType is SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal)
            return true;

        if (type is INamedTypeSymbol named)
        {
            if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                return IsReflexiveValueType(named.TypeArguments[0], depth + 1);

            if (IsValueTupleType(named))
            {
                var parts = named.IsTupleType ? named.TupleUnderlyingType?.TypeArguments ?? named.TypeArguments : named.TypeArguments;
                if (parts.IsEmpty)
                    return false;

                foreach (var part in parts)
                    if (!IsReflexiveValueType(part, depth + 1))
                        return false;

                return true;
            }

            if (named.ContainingType is null && named.Arity == 0 && SystemTypes.IsSystemNamespace(named.ContainingNamespace)
                && named.Name is "Half" or "DateTime" or "DateTimeOffset")
                return true;
        }

        return false;
    }

    private static bool IsValueTupleType(INamedTypeSymbol named)
    {
        return named.IsTupleType
               || named.ContainingType is null && SystemTypes.IsSystemNamespace(named.ContainingNamespace) && named.Name == "ValueTuple";
    }

    private static bool TrySingleReturnLambda(IOperation? argument, out IParameterSymbol parameter, out IOperation returned)
    {
        if (argument is not null
            && MemberFacts.Strip(argument) is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }
            && lambda.Symbol.Parameters.Length == 1
            && lambda.Symbol.Parameters[0].RefKind == RefKind.None
            && lambda.Body.Operations.Length == 1
            && lambda.Body.Operations[0] is IReturnOperation { ReturnedValue: { } value })
        {
            parameter = lambda.Symbol.Parameters[0];
            returned = value;
            return true;
        }

        parameter = null!;
        returned = null!;
        return false;
    }

    private static bool IsConstantOrDefault(IOperation operation, out bool isNull)
    {
        var stripped = MemberFacts.Strip(operation);
        if (stripped.ConstantValue.HasValue)
        {
            isNull = stripped.ConstantValue.Value is null;
            return true;
        }

        if (stripped is IDefaultValueOperation)
        {
            isNull = stripped.Type is { IsReferenceType: true }
                     || stripped.Type?.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
            return true;
        }

        if (IsStringEmpty(stripped))
        {
            isNull = false;
            return true;
        }

        if (stripped is ITupleOperation tuple)
        {
            foreach (var element in tuple.Elements)
                if (!IsConstantOrDefault(element, out _))
                {
                    isNull = false;
                    return false;
                }

            isNull = false;
            return true;
        }

        isNull = false;
        return false;
    }

    private static bool IsStringEmpty(IOperation operation)
    {
        return operation is IFieldReferenceOperation { Instance: null, Field: { Name: "Empty", IsReadOnly: true } field }
               && field.ContainingType.SpecialType == SpecialType.System_String;
    }

    // Strips only parentheses and identity conversions so narrowing conversions like (byte)x never collapse onto x.
    private static IOperation StripIdentity(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    break;
                case IConversionOperation { OperatorMethod: null, IsTryCast: false } conversion
                    when conversion.Type is not null && conversion.Operand.Type is not null
                         && SymbolEqualityComparer.Default.Equals(conversion.Type, conversion.Operand.Type):
                    operation = conversion.Operand;
                    break;
                default:
                    return operation;
            }
        }
    }

    private static bool TryExtractKeyPath(IOperation operation, IParameterSymbol parameter, out ImmutableArray<ISymbol> path)
    {
        var reversed = ImmutableArray.CreateBuilder<ISymbol>();
        var current = StripIdentity(operation);
        while (true)
        {
            if (current is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter))
            {
                reversed.Reverse();
                path = reversed.ToImmutable();
                return true;
            }

            if (current is IFieldReferenceOperation { Instance: { } fieldInstance, Field: var field }
                && (field.IsReadOnly || IsValueTupleType(field.ContainingType)))
            {
                reversed.Add(field.CorrespondingTupleField ?? field);
                current = StripIdentity(fieldInstance);
                continue;
            }

            if (current is IPropertyReferenceOperation { Instance: { } propInstance, Property: { Parameters.IsEmpty: true } property }
                && IsImmutableKeyProperty(property))
            {
                reversed.Add(property);
                current = StripIdentity(propInstance);
                continue;
            }

            path = default;
            return false;
        }
    }

    private static bool MatchesKeyPath(IOperation operation, IParameterSymbol parameter, ImmutableArray<ISymbol> keyPath)
    {
        var current = StripIdentity(operation);
        for (var index = keyPath.Length - 1; index >= 0; index--)
        {
            var expected = keyPath[index];
            if (expected is IFieldSymbol && current is IFieldReferenceOperation { Instance: { } fieldInstance, Field: var field }
                && SymbolEqualityComparer.Default.Equals(field.CorrespondingTupleField ?? field, expected))
            {
                current = StripIdentity(fieldInstance);
                continue;
            }

            if (expected is IPropertySymbol && current is IPropertyReferenceOperation { Instance: { } propInstance, Property: { Parameters.IsEmpty: true } property }
                && SymbolEqualityComparer.Default.Equals(property, expected))
            {
                current = StripIdentity(propInstance);
                continue;
            }

            return false;
        }

        return current is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter);
    }

    private static bool IsImmutableKeyProperty(IPropertySymbol property)
    {
        if (property.ContainingType.SpecialType == SpecialType.System_String && property.Name == "Length")
            return true;

        if (SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "KeyValuePair", 2)
            && property.Name is "Key" or "Value")
            return true;

        var target = property.PartialImplementationPart ?? property;
        if (target.GetMethod is not { } getter
            || target.SetMethod is { IsInitOnly: false }
            || (target.IsVirtual || target.IsAbstract || target.IsOverride) && !target.IsSealed && !target.ContainingType.IsSealed)
            return false;

        if (target.DeclaringSyntaxReferences.IsEmpty)
            return IsCompilerGenerated(getter)
                   && target.ContainingType.GetMembers("<" + target.Name + ">k__BackingField")
                       .Any(static member => member is IFieldSymbol && IsCompilerGenerated(member));

        return target.ContainingType.GetMembers().OfType<IFieldSymbol>()
                   .Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, target))
               && (getter.IsImplicitlyDeclared || getter.DeclaringSyntaxReferences.Any(static reference =>
                   reference.GetSyntax() is AccessorDeclarationSyntax { Body: null, ExpressionBody: null }));
    }

    private static bool IsCompilerGenerated(ISymbol symbol)
    {
        return symbol.GetAttributes().Any(static attribute =>
            attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
    }

    private static bool IsPureFromKey(IOperation operation, IParameterSymbol parameter, ImmutableArray<ISymbol> keyPath, int depth)
    {
        if (depth > 16)
            return false;

        if (operation.ConstantValue.HasValue || operation is IDefaultValueOperation || IsStringEmpty(operation))
            return true;

        if (MatchesKeyPath(operation, parameter, keyPath))
            return true;

        switch (operation)
        {
            case IParenthesizedOperation parenthesized:
                return IsPureFromKey(parenthesized.Operand, parameter, keyPath, depth + 1);
            case IConversionOperation { OperatorMethod: null, IsTryCast: false } conversion:
                return IsPureFromKey(conversion.Operand, parameter, keyPath, depth + 1);
            case IUnaryOperation { OperatorMethod: null } unary:
                return IsPureFromKey(unary.Operand, parameter, keyPath, depth + 1);
            case IBinaryOperation binary:
                return IsPureBinary(binary, parameter, keyPath, depth + 1);
            case IConditionalOperation { WhenFalse: { } whenFalse } conditional:
                return IsPureFromKey(conditional.Condition, parameter, keyPath, depth + 1)
                       && IsPureFromKey(conditional.WhenTrue, parameter, keyPath, depth + 1)
                       && IsPureFromKey(whenFalse, parameter, keyPath, depth + 1);
            case ICoalesceOperation coalesce:
                return IsPureFromKey(coalesce.Value, parameter, keyPath, depth + 1)
                       && IsPureFromKey(coalesce.WhenNull, parameter, keyPath, depth + 1);
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements)
                    if (!IsPureFromKey(element, parameter, keyPath, depth + 1))
                        return false;

                return true;
            case IFieldReferenceOperation { Instance: { } fieldInstance, Field: var field }
                when IsValueTupleType(field.ContainingType):
                return IsPureFromKey(fieldInstance, parameter, keyPath, depth + 1);
            case IPropertyReferenceOperation { Instance: { } propInstance, Property: { Parameters.IsEmpty: true } property }:
                if (property.ContainingType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                    && property.Name is "HasValue" or "Value")
                    return IsPureFromKey(propInstance, parameter, keyPath, depth + 1);

                return IsCanonicalKeyType(property.ContainingType, 0)
                       && IsReflexiveValueType(property.Type, 0)
                       && IsDeterministicSystemMember(MemberTable.Find(property, false))
                       && IsPureFromKey(propInstance, parameter, keyPath, depth + 1);
            case IInvocationOperation invocation:
                return IsPureInvocation(invocation, parameter, keyPath, depth + 1);
            default:
                return false;
        }
    }

    private static bool IsPureBinary(IBinaryOperation binary, IParameterSymbol parameter, ImmutableArray<ISymbol> keyPath, int depth)
    {
        if (binary.OperatorMethod is { } op)
        {
            if (op.ContainingType.SpecialType != SpecialType.System_String || op.Name is not ("op_Equality" or "op_Inequality"))
                return false;
        }
        else if (binary.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals)
        {
            var leftIsNull = MemberFacts.Strip(binary.LeftOperand).ConstantValue is { HasValue: true, Value: null };
            var rightIsNull = MemberFacts.Strip(binary.RightOperand).ConstantValue is { HasValue: true, Value: null };
            if (!leftIsNull && !rightIsNull
                            && (binary.LeftOperand.Type is not { IsValueType: true } || binary.RightOperand.Type is not { IsValueType: true }))
                return false;
        }
        else if (binary.OperatorKind == BinaryOperatorKind.Add && binary.Type?.SpecialType == SpecialType.System_String)
        {
            if (binary.LeftOperand.Type?.SpecialType is not (SpecialType.System_String or SpecialType.System_Char)
                || binary.RightOperand.Type?.SpecialType is not (SpecialType.System_String or SpecialType.System_Char))
                return false;
        }

        return IsPureFromKey(binary.LeftOperand, parameter, keyPath, depth)
               && IsPureFromKey(binary.RightOperand, parameter, keyPath, depth);
    }

    private static bool IsPureInvocation(IInvocationOperation invocation, IParameterSymbol parameter, ImmutableArray<ISymbol> keyPath, int depth)
    {
        var target = invocation.TargetMethod;
        if (target.IsVirtual || target.IsAbstract || target.ReturnsByRef || target.ReturnsByRefReadonly
            || invocation.Instance is null && invocation.Arguments.IsEmpty
            || !IsAllowedPureHost(target.ContainingType)
            || !IsReflexiveValueType(target.ReturnType, 0)
            || !IsDeterministicSystemMember(MemberTable.Find(target)))
            return false;

        if (invocation.Instance is not null
            && (!IsCanonicalKeyType(invocation.Instance.Type, 0) || !IsPureFromKey(invocation.Instance, parameter, keyPath, depth)))
            return false;

        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not { RefKind: RefKind.None or RefKind.In } argParam)
                return false;

            if (SystemTypes.IsNamed(argParam.Type, "System", "IFormatProvider"))
            {
                if (!MemberFacts.IsInvariantProvider(argument.Value))
                    return false;

                continue;
            }

            if (SystemTypes.IsNamed(argParam.Type, "System", "StringComparison"))
            {
                if (MemberFacts.Strip(argument.Value).ConstantValue is not { HasValue: true, Value: 4 or 5 })
                    return false;

                continue;
            }

            if (!IsCanonicalKeyType(argParam.Type, 0) || !IsPureFromKey(argument.Value, parameter, keyPath, depth))
                return false;
        }

        return true;
    }

    private static bool IsAllowedPureHost(INamedTypeSymbol type)
    {
        return type.SpecialType != SpecialType.System_Object
               && (IsCanonicalKeyType(type, 0)
                   || SystemTypes.IsNamed(type, "System", "Math")
                   || SystemTypes.IsNamed(type, "System.Numerics", "BitOperations"));
    }

    private static bool IsDeterministicSystemMember(MemberRow? row)
    {
        return row is null || !row.Is(MemberClasses.Hidden) && !row.Is(MemberClasses.Effect);
    }

    /// <summary>The key of this <c>Add</c> differs from every key added before it to the same empty dictionary.</summary>
    private static bool AddsNewKey(MemberUse use, IMethodSymbol method, IParameterSymbol keyParameter, bool sorted)
    {
        if (use.Operation is not IInvocationOperation invocation || Constant(use.Argument(keyParameter.Name), keyParameter.Type) is not { } key)
            return false;

        var earlier = new List<object>();
        IOperation? comparer;
        if (invocation.Parent is IObjectOrCollectionInitializerOperation { Parent: IObjectCreationOperation creation } initializer)
        {
            // A derived type can add entries or set a comparer in its constructor, so the created type is the one that
            // declares Add.
            if (!SameType(creation.Type, method.ContainingType) || !CreatesEmpty(creation.Arguments, out comparer))
                return false;

            foreach (var element in initializer.Initializers)
            {
                if (element == invocation)
                    break;

                if (KeyOf(element, method, keyParameter) is not { } value)
                    return false;

                earlier.Add(value);
            }
        }
        else
        {
            var receiver = invocation.Instance is null ? null : MemberFacts.Strip(invocation.Instance);
            while (receiver is IInvocationOperation previous
                   && SymbolEqualityComparer.Default.Equals(previous.TargetMethod.OriginalDefinition, method.OriginalDefinition))
            {
                if (KeyOf(previous, method, keyParameter) is not { } value)
                    return false;

                earlier.Add(value);
                receiver = previous.Instance is null ? null : MemberFacts.Strip(previous.Instance);
            }

            if (!IsEmptyStart(receiver, method.ContainingType, out comparer))
                return false;
        }

        return Equality(sorted, comparer, keyParameter.Type) is { } equal && !Contains(earlier, key, equal);
    }

    private static object? KeyOf(IOperation element, IMethodSymbol method, IParameterSymbol keyParameter)
    {
        if (element is not IInvocationOperation add
            || !SymbolEqualityComparer.Default.Equals(add.TargetMethod.OriginalDefinition, method.OriginalDefinition))
            return null;

        foreach (var argument in add.Arguments)
            if (argument.Parameter?.Ordinal == keyParameter.Ordinal)
                return Constant(argument.Value, keyParameter.Type);

        return null;
    }

    /// <summary>A creation that receives no entries: no arguments, a capacity, or a key comparer.</summary>
    private static bool CreatesEmpty(ImmutableArray<IArgumentOperation> arguments, out IOperation? comparer)
    {
        comparer = null;
        foreach (var argument in arguments)
        {
            if (argument.Parameter?.Type is not { } type)
                return false;

            if (type.SpecialType == SpecialType.System_Int32)
                continue;

            if (!IsComparerType(type))
                return false;

            comparer = argument.Value;
        }

        return true;
    }

    /// <summary><c>Empty</c> of the dictionary type, or a static <c>Create</c> of its factory without entries.</summary>
    private static bool IsEmptyStart(IOperation? start, INamedTypeSymbol dictionary, out IOperation? comparer)
    {
        comparer = null;
        switch (start)
        {
            case IFieldReferenceOperation { Instance: null, Field: { Name: "Empty" } field }:
                return SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, dictionary.OriginalDefinition);
            case IPropertyReferenceOperation { Instance: null, Property: { Name: "Empty" } property }:
                return SymbolEqualityComparer.Default.Equals(property.ContainingType.OriginalDefinition, dictionary.OriginalDefinition);
            case IInvocationOperation { Instance: null, TargetMethod: { Name: "Create" } create } invocation
                when create.ContainingType.Name + "`2" == dictionary.OriginalDefinition.MetadataName
                     && SymbolEqualityComparer.Default.Equals(create.ContainingType.ContainingNamespace, dictionary.ContainingNamespace)
                     && SymbolEqualityComparer.Default.Equals(create.ReturnType.OriginalDefinition, dictionary.OriginalDefinition):
                foreach (var argument in invocation.Arguments)
                {
                    if (argument.Parameter?.Type is not { } type || !IsComparerType(type))
                        return false;

                    // Create(keyComparer, valueComparer): the first comparer orders or compares the keys.
                    comparer ??= argument.Value;
                }

                return true;
            default:
                return false;
        }
    }

    /// <summary>The pairs of a source: an array, a collection expression without spreads, or a collection initializer.</summary>
    private static IReadOnlyList<IOperation>? Elements(IOperation source)
    {
        if (FormatFacts.Elements(source) is { } elements)
            return elements;

        // A System collection keeps what its Add receives; a derived or other type can add, drop or repeat entries.
        if (MemberFacts.Strip(source) is not IObjectCreationOperation { Initializer: { } initializer, Type: { } created } creation
            || !SystemTypes.IsDeclaredInSystem(created) || !CreatesEmpty(creation.Arguments, out var comparer) || comparer is not null)
            return null;

        var values = new List<IOperation>();
        foreach (var element in initializer.Initializers)
        {
            if (element is not IInvocationOperation { Arguments.Length: 1 } add || !SameType(created, add.TargetMethod.ContainingType))
                return null;

            values.Add(add.Arguments[0].Value);
        }

        return values;
    }

    /// <summary>The key of one element, through the selector when there is one.</summary>
    private static IOperation? SelectedKey(IOperation element, IOperation? selector)
    {
        var value = MemberFacts.Strip(element);
        if (selector is null)
            return Member(value, null, 0);

        if (MemberFacts.Strip(selector) is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda }
            || lambda.Symbol.Parameters.Length != 1 || lambda.Body.Operations.Length != 1
            || lambda.Body.Operations[0] is not IReturnOperation { ReturnedValue: { } returned })
            return null;

        var parameter = lambda.Symbol.Parameters[0];
        return MemberFacts.Strip(returned) switch
        {
            IParameterReferenceOperation reference when SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter) => value,
            IFieldReferenceOperation { Instance: IParameterReferenceOperation reference, Field: var field }
                when SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter)
                => Member(value, null, TupleIndex(field)),
            IPropertyReferenceOperation { Instance: IParameterReferenceOperation reference, Property: { Parameters.IsEmpty: true } property }
                when SymbolEqualityComparer.Default.Equals(reference.Parameter, parameter)
                => Member(value, property.Name, property.Name == "Key" ? 0 : -1),
            _ => null
        };
    }

    /// <summary>
    ///     A part of a pair written in place: element <paramref name="position" /> of a tuple, the key of a
    ///     <c>KeyValuePair</c> built by its constructor or by <c>KeyValuePair.Create</c>, or the property
    ///     <paramref name="name" /> of an anonymous object.
    /// </summary>
    private static IOperation? Member(IOperation value, string? name, int position)
    {
        switch (value)
        {
            case ITupleOperation tuple when position >= 0 && position < tuple.Elements.Length:
                return tuple.Elements[position];
            case IObjectCreationOperation { Constructor: { } constructor } creation
                when position == 0 && SystemTypes.IsNamed(constructor.ContainingType, "System.Collections.Generic", "KeyValuePair", 2):
                return Argument(creation.Arguments, 0);
            case IInvocationOperation { Instance: null, TargetMethod: { Name: "Create" } create } invocation
                when position == 0 && SystemTypes.IsNamed(create.ContainingType, "System.Collections.Generic", "KeyValuePair"):
                return Argument(invocation.Arguments, 0);
            case IAnonymousObjectCreationOperation anonymous when name is not null:
                foreach (var initializer in anonymous.Initializers)
                    if (initializer is ISimpleAssignmentOperation { Target: IPropertyReferenceOperation { Property.Name: var assigned } } assignment
                        && assigned == name)
                        return assignment.Value;

                return null;
            default:
                return null;
        }
    }

    private static IOperation? Argument(ImmutableArray<IArgumentOperation> arguments, int ordinal)
    {
        foreach (var argument in arguments)
            if (argument.Parameter?.Ordinal == ordinal)
                return argument.Value;

        return null;
    }

    // Item1 is position 0; a named element stands for the ItemN field it names.
    private static int TupleIndex(IFieldSymbol field)
    {
        var name = (field.CorrespondingTupleField ?? field).Name;
        return name.StartsWith("Item", StringComparison.Ordinal) && int.TryParse(name.Substring(4), out var number) ? number - 1 : -1;
    }

    /// <summary>The key type of a parameter of type <c>IEnumerable&lt;KeyValuePair&lt;K, V&gt;&gt;</c> or of tuples.</summary>
    private static ITypeSymbol? PairKeyType(ITypeSymbol source)
    {
        return source is INamedTypeSymbol { TypeArguments: { Length: 1 } arguments }
               && arguments[0] is INamedTypeSymbol { TypeArguments: { Length: > 0 } parts }
            ? parts[0]
            : null;
    }

    /// <summary>
    ///     The constant a key expression holds once converted to the key type. A constant of another runtime type, such
    ///     as an <c>int</c> literal for a <c>long</c> key, is not compared, since equality differs across types.
    /// </summary>
    private static object? Constant(IOperation? key, ITypeSymbol keyType)
    {
        if (key is null)
            return null;

        var value = key;
        while (value is IConversionOperation conversion && !SymbolEqualityComparer.Default.Equals(conversion.Type, keyType)
                                                       && conversion.OperatorMethod is null)
            value = conversion.Operand;

        if (value.ConstantValue is not { HasValue: true, Value: { } constant })
            return null;

        var type = keyType.TypeKind == TypeKind.Enum ? (keyType as INamedTypeSymbol)?.EnumUnderlyingType : keyType;
        return type is not null && HasRuntimeType(constant, type.SpecialType) ? constant : null;
    }

    private static bool HasRuntimeType(object constant, SpecialType type)
    {
        return type switch
        {
            SpecialType.System_String => constant is string,
            SpecialType.System_Char => constant is char,
            SpecialType.System_Boolean => constant is bool,
            SpecialType.System_SByte => constant is sbyte,
            SpecialType.System_Byte => constant is byte,
            SpecialType.System_Int16 => constant is short,
            SpecialType.System_UInt16 => constant is ushort,
            SpecialType.System_Int32 => constant is int,
            SpecialType.System_UInt32 => constant is uint,
            SpecialType.System_Int64 => constant is long,
            SpecialType.System_UInt64 => constant is ulong,
            SpecialType.System_Single => constant is float,
            SpecialType.System_Double => constant is double,
            SpecialType.System_Decimal => constant is decimal,
            _ => false
        };
    }

    /// <summary>The equality that the key comparer applies to constants, or null when the comparer is not known.</summary>
    private static Func<object, object, bool>? Equality(bool sorted, IOperation? comparer, ITypeSymbol keyType)
    {
        var text = keyType.SpecialType == SpecialType.System_String;
        var stripped = comparer is null ? null : MemberFacts.Strip(comparer);
        if (stripped is null || stripped.ConstantValue is { HasValue: true, Value: null } || IsDefaultComparer(stripped))
            return sorted && text ? null : Equals;

        if (stripped is IPropertyReferenceOperation { Instance: null, Property: { Name: var name } property }
            && SystemTypes.IsNamed(property.ContainingType, "System", "StringComparer") && text)
            return name switch
            {
                "Ordinal" => Equals,
                "OrdinalIgnoreCase" => static (left, right) => StringComparer.OrdinalIgnoreCase.Equals(left, right),
                _ => null
            };

        return null;

        static bool IsDefaultComparer(IOperation operation)
        {
            return operation is IPropertyReferenceOperation { Instance: null, Property: { Name: "Default" } property }
                   && (SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "EqualityComparer", 1)
                       || SystemTypes.IsNamed(property.ContainingType, "System.Collections.Generic", "Comparer", 1));
        }
    }

    private static bool Contains(List<object> keys, object key, Func<object, object, bool> equal)
    {
        foreach (var other in keys)
            if (equal(other, key))
                return true;

        return false;
    }

    private static bool SameType(ITypeSymbol? left, ITypeSymbol? right)
    {
        return left is not null && right is not null && SymbolEqualityComparer.Default.Equals(left.OriginalDefinition, right.OriginalDefinition);
    }

    private static IParameterSymbol? Parameter(IMethodSymbol method, string name)
    {
        foreach (var parameter in method.Parameters)
            if (parameter.Name == name)
                return parameter;

        return null;
    }

    private static bool IsSorted(INamedTypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
            if (current.Name.StartsWith("Sorted", StringComparison.Ordinal) || current.Name.StartsWith("ImmutableSorted", StringComparison.Ordinal))
                return true;

        return false;
    }

    private static bool IsComparerType(ITypeSymbol type)
    {
        return SystemTypes.IsNamed(type, "System.Collections.Generic", "IEqualityComparer", 1) || IsComparerOfOrder(type);
    }

    private static bool IsComparerOfOrder(ITypeSymbol type)
    {
        return SystemTypes.IsNamed(type, "System.Collections.Generic", "IComparer", 1);
    }
}
