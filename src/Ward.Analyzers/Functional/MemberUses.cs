using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Functional;

/// <summary>One use of a member that has a row in the member table.</summary>
internal sealed class MemberUse(
    IOperation operation,
    ISymbol member,
    MemberRow row,
    string name,
    Location location,
    IOperation? sized,
    IOperation? receiver,
    IReadOnlyDictionary<string, IOperation?> arguments)
{
    /// <summary>The operation that calls, reads, writes or creates through the member.</summary>
    public IOperation Operation { get; } = operation;

    /// <summary>
    ///     The member as the use binds it, with its type arguments; an extension method in its static form. The facts of
    ///     a precondition read its type arguments and parameters.
    /// </summary>
    public ISymbol Member { get; } = member;

    public MemberRow Row { get; } = row;

    /// <summary>How the message names the member.</summary>
    public string Name { get; } = name;

    public Location Location { get; } = location;

    /// <summary>
    ///     What the size <c>n</c> of a precondition measures: the receiver of an instance member, the first argument of
    ///     a static member or a constructor.
    /// </summary>
    public IOperation? Sized { get; } = sized;

    /// <summary>The receiver of an instance member, which a fact names as <c>this</c>; null for a static member or a constructor.</summary>
    private IOperation? Receiver { get; } = receiver;

    /// <summary>The value passed for the parameter of that name, or null when the use passes none the guard can read.</summary>
    public IOperation? Argument(string parameter)
    {
        return arguments.TryGetValue(parameter, out var value) ? value : null;
    }

    /// <summary>The value a fact names: the receiver for <c>this</c>, otherwise the argument for that parameter.</summary>
    public IOperation? Value(string name)
    {
        return name == "this" ? Receiver : Argument(name);
    }
}

/// <summary>
///     Finds the member table rows that an operation uses (docs/model/purity.md): calls, method groups,
///     constructors, properties and indexers by accessor, fields, and user-defined operators and conversions.
/// </summary>
internal static class MemberUses
{
    private static readonly IReadOnlyDictionary<string, IOperation?> NoArguments = new Dictionary<string, IOperation?>();

    public static ImmutableArray<MemberUse> Of(IOperation operation)
    {
        // A constant operator or conversion needs no call at run time, and nameof names a member without using it. A
        // constant field still names its value, as StringComparison.CurrentCulture does.
        if (operation.ConstantValue.HasValue && operation is not IFieldReferenceOperation || InsideNameOf(operation))
            return [];

        return operation switch
        {
            IInvocationOperation invocation
                => Method(operation, invocation.TargetMethod, InvocationLocation(invocation), invocation.Instance, invocation.Arguments),
            IMethodReferenceOperation reference => Method(operation, reference.Method, NameLocation(reference.Syntax), reference.Instance, []),
            IObjectCreationOperation { Constructor: { } constructor } creation
                => Method(operation, constructor, CreationLocation(creation.Syntax), null, creation.Arguments),
            IPropertyReferenceOperation reference => Property(reference),
            IFieldReferenceOperation field when MemberTable.Find(field.Field) is { } row
                                                && NameLocation(field.Syntax) is { } location
                => [new MemberUse(operation, field.Field, row, field.Field.Name, location, field.Instance, field.Instance, NoArguments)],
            IBinaryOperation { OperatorMethod: { } method, Syntax: BinaryExpressionSyntax syntax } binary
                => Operator(operation, method, syntax.OperatorToken, binary.LeftOperand, binary.RightOperand),
            ICompoundAssignmentOperation { OperatorMethod: { } method, Syntax: AssignmentExpressionSyntax syntax } compound
                => Operator(operation, method, syntax.OperatorToken, compound.Target, compound.Value),
            IUnaryOperation { OperatorMethod: { } method } unary => Operator(operation, method, OperatorToken(unary.Syntax), unary.Operand, null),
            IIncrementOrDecrementOperation { OperatorMethod: { } method } step
                => Operator(operation, method, OperatorToken(step.Syntax), step.Target, null),
            IConversionOperation { OperatorMethod: { } method } conversion when MemberTable.Find(Definition(method)) is { } row
                =>
                [
                    new MemberUse(operation, method, row, "conversion to " + conversion.Type?.ToDisplayString(),
                        conversion.Syntax.GetLocation(), null, null, Parameters(method, conversion.Operand, null))
                ],
            // A span conversion of C# 14 carries no operator method; from an array it runs the target's op_Implicit(T[]).
            IConversionOperation { OperatorMethod: null, Operand.Type: IArrayTypeSymbol, Type: INamedTypeSymbol target } conversion
                when Microsoft.CodeAnalysis.CSharp.CSharpExtensions.GetConversion(conversion).IsSpan && ArrayOperator(target) is { } method
                                                                       && MemberTable.Find(Definition(method)) is { } row
                =>
                [
                    new MemberUse(operation, method, row, "conversion to " + target.ToDisplayString(),
                        conversion.Syntax.GetLocation(), null, null, Parameters(method, conversion.Operand, null))
                ],
            _ => []
        };
    }

