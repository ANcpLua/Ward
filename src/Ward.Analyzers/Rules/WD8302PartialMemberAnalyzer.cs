using System;
using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Rules;

/// <summary>
///     Reports uses of partial members and operations in the functional core: members whose row in the member table
///     is <c>partial</c>, dictionary reads, positional reads and writes, division and remainder, and downcasts.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8302PartialMemberAnalyzer : DiagnosticAnalyzer
{
    private const string CastInstead = "a type pattern such as value is Derived derived";

    private const string KeyInstead = "TryGetValue(key, out var value)";

    private const string PositionInstead = "a list pattern, or check the index against Length or Count first";

    // A list pattern cannot stand in for a write, so the index test leads and the pattern is named as its guard.
    private const string PositionWriteInstead = "check the index against Length or Count first, or guard the write with a list pattern";

    // An array of a derived element type can stand in for the array, and it rejects a value of another type.
    private const string CovariantStoreInstead =
        "write into an array that this member creates with new T[n], an array initializer or a collection expression, or that a readonly field of its type receives only from such creations, or build an ImmutableArray<T>, since an array of a derived element type throws ArrayTypeMismatchException for a value of another type";

    private const string DivisionInstead = "check that the divisor is not 0 first";

    private const string SizeInstead = "check that the size is not negative first, or take it from a Length or Count";
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8302];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterOperationAction(Analyze,
                        OperationKind.Invocation, OperationKind.MethodReference, OperationKind.ObjectCreation, OperationKind.PropertyReference,
                        OperationKind.FieldReference, OperationKind.ArrayElementReference, OperationKind.ImplicitIndexerReference,
                        OperationKind.BinaryOperator, OperationKind.UnaryOperator, OperationKind.Increment, OperationKind.Decrement,
                        OperationKind.CompoundAssignment, OperationKind.Conversion, OperationKind.ArrayCreation);
        });
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        // The operation forms first: they also cover arrays, built-in operators and casts, which are no members.
        switch (context.Operation)
        {
            case IArrayCreationOperation creation:
                AnalyzeArraySizes(context, creation.DimensionSizes);
                return;
            case IArrayElementReferenceOperation array:
                AnalyzePosition(context, array.ArrayReference, array.Indices);
                return;
            case IImplicitIndexerReferenceOperation indexer
                when IsPositionalType(indexer.IndexerSymbol.ContainingType)
                     || SystemTypes.IsNamed(indexer.IndexerSymbol.ContainingType, "System", "ArraySegment", 1):
                AnalyzePosition(context, indexer.Instance, [indexer.Argument]);
                return;
            case IPropertyReferenceOperation reference when IsKeyOrPositionIndexer(reference.Property):
                AnalyzeIndexer(context, reference);
                return;
            case IBinaryOperation { Syntax: BinaryExpressionSyntax syntax } binary
                when IsDivision(binary.OperatorKind, binary.LeftOperand, binary.RightOperand):
                AnalyzeDivision(context, binary.RightOperand, syntax.OperatorToken);
                return;
            case ICompoundAssignmentOperation { Syntax: AssignmentExpressionSyntax syntax } compound
                when IsDivision(compound.OperatorKind, compound.Target, compound.Value):
                AnalyzeDivision(context, compound.Value, syntax.OperatorToken);
                return;
            case IConversionOperation
                {
                    IsImplicit: false,
                    Syntax: CastExpressionSyntax cast,
                    Operand.Type: INamedTypeSymbol { SpecialType: not SpecialType.System_Object } source,
                    Type: INamedTypeSymbol destination
                } when IsPartialCast(context.Compilation, source, destination):
                Report(context, cast.GetLocation(), "cast", CastInstead);
                return;
        }

        // Every other member of a Pure type: its row in the member table.
        foreach (var use in MemberUses.Of(context.Operation))
        {
            if (!use.Row.Is(MemberClasses.Partial)
                || use.Row.Precondition is { } precondition && PartialUseGuards.GuardsPrecondition(use, precondition))
                continue;

            Report(context, use.Location, use.Name, use.Row.Instead);
            return;
        }
    }

    private static bool IsDivision(BinaryOperatorKind kind, IOperation left, IOperation divisor)
    {
        return kind is BinaryOperatorKind.Divide or BinaryOperatorKind.Remainder
               && SystemTypes.HasIntegerDivision(left.Type) && SystemTypes.HasIntegerDivision(divisor.Type);
    }

    // A position is declared as one: the indexer of Dictionary<TKey, TValue>.AlternateLookup<int> takes a key that
    // happens to be an int, and its rows in the member table decide it.
    private static bool IsKeyOrPositionIndexer(IPropertySymbol property)
    {
        var definition = property.OriginalDefinition;
        return definition is { IsIndexer: true, Parameters.Length: 1 }
               && (IsDictionaryIndexer(definition.ContainingType, definition.Parameters[0].Type)
                   || IsPositionalType(definition.ContainingType) && IsPositionIndex(definition.Parameters[0].Type));
    }

    private static void AnalyzeIndexer(OperationAnalysisContext context, IPropertyReferenceOperation reference)
    {
        var definition = reference.Property.OriginalDefinition;
        if (IsDictionaryIndexer(definition.ContainingType, definition.Parameters[0].Type))
        {
            if (!WriteOnlyTarget(reference))
                Report(context, MemberSyntax.ElementAccessLocation(reference.Syntax), "this[]", KeyInstead);

            return;
        }

        if (reference.Arguments.Length == 1)
            AnalyzePosition(context, reference.Instance, [reference.Arguments[0].Value]);
    }

    private static void AnalyzePosition(OperationAnalysisContext context, IOperation? collection, ImmutableArray<IOperation> indices)
    {
        // A write checks the index as a read does: before the assignment, and before the call that takes the element
        // as a ref or out argument (measured 2026-12-04 with SDK 11.0.100, docs/rules/WD8302.md).
        var use = context.Operation;
        if (!PartialUseGuards.GuardsPosition(use, collection, indices))
            Report(context, MemberSyntax.ElementAccessLocation(use.Syntax), "this[]", IsWritten(use) ? PositionWriteInstead : PositionInstead);
        else if (collection?.Type is IArrayTypeSymbol array && TakesElementForWriting(use, context.ContainingSymbol)
                 && !StoresNull(use, array.ElementType) && !PartialUseGuards.IsExactArray(use, collection, array))
            Report(context, MemberSyntax.ElementAccessLocation(use.Syntax), "this[]", CovariantStoreInstead);
        else if (collection?.Type is INamedTypeSymbol { TypeArguments.Length: 1 } segment
                 && SystemTypes.IsNamed(segment, "System", "ArraySegment", 1)
                 && IsWritten(use)
                 && !StoresNull(use, segment.TypeArguments[0])
                 && !PartialUseGuards.IsExactArraySegment(use, collection, segment.TypeArguments[0], context.Compilation))
            Report(context, MemberSyntax.ElementAccessLocation(use.Syntax), "this[]", CovariantStoreInstead);
    }

    // The forms that store into the element or take a writable reference to it, which the runtime checks against the
    // element type of the array: a store, a ref or out argument, a ref local, a ref return and a ref assignment. An in
    // or ref readonly reference is checked by nothing.
    private static bool TakesElementForWriting(IOperation reference, ISymbol containingSymbol)
    {
        if (IsWritten(reference))
            return true;

        var holder = Holder(reference);
        return holder.Parent switch
        {
            IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.RefKind: RefKind.Ref } } => true,
            IReturnOperation => EnclosingFunction(holder, containingSymbol) is { RefKind: RefKind.Ref },
            ISimpleAssignmentOperation { IsRef: true } assignment when assignment.Value == holder => assignment.Target switch
            {
                ILocalReferenceOperation local => local.Local.RefKind == RefKind.Ref,
                IParameterReferenceOperation parameter => parameter.Parameter.RefKind == RefKind.Ref,
                IFieldReferenceOperation field => field.Field.RefKind == RefKind.Ref,
                _ => true
            },
            _ => false
        };
    }

    private static IMethodSymbol? EnclosingFunction(IOperation operation, ISymbol containingSymbol)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
            switch (current)
            {
                case IAnonymousFunctionOperation lambda:
                    return lambda.Symbol;
                case ILocalFunctionOperation local:
                    return local.Symbol;
            }

        return containingSymbol as IMethodSymbol;
    }

    // Storing null directly into an array element compiles to stelem.ref and passes every reference-type array check.
    // A conditional ref expression ((flag ? ref slots[0] : ref other) = null) compiles to ldelema, which checks the
    // array element type even when storing null (measured 2026-12-05 with SDK 11.0.100), so Holder is not walked here.
    // default(T) of the element type itself is null or a value of a non-covariant value-type array; default(Nullable<U>)
    // boxes to null for any reference-type element.
    private static bool StoresNull(IOperation reference, ITypeSymbol element)
    {
        switch (reference.Parent)
        {
            case ISimpleAssignmentOperation { IsRef: false } assignment when assignment.Target == reference:
                return IsNullOrDefault(assignment.Value, element);
            case ICoalesceAssignmentOperation coalesce when coalesce.Target == reference:
                return IsNullOrDefault(coalesce.Value, element);
            case ITupleOperation { Parent: IDeconstructionAssignmentOperation deconstruction } targets when deconstruction.Target == targets:
                var index = targets.Elements.IndexOf(reference);
                return MemberFacts.Strip(deconstruction.Value) is ITupleOperation values && index >= 0 && index < values.Elements.Length
                       && IsNullOrDefault(values.Elements[index], element);
            default:
                return false;
        }
    }

    // The null constant through any conversion: a boxed default(int) stays the constant 0. A default only of the
    // element type itself, or default(Nullable<U>) boxed into a reference-type element (which produces null).
    private static bool IsNullOrDefault(IOperation value, ITypeSymbol element)
    {
        var stripped = MemberFacts.Strip(value);
        if (stripped.ConstantValue is { HasValue: true, Value: null })
            return true;

        if (stripped is not IDefaultValueOperation { Type: { } type })
            return false;

        return SymbolEqualityComparer.Default.Equals(type, element)
               || element.IsReferenceType && type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };
    }

    // The operation that takes the element as a reference: the element itself, or the conditional ref expression that
    // picks it, as in (flag ? ref slots[0] : ref other) = value.
    private static IOperation Holder(IOperation reference)
    {
        var current = reference;
        while (current.Parent is IConditionalOperation { IsRef: true } conditional && conditional.Condition != current)
            current = conditional;

        return current;
    }

    // A ref or out argument of a dynamic call, which binds at run time without parameter symbols.
    private static bool IsDynamicRefArgument(IOperation reference)
    {
        return reference.Parent switch
        {
            IDynamicInvocationOperation invocation when invocation.Arguments.IndexOf(reference) is >= 0 and var index
                => invocation.GetArgumentRefKind(index) is RefKind.Ref or RefKind.Out,
            IDynamicObjectCreationOperation creation when creation.Arguments.IndexOf(reference) is >= 0 and var index
                => creation.GetArgumentRefKind(index) is RefKind.Ref or RefKind.Out,
            IDynamicIndexerAccessOperation access when access.Arguments.IndexOf(reference) is >= 0 and var index
                => access.GetArgumentRefKind(index) is RefKind.Ref or RefKind.Out,
            _ => false
        };
    }

    private static bool IsDictionaryIndexer(INamedTypeSymbol type, ITypeSymbol keyType)
    {
        if (!IsInSystemCollections(type))
            return false;

        if (IsDictionaryInterfaceWithKey(type, keyType))
            return true;

        foreach (var @interface in type.AllInterfaces)
            if (IsDictionaryInterfaceWithKey(@interface, keyType))
                return true;

        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
            if (current is
                {
                    ContainingType: null,
                    MetadataName: "KeyedCollection`2",
                    ContainingNamespace: { Name: "ObjectModel", ContainingNamespace: { Name: "Collections" } collections }
                }
                && SystemTypes.IsSystemNamespace(collections.ContainingNamespace)
                && SymbolEqualityComparer.Default.Equals(keyType, current.TypeArguments[0]))
                return true;

        return false;
    }

    private static bool IsDictionaryInterfaceWithKey(INamedTypeSymbol type, ITypeSymbol keyType)
    {
        return type is
               {
                   ContainingType: null,
                   MetadataName: "IDictionary`2" or "IReadOnlyDictionary`2",
                   ContainingNamespace: { Name: "Generic", ContainingNamespace: { Name: "Collections" } collections }
               }
               && SystemTypes.IsSystemNamespace(collections.ContainingNamespace)
               && SymbolEqualityComparer.Default.Equals(keyType, type.TypeArguments[0]);
    }

    // BitVector32 takes a bit mask in its int indexer, which no value is out of range for (measured 2026-12-04). A
    // StringBuilder's indexer is a position as well, also through ^ (measured 2026-12-05).
    private static bool IsPositionalType(ITypeSymbol? type)
    {
        return type is IArrayTypeSymbol || type?.SpecialType == SpecialType.System_String || type is not null && Mutators.IsStringBuilder(type)
               || (type is INamedTypeSymbol named
                   && (IsInSystemCollections(named) && !SystemTypes.IsNamed(named, "System.Collections.Specialized", "BitVector32")
                       || IsSystemType(named, "Span`1") || IsSystemType(named, "ReadOnlySpan`1")));
    }

    private static bool IsPositionIndex(ITypeSymbol type)
    {
        return type.SpecialType == SpecialType.System_Int32 || IsSystemType(type, "Index") || IsSystemType(type, "Range");
    }

    private static bool IsInSystemCollections(INamedTypeSymbol type)
    {
        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
            if (ns.Name == "Collections" && SystemTypes.IsSystemNamespace(ns.ContainingNamespace))
                return true;

        return false;
    }

    private static bool IsSystemType(ITypeSymbol type, string metadataName)
    {
        return type.ContainingType is null && type.MetadataName == metadataName && SystemTypes.IsSystemNamespace(type.ContainingNamespace);
    }

    // A negative size throws OverflowException at the creation (measured 2026-12-05 with SDK 11.0.100); a negative
    // constant size is the compiler's error CS0248.
    private static void AnalyzeArraySizes(OperationAnalysisContext context, ImmutableArray<IOperation> sizes)
    {
        foreach (var size in sizes)
            if (!size.ConstantValue.HasValue && !PartialUseGuards.GuardsArraySize(context.Operation, size))
                Report(context, size.Syntax.GetLocation(), "new[]", SizeInstead);
    }

    private static void AnalyzeDivision(OperationAnalysisContext context, IOperation divisor, SyntaxToken token)
    {
        if (!IsKnownNonzero(divisor) && !PartialUseGuards.GuardsDivisor(context.Operation, divisor))
            Report(context, token.GetLocation(), token.ValueText, DivisionInstead);
    }

    private static bool IsKnownNonzero(IOperation value)
    {
        while (true)
        {
            if (value.ConstantValue is { HasValue: true, Value: var constant })
            {
                return constant switch
                {
                    IntPtr signed => signed != IntPtr.Zero,
                    UIntPtr unsigned => unsigned != UIntPtr.Zero,
                    (sbyte)0 or (byte)0 or (short)0 or (ushort)0 or 0 or 0U or 0L or 0UL or 0m or '\0' => false,
                    _ => true
                };
            }

            if (value is not IConversionOperation { Operand: { Type: { } operandType } operand } conversion)
                return false;

            var wrapsInNullable = conversion.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
                                  && SymbolEqualityComparer.Default.Equals(nullable.TypeArguments[0], operandType);
            var widensToWideInteger = SystemTypes.IsWideInteger(conversion.Type) && conversion.Conversion.IsImplicit
                                                                                 && SystemTypes.HasIntegerDivision(operandType);
            if (!wrapsInNullable && !widensToWideInteger)
                return false;

            value = operand;
        }
    }

    private static bool IsPartialCast(Compilation compilation, ITypeSymbol source, ITypeSymbol destination)
    {
        return compilation.ClassifyConversion(source, destination) is { IsExplicit: true, IsReference: true } or { IsUnboxing: true };
    }

    // The target of an assignment, a compound assignment, ??=, ++ or --, a ref or out argument, or a deconstruction.
    private static bool IsWritten(IOperation reference)
    {
        var holder = Holder(reference);
        return holder.Parent switch
        {
            IAssignmentOperation assignment => assignment.Target == holder,
            IIncrementOrDecrementOperation => true,
            IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out } => true,
            _ => IsDynamicRefArgument(holder) || WriteOnlyTarget(holder)
        };
    }

    private static bool WriteOnlyTarget(IOperation reference)
    {
        if (reference.Parent is ISimpleAssignmentOperation simple)
            return simple.Target == reference;

        if (reference.Parent is IArgumentOperation { Parameter.RefKind: RefKind.Out })
            return true;

        var current = reference;
        while (current.Parent is ITupleOperation tuple)
            current = tuple;

        return current != reference
               && current.Parent is IDeconstructionAssignmentOperation deconstruction
               && deconstruction.Target == current;
    }

    private static void Report(OperationAnalysisContext context, Location location, string member, string instead)
    {
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8302, location, member, instead));
    }
}
