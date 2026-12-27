using System;
using System.Collections.Immutable;
using System.Linq;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Rules;

/// <summary>WD8106 reports operations that implicitly read the current culture.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8106CurrentCultureAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8106];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
                    start.RegisterOperationAction(AnalyzeSortedCreation, OperationKind.ObjectCreation, OperationKind.FieldReference,
                        OperationKind.PropertyReference, OperationKind.CollectionExpression);
                    start.RegisterOperationAction(AnalyzeConcatenation, OperationKind.Binary, OperationKind.CompoundAssignment);
                    start.RegisterSyntaxNodeAction(AnalyzeInterpolation, SyntaxKind.InterpolatedStringExpression);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (!CoreScope.IsInCore(context.ContainingSymbol)
            || ReportedAt(invocation, context.Compilation, context.Options.AnalyzerConfigOptionsProvider) is not { } location)
            return;

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8106, location));
    }

    /// <summary>
    ///     Where WD8106 reports a call that reads the current culture, or null. WD8102 leaves the culture of such a
    ///     call to this rule, so a member table row with <c>hidden(culture)</c> gets one report.
    /// </summary>
    internal static Location? ReportedAt(IInvocationOperation invocation, Compilation compilation, AnalyzerConfigOptionsProvider options)
    {
        var method = invocation.TargetMethod;
        var syntax = invocation.Syntax;
        if (syntax is not (InvocationExpressionSyntax or OrderingSyntax)
            || Purity.Classify(method.ContainingType, options, syntax.SyntaxTree) != PurityClass.Pure
            || IsCultureFree(method.ContainingType)
            || method is { Name: "ToString", ContainingType.SpecialType: SpecialType.System_String })
            return null;

        if (syntax is OrderingSyntax ordering)
            return SortsStrings(invocation, compilation) ? ordering.Expression.GetLocation() : null;

        if (!IsCultureSensitiveStringComparison(method)
            && !PassesNullProvider(invocation)
            && !SortsStrings(invocation, compilation)
            && !HasProviderOverload(method)
            && !CreatesSortedByCulture(invocation, compilation))
            return null;

        var name = MemberSyntax.NameToken(syntax);
        return name.RawKind != 0 ? name.GetLocation() : null;
    }

    /// <summary>
    ///     A call that creates a sorted collection of strings, or gives one a new comparer, and leaves the comparer
    ///     missing, a null constant or <c>Comparer&lt;string&gt;.Default</c>: the factories of
    ///     <c>ImmutableSortedSet</c> and <c>ImmutableSortedDictionary</c>, and <c>WithComparer</c> or
    ///     <c>WithComparers</c>. A call that receives a sorted collection or builder keeps its comparer.
    /// </summary>
    private static bool CreatesSortedByCulture(IInvocationOperation invocation, Compilation compilation)
    {
        var method = invocation.TargetMethod;
        var creates = method.IsStatic
            ? method.ContainingType is { Name: "ImmutableSortedSet" or "ImmutableSortedDictionary", ContainingType: null } factory
              && Mutators.IsCollectionsChild(factory.ContainingNamespace, "Immutable")
              && !method.Parameters.Any(static parameter => SortedCollections.IsSorted(parameter.Type, out _))
            : method.Name is "WithComparer" or "WithComparers" && SortedCollections.IsSorted(method.ContainingType, out _);

        return creates && SortedCollections.IsSorted(invocation.Type, out var key) && key?.SpecialType == SpecialType.System_String
               && !SortedCollections.OrdersWithoutCulture(key, SortedCollections.ComparerArgument(invocation.Arguments), compilation);
    }

    /// <summary>
    ///     A constructor of <c>SortedSet&lt;string&gt;</c>, <c>SortedDictionary&lt;string, TValue&gt;</c> or
    ///     <c>SortedList&lt;string, TValue&gt;</c>, a collection expression of a sorted type, or the <c>Empty</c> instance
    ///     of <c>ImmutableSortedSet&lt;string&gt;</c> or <c>ImmutableSortedDictionary&lt;string, TValue&gt;</c>, whose
    ///     sort reads the current culture (docs/rules/WD8106.md).
    /// </summary>
    private static void AnalyzeSortedCreation(OperationAnalysisContext context)
    {
        var operation = context.Operation;
        if (!SortedCollections.IsSorted(operation.Type, out var key) || key?.SpecialType != SpecialType.System_String
                                                                      || !CoreScope.IsInCore(context.ContainingSymbol))
            return;

        var location = operation switch
        {
            IObjectCreationOperation creation when !SortedCollections.OrdersWithoutCulture(key,
                SortedCollections.ComparerArgument(creation.Arguments), context.Compilation) => creation.Syntax switch
            {
                ObjectCreationExpressionSyntax written => MemberSyntax.RightmostNameToken(written.Type).GetLocation(),
                ImplicitObjectCreationExpressionSyntax implicitCreation => implicitCreation.NewKeyword.GetLocation(),
                _ => null
            },
            ICollectionExpressionOperation collection when !SortedCollections.OrdersWithoutCulture(key,
                SortedCollections.ConstructComparer(collection), context.Compilation) => collection.Syntax.GetLocation(),
            IFieldReferenceOperation { Field: { IsStatic: true, Name: "Empty" } } or IPropertyReferenceOperation { Property: { IsStatic: true, Name: "Empty" } }
                when operation.Parent is not IInvocationOperation { TargetMethod.Name: "WithComparer" or "WithComparers" } withComparer
                     || withComparer.Instance != operation => MemberSyntax.NameToken(operation.Syntax) is { RawKind: not 0 } name
                ? name.GetLocation()
                : null,
            _ => null
        };

        if (location is not null && !operation.IsImplicit)
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8106, location));
    }

    private static bool HasProviderOverload(IMethodSymbol method)
    {
        method = method.ReducedFrom ?? method;
        if (method.Parameters.Any(static parameter => IsFormatProvider(parameter.Type)))
            return false;

        foreach (var overload in method.ContainingType.GetMembers(method.Name).OfType<IMethodSymbol>())
        {
            if (overload.Parameters.Length != method.Parameters.Length + 1 || overload.IsStatic != method.IsStatic
                || overload.Arity != method.Arity || overload.DeclaredAccessibility == Accessibility.Private
                || !overload.Parameters.Any(static parameter => IsFormatProvider(parameter.Type)))
                continue;

            var candidate = method.IsGenericMethod ? overload.Construct(method.TypeArguments.ToArray()) : overload;
            var provider = candidate.Parameters.First(parameter => IsFormatProvider(parameter.Type));
            var originalIndex = 0;
            foreach (var extra in candidate.Parameters)
            {
                if (extra.Ordinal == provider.Ordinal)
                    continue;

                var original = method.Parameters[originalIndex];
                if (extra.RefKind != original.RefKind || !SymbolEqualityComparer.Default.Equals(extra.Type, original.Type))
                    break;

                originalIndex++;
            }

            if (originalIndex == method.Parameters.Length)
                return true;
        }

        return false;
    }

    private static bool IsFormatProvider(ITypeSymbol type)
    {
        return MemberSyntax.IsType(type, "System", "IFormatProvider")
               || MemberSyntax.IsType(type, "System.Globalization", "CultureInfo");
    }

    private static bool IsCultureSensitiveStringComparison(IMethodSymbol method)
    {
        return method.ContainingType.SpecialType == SpecialType.System_String
               && method.Name is "Compare" or "CompareTo" or "StartsWith" or "EndsWith" or "IndexOf" or "LastIndexOf"
               && method.Parameters.Any(static parameter => parameter.Type.SpecialType == SpecialType.System_String)
               && !method.Parameters.Any(static parameter => IsFormatProvider(parameter.Type)
                   || MemberSyntax.IsType(parameter.Type, "System", "StringComparison"));
    }

    private static bool PassesNullProvider(IInvocationOperation invocation)
    {
        foreach (var argument in invocation.Arguments)
            if (argument.Parameter is { Type: var type } && IsFormatProvider(type) && IsNullConstant(argument.Value))
                return true;

        return false;
    }

    private static bool IsNullConstant(IOperation operation)
    {
        while (operation is IConversionOperation { OperatorMethod: null } conversion)
            operation = conversion.Operand;

        return operation.ConstantValue is { HasValue: true, Value: null } || operation is IDefaultValueOperation;
    }

    private static bool SortsStrings(IInvocationOperation invocation, Compilation compilation)
    {
        var method = invocation.TargetMethod;
        var owner = method.ContainingType;
        var sortsStrings = method.Name switch
        {
            "Sort" or "BinarySearch" => SortsArrayOrList(invocation),
            _ when MemberSyntax.IsType(owner, "System.Linq", "Enumerable")
                   || MemberSyntax.IsType(owner, "System.Linq", "ImmutableArrayExtensions")
                   || MemberSyntax.IsType(owner, "System", "MemoryExtensions") => LinqUsesString(method),
            _ => false
        };

        if (!sortsStrings)
            return false;

        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not { } parameter)
                continue;

            if (SortedCollections.IsComparerType(parameter.OriginalDefinition.Type)
                && !SortedCollections.IsDefaultStringComparer(argument.Value, compilation))
                return false;

            if (IsOrderingParameter(parameter, static type => MemberSyntax.IsType(type, "System", "IComparable"))
                && !UsesStringCompareTo(argument.Value))
                return false;
        }

        return true;
    }

    private static bool LinqUsesString(IMethodSymbol method)
    {
        return method.Name switch
        {
            "Order" or "OrderDescending" => HasStringTypeArgument(method.TypeArguments),
            "Min" or "Max" => method.ReturnType.SpecialType == SpecialType.System_String,
            "OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "MinBy" or "MaxBy"
                => method.Parameters.Any(static parameter => parameter.Type is INamedTypeSymbol
                    { DelegateInvokeMethod.ReturnType.SpecialType: SpecialType.System_String }),
            _ => false
        };
    }

    private static bool SortsArrayOrList(IInvocationOperation invocation)
    {
        var owner = invocation.TargetMethod.ContainingType;
        if (HasStringTypeArgument(owner.TypeArguments)
            && (MemberSyntax.IsType(owner, "System.Collections.Generic", "List")
            || MemberSyntax.IsType(owner, "System.Collections.Immutable", "ImmutableList")
            || MemberSyntax.IsType(owner, "System.Collections.Immutable", "ImmutableArray")))
            return true;

        if (owner is { Name: "Builder", ContainingType: { } container }
            && HasStringTypeArgument(container.TypeArguments)
            && (MemberSyntax.IsType(container, "System.Collections.Immutable", "ImmutableList")
                || MemberSyntax.IsType(container, "System.Collections.Immutable", "ImmutableArray")))
            return true;

        if (owner.SpecialType != SpecialType.System_Array
            && !MemberSyntax.IsType(owner, "System", "MemoryExtensions")
            && !MemberSyntax.IsType(owner, "System.Collections.Immutable", "ImmutableArray"))
            return false;

        var collection = invocation.Arguments.FirstOrDefault(static argument => argument.Parameter?.Ordinal == 0);
        return collection is not null && (WrittenOperand(collection.Value).Type is IArrayTypeSymbol
            { ElementType.SpecialType: SpecialType.System_String }
            || collection.Parameter?.Type is INamedTypeSymbol sequence && HasStringTypeArgument(sequence.TypeArguments));
    }

    private static bool IsOrderingParameter(IParameterSymbol parameter, Func<ITypeSymbol, bool> matches)
    {
        // Span sorting and searching can infer a concrete strategy type. Its declared constraint identifies the role.
        var declaredType = parameter.OriginalDefinition.Type;
        return declaredType is ITypeParameterSymbol typeParameter
            ? typeParameter.ConstraintTypes.Any(matches)
            : matches(declaredType);
    }

    private static bool HasStringTypeArgument(ImmutableArray<ITypeSymbol> arguments)
    {
        return arguments.Length == 1 && arguments[0].SpecialType == SpecialType.System_String;
    }

    private static bool UsesStringCompareTo(IOperation comparable)
    {
        while (comparable.Type?.SpecialType != SpecialType.System_String)
        {
            if (comparable is not IConversionOperation { Conversion: { IsIdentity: true } or { IsReference: true } } conversion)
                return false;

            comparable = conversion.Operand;
        }

        return comparable.ConstantValue is not { HasValue: true, Value: null };
    }

    private static void AnalyzeInterpolation(SyntaxNodeAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        var literal = (InterpolatedStringExpressionSyntax)context.Node;
        var info = context.SemanticModel.GetTypeInfo(literal, context.CancellationToken);
        var conversion = context.SemanticModel.GetConversion(literal, context.CancellationToken);
        if (info.ConvertedType?.SpecialType != SpecialType.System_String
            && (info.Type?.SpecialType != SpecialType.System_String
                || conversion.IsInterpolatedString || conversion.IsInterpolatedStringHandler))
            return;

        foreach (var hole in literal.Contents.OfType<InterpolationSyntax>())
            if (UsesCurrentCulture(context.SemanticModel.GetTypeInfo(hole.Expression, context.CancellationToken).Type))
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8106, hole.Expression.GetLocation()));
    }

    private static void AnalyzeConcatenation(OperationAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        if (context.Operation is IBinaryOperation
            {
                OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String, OperatorMethod: null,
                Syntax: BinaryExpressionSyntax binary
            } concat)
        {
            ReportOperand(context, concat.LeftOperand, binary.Left);
            ReportOperand(context, concat.RightOperand, binary.Right);
            return;
        }

        if (context.Operation is ICompoundAssignmentOperation
            {
                OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String, OperatorMethod: null,
                Syntax: AssignmentExpressionSyntax assignment
            } compound)
            ReportOperand(context, compound.Value, assignment.Right);
    }

    private static void ReportOperand(OperationAnalysisContext context, IOperation operand, ExpressionSyntax syntax)
    {
        if (UsesCurrentCulture(WrittenOperand(operand).Type))
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8106, syntax.GetLocation()));
    }

    private static IOperation WrittenOperand(IOperation operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
            operation = conversion.Operand;

        return operation;
    }

    private static bool UsesCurrentCulture(ITypeSymbol? type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];

        if (type is null || IsCultureFree(type))
            return false;

        return type is ITypeParameterSymbol parameter
            ? parameter.ConstraintTypes.Any(UsesCurrentCulture)
            : MemberSyntax.IsType(type, "System", "IFormattable")
              || type.AllInterfaces.Any(static candidate => MemberSyntax.IsType(candidate, "System", "IFormattable"));
    }

    private static bool IsCultureFree(ITypeSymbol type)
    {
        return type.SpecialType is SpecialType.System_Char or SpecialType.System_Boolean or SpecialType.System_Enum
               || type.TypeKind == TypeKind.Enum
               || type is ITypeParameterSymbol parameter
               && parameter.ConstraintTypes.Any(static constraint => constraint.SpecialType == SpecialType.System_Enum)
               || MemberSyntax.IsType(type, "System", "Guid")
               || MemberSyntax.IsType(type, "System", "Version")
               || MemberSyntax.IsType(type, "System", "Uri")
               || MemberSyntax.IsType(type, "System.Text", "Rune");
    }
}