    private static ImmutableArray<MemberUse> Method(IOperation operation, IMethodSymbol method, Location? location, IOperation? instance,
        ImmutableArray<IArgumentOperation> arguments)
    {
        var definition = Definition(method);
        if (location is null || MemberTable.Find(definition) is not { } row)
            return [];

        // A member of Shared/ConstantMembers.cs that succeeds on constant arguments at analysis time is a constant.
        if (ConstantMembers.Evaluates(definition, arguments))
            return [];

        var values = new Dictionary<string, IOperation?>();
        IOperation? first = null;
        foreach (var argument in arguments)
        {
            if (argument.Parameter is not { } parameter)
                continue;

            values[parameter.Name] = argument.Value;
            if (parameter.Ordinal == 0)
                first = argument.Value;
        }

        var name = method.MethodKind == MethodKind.Constructor ? "new " + method.ContainingType.Name : method.Name;
        var sized = definition.IsStatic || method.MethodKind == MethodKind.Constructor ? first : instance;
        var bound = method.ReducedFrom is null ? method : method.GetConstructedReducedFrom() ?? method;
        return [new MemberUse(operation, bound, row, name, location, sized, instance, values)];
    }

    private static ImmutableArray<MemberUse> Operator(IOperation operation, IMethodSymbol method, SyntaxToken token, IOperation first,
        IOperation? second)
    {
        return MemberTable.Find(Definition(method)) is { } row && token.RawKind != 0
            ? [new MemberUse(operation, method, row, "operator " + token.ValueText, token.GetLocation(), first, null, Parameters(method, first, second))]
            : [];
    }

    private static Dictionary<string, IOperation?> Parameters(IMethodSymbol method, IOperation first, IOperation? second)
    {
        var values = new Dictionary<string, IOperation?>();
        var parameters = method.OriginalDefinition.Parameters;
        if (parameters.Length > 0)
            values[parameters[0].Name] = first;
        if (parameters.Length > 1)
            values[parameters[1].Name] = second;

        return values;
    }

    /// <summary>
    ///     A read uses the getter, a write the setter, a compound assignment, <c>??=</c>, <c>++</c> and <c>--</c>
    ///     both. A setter's precondition reads the assigned value as <c>value</c>.
    /// </summary>
    private static ImmutableArray<MemberUse> Property(IPropertyReferenceOperation reference)
    {
        var property = reference.Property;
        var location = property.IsIndexer ? MemberSyntax.ElementAccessLocation(reference.Syntax) : NameLocation(reference.Syntax);
        if (location is null)
            return [];

        var (reads, writes, assigned) = Access(reference);
        var name = property.IsIndexer ? "this[]" : property.Name;
        var uses = ImmutableArray.CreateBuilder<MemberUse>();
        foreach (var setter in new[] { false, true })
        {
            if ((setter ? !writes : !reads) || MemberTable.Find(property, setter) is not { } row)
                continue;

            var values = new Dictionary<string, IOperation?>();
            foreach (var argument in reference.Arguments)
                if (argument.Parameter is { } parameter)
                    values[parameter.Name] = argument.Value;

            if (setter)
                values["value"] = assigned;

            uses.Add(new MemberUse(reference, property, row, name, location, reference.Instance, reference.Instance, values));
        }

        return uses.ToImmutable();
    }

    private static (bool Reads, bool Writes, IOperation? Assigned) Access(IOperation reference)
    {
        switch (reference.Parent)
        {
            case ISimpleAssignmentOperation simple when simple.Target == reference:
                return (false, true, simple.Value);
            case ICompoundAssignmentOperation compound when compound.Target == reference:
            case ICoalesceAssignmentOperation coalesce when coalesce.Target == reference:
            case IIncrementOrDecrementOperation:
                return (true, true, null);
        }

        var current = reference;
        while (current.Parent is ITupleOperation tuple)
            current = tuple;

        return current != reference && current.Parent is IDeconstructionAssignmentOperation deconstruction && deconstruction.Target == current
            ? (false, true, null)
            : (true, false, null);
    }

    /// <summary>The method whose documentation-comment id the table uses: the declared static form of an extension.</summary>
    private static IMethodSymbol? ArrayOperator(INamedTypeSymbol target)
    {
        foreach (var member in target.GetMembers("op_Implicit"))
            if (member is IMethodSymbol { Parameters.Length: 1 } method && method.Parameters[0].Type is IArrayTypeSymbol
                && SymbolEqualityComparer.Default.Equals(method.ReturnType, target))
                return method;

        return null;
    }

    private static IMethodSymbol Definition(IMethodSymbol method)
    {
        method = method.ReducedFrom ?? method;
        return method.AssociatedExtensionImplementation ?? method;
    }

    private static Location? InvocationLocation(IInvocationOperation invocation)
    {
        return invocation.Syntax switch
        {
            InvocationExpressionSyntax call => NameLocation(call.Expression),
            ConstructorInitializerSyntax initializer => initializer.ThisOrBaseKeyword.GetLocation(),
            PrimaryConstructorBaseTypeSyntax primaryBase => MemberSyntax.RightmostNameToken(primaryBase.Type).GetLocation(),
            OrderingSyntax ordering => ordering.Expression.GetLocation(),
            QueryClauseSyntax or SelectOrGroupClauseSyntax or QueryContinuationSyntax => invocation.Syntax.GetFirstToken().GetLocation(),
            // The Add of a collection initializer; the appends of an interpolated string handler belong to the call that
            // takes the handler.
            _ => invocation is { IsImplicit: true, Parent: IObjectOrCollectionInitializerOperation }
                ? invocation.Syntax.GetLocation()
                : null
        };
    }

    private static Location? NameLocation(SyntaxNode syntax)
    {
        var token = MemberSyntax.NameToken(syntax);
        return token.RawKind != 0 ? token.GetLocation() : null;
    }

    private static Location? CreationLocation(SyntaxNode syntax)
    {
        return syntax switch
        {
            ObjectCreationExpressionSyntax creation => MemberSyntax.RightmostNameToken(creation.Type).GetLocation(),
            ImplicitObjectCreationExpressionSyntax implicitCreation => implicitCreation.NewKeyword.GetLocation(),
            _ => null
        };
    }

    private static SyntaxToken OperatorToken(SyntaxNode syntax)
    {
        return syntax switch
        {
            PrefixUnaryExpressionSyntax prefix => prefix.OperatorToken,
            PostfixUnaryExpressionSyntax postfix => postfix.OperatorToken,
            _ => default
        };
    }

    private static bool InsideNameOf(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is INameOfOperation)
                return true;

        return false;
    }
}
