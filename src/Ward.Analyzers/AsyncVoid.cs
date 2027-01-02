namespace Ward;

/// <summary>
/// An `async void` method and what requires its `void`, shared by WD2001 (nothing does: `Task` is the fix)
/// and WD2005 (an override, interface member, partial declaration or void delegate does, and `Task` does
/// not compile there). 0.1.1's first cut stopped reporting the second kind; a review the same day
/// (2026-12-11) asked for it to be reported with a fix that compiles, since it hides the same bug.
/// </summary>
internal static class AsyncVoid {
    /// <summary>An `async void` method that is not an event handler, with what requires its `void`, or null.</summary>
    public static (IMethodSymbol Symbol, string? RequiredBy)? Classify(
        MethodDeclarationSyntax method,
        SemanticModel model,
        INamedTypeSymbol? eventArgs,
        INamedTypeSymbol? taskType,
        CancellationToken cancellationToken) {
        if (!method.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
            method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } ||
            model.GetDeclaredSymbol(method, cancellationToken) is not { } symbol ||
            IsEventHandler(symbol, eventArgs)) {
            return null;
        }

        return (symbol, RequiredBySignature(symbol) ?? RequiredByDelegate(symbol, model, taskType, cancellationToken));
    }

    public static bool IsEventHandler(IMethodSymbol method, INamedTypeSymbol? eventArgs) =>
        eventArgs is not null &&
        method.Parameters.Length == 2 &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        DerivesFromEventArgs(method.Parameters[1].Type, eventArgs);

    private static bool DerivesFromEventArgs(ITypeSymbol type, INamedTypeSymbol eventArgs) {
        if (SyntaxFacts.InheritsFrom(type, eventArgs)) {
            return true;
        }

        if (type is not ITypeParameterSymbol initial) {
            return false;
        }

        var visited = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default) { initial };
        var stack = new Stack<ITypeParameterSymbol>();
        stack.Push(initial);
        while (stack.Count > 0) {
            foreach (var constraint in stack.Pop().ConstraintTypes) {
                if (SyntaxFacts.InheritsFrom(constraint, eventArgs)) {
                    return true;
                }

                if (constraint is ITypeParameterSymbol next && visited.Add(next)) {
                    stack.Push(next);
                }
            }
        }

        return false;
    }

    // CS0508, CS0738, CS9334 with `Task`; for a partial method the two declarations no longer match.
    private static string? RequiredBySignature(IMethodSymbol method) {
        if (method.OverriddenMethod is { } overridden) {
            return $"the overridden {overridden.ContainingType.Name}.{overridden.Name}";
        }

        if (method.ExplicitInterfaceImplementations.Length > 0) {
            var implemented = method.ExplicitInterfaceImplementations[0];
            return $"{implemented.ContainingType.Name}.{implemented.Name}";
        }

        if (method.PartialDefinitionPart is not null || method.PartialImplementationPart is not null) {
            return "its partial declaration";
        }

        var type = method.ContainingType;
        foreach (var contract in type.AllInterfaces) {
            foreach (var member in contract.GetMembers(method.Name)) {
                if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), method)) {
                    return $"{contract.Name}.{member.Name}";
                }
            }
        }

        return null;
    }

    // `new Timer(OnTick)`, `button.Clicked += OnClicked` with an Action: the method group converts to a
    // delegate that returns void, and with `Task` it no longer does (CS0407). Looked up in every part of the
    // enclosing type for private methods, or the whole file of each part for accessible methods. Not a
    // requirement: an implicit conversion to `Delegate` or `object`, which takes the method's natural type, and
    // an argument where an accessible, compatible overload takes a delegate returning Task (`Task.Run(Process)`
    // then picks `Func<Task>`).
    private static string? RequiredByDelegate(
        IMethodSymbol symbol,
        SemanticModel model,
        INamedTypeSymbol? taskType,
        CancellationToken cancellationToken) {
        var outermost = symbol.ContainingType;
        while (outermost.ContainingType is { } outer) {
            outermost = outer;
        }

        foreach (var part in outermost.DeclaringSyntaxReferences) {
            var scope = symbol.DeclaredAccessibility == Accessibility.Private
                ? part.GetSyntax(cancellationToken)
                : part.SyntaxTree.GetRoot(cancellationToken);
            var scopeModel = part.SyntaxTree == model.SyntaxTree ? model : model.Compilation.GetSemanticModel(part.SyntaxTree);
            foreach (var name in scope.DescendantNodes().OfType<SimpleNameSyntax>()) {
                if (name.Identifier.ValueText != symbol.Name) {
                    continue;
                }

                SyntaxNode reference = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
                if (scopeModel.GetOperation(reference, cancellationToken) is IMethodReferenceOperation { Parent: IDelegateCreationOperation creation } target &&
                    SymbolEqualityComparer.Default.Equals(target.Method.OriginalDefinition, symbol) &&
                    creation.Type is INamedTypeSymbol { DelegateInvokeMethod: { ReturnsVoid: true } } delegateType &&
                    !(creation.IsImplicit &&
                      (creation.Parent is IConversionOperation { Type.TypeKind: not TypeKind.Delegate } ||
                       OverloadTakesValueDelegate(creation.Parent, delegateType, taskType, scopeModel.GetEnclosingSymbol(reference.SpanStart, cancellationToken)?.ContainingType ?? symbol.ContainingType, model.Compilation)))) {
                    return $"the {delegateType.Name} it is passed as";
                }
            }
        }

        return null;
    }

    private static bool OverloadTakesValueDelegate(
        IOperation? argument,
        INamedTypeSymbol originalDelegate,
        INamedTypeSymbol? taskType,
        INamedTypeSymbol? accessFrom,
        Compilation compilation) {
        if (taskType is null ||
            argument is not IArgumentOperation { Parameter: { } parameter } ||
            argument.Parent switch {
                IInvocationOperation invocation => (Method: (IMethodSymbol?)invocation.TargetMethod, Arguments: invocation.Arguments),
                IObjectCreationOperation creation => (Method: creation.Constructor, Arguments: creation.Arguments),
                _ => default,
            } is not { Method: { } called, Arguments: var callArguments } ||
            originalDelegate.DelegateInvokeMethod is not { } originalInvoke) {
            return false;
        }

        var lookupMethod = called.ReducedFrom ?? called;
        var paramOrdinal = SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, lookupMethod)
            ? parameter.Ordinal
            : parameter.Ordinal + 1;
        var provided = new Dictionary<int, IArgumentOperation>(callArguments.Length);
        foreach (var callArg in callArguments) {
            if (callArg.ArgumentKind != ArgumentKind.DefaultValue && callArg.Parameter is { } argParam) {
                var ordinal = SymbolEqualityComparer.Default.Equals(argParam.ContainingSymbol, lookupMethod)
                    ? argParam.Ordinal
                    : argParam.Ordinal + 1;
                provided[ordinal] = callArg;
            }
        }

        var returnValueUsed = argument.Parent?.Parent is not IExpressionStatementOperation;
        foreach (var member in lookupMethod.ContainingType.GetMembers(lookupMethod.Name)) {
            if (member is not IMethodSymbol declared ||
                declared.TypeParameters.Length != lookupMethod.TypeParameters.Length ||
                HasStricterConstraints(declared, lookupMethod)) {
                continue;
            }

            // `Create<int>(this, Pick)`, as Blazor generates for an event: `Func<T, Task>` fits only with the call's type arguments.
            var overload = declared.IsGenericMethod
                ? declared.Construct(lookupMethod.TypeArguments, lookupMethod.TypeArgumentNullableAnnotations)
                : declared;
            if (overload.IsStatic == lookupMethod.IsStatic &&
                overload.IsExtensionMethod == lookupMethod.IsExtensionMethod &&
                (accessFrom is null || compilation.IsSymbolAccessibleWithin(overload, accessFrom)) &&
                (!returnValueUsed || ReturnTypeCompatible(overload.ReturnType, lookupMethod.ReturnType, compilation)) &&
                overload.Parameters.Length > paramOrdinal &&
                ArgumentsFitOverload(overload, paramOrdinal, provided, compilation) &&
                overload.Parameters[paramOrdinal].Type is INamedTypeSymbol { DelegateInvokeMethod: { ReturnsVoid: false } overloadInvoke } &&
                overloadInvoke.Parameters.Length == originalInvoke.Parameters.Length &&
                ParametersCompatible(overloadInvoke, originalInvoke, compilation) &&
                compilation.ClassifyCommonConversion(taskType, overloadInvoke.ReturnType) is { IsIdentity: true } or { IsImplicit: true, IsReference: true }) {
                return true;
            }
        }

        return false;
    }

    // `Construct` checks no constraint, and all that is known of the type arguments is that the method called takes them.
    private static bool HasStricterConstraints(IMethodSymbol overload, IMethodSymbol called) {
        for (var i = 0; i < overload.TypeParameters.Length; i++) {
            var (asked, met) = (overload.TypeParameters[i], called.TypeParameters[i]);
            if ((asked.HasReferenceTypeConstraint && !met.HasReferenceTypeConstraint) ||
                (asked.HasValueTypeConstraint && !met.HasValueTypeConstraint) ||
                (asked.HasConstructorConstraint && !met.HasConstructorConstraint) ||
                asked.ConstraintTypes.Length > met.ConstraintTypes.Length) {
                return true;
            }
        }

        return false;
    }

    private static bool ReturnTypeCompatible(ITypeSymbol overloadReturn, ITypeSymbol originalReturn, Compilation compilation) =>
        SymbolEqualityComparer.Default.Equals(overloadReturn, originalReturn) ||
        (overloadReturn.SpecialType != SpecialType.System_Void &&
         originalReturn.SpecialType != SpecialType.System_Void &&
         compilation.ClassifyCommonConversion(overloadReturn, originalReturn).IsImplicit);

    private static bool ArgumentsFitOverload(
        IMethodSymbol overload,
        int delegateOrdinal,
        Dictionary<int, IArgumentOperation> provided,
        Compilation compilation) {
        foreach (var pair in provided) {
            var ordinal = pair.Key;
            if (ordinal >= overload.Parameters.Length) {
                return false;
            }

            var targetParam = overload.Parameters[ordinal];
            var arg = pair.Value;
            var argNode = arg.Syntax;
            while (argNode is not ArgumentSyntax && argNode.Parent is ExpressionSyntax or ArgumentSyntax) {
                argNode = argNode.Parent;
            }

            if (argNode is ArgumentSyntax { NameColon.Name.Identifier.ValueText: var namedArg } &&
                namedArg != targetParam.Name) {
                return false;
            }

            if (ordinal == delegateOrdinal) {
                continue;
            }
            if (targetParam.RefKind != (arg.Parameter?.RefKind ?? RefKind.None)) {
                return false;
            }

            var argType = arg.Value.Type;
            if (argType is null) {
                if (!targetParam.Type.IsReferenceType &&
                    targetParam.Type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T) {
                    return false;
                }
            } else if (targetParam.RefKind != RefKind.None) {
                if (!SymbolEqualityComparer.Default.Equals(argType, targetParam.Type)) {
                    return false;
                }
            } else if (!SymbolEqualityComparer.Default.Equals(argType, targetParam.Type) &&
                       !compilation.ClassifyCommonConversion(argType, targetParam.Type).IsImplicit) {
                return false;
            }
        }

        for (var i = 0; i < overload.Parameters.Length; i++) {
            if (!provided.ContainsKey(i) && !overload.Parameters[i].IsOptional && !overload.Parameters[i].IsParams) {
                return false;
            }
        }

        return true;
    }

    private static bool ParametersCompatible(IMethodSymbol overloadInvoke, IMethodSymbol originalInvoke, Compilation compilation) {
        for (var i = 0; i < overloadInvoke.Parameters.Length; i++) {
            var expected = overloadInvoke.Parameters[i];
            var actual = originalInvoke.Parameters[i];
            if (expected.RefKind != actual.RefKind) {
                return false;
            }

            if (expected.RefKind != RefKind.None) {
                if (!SymbolEqualityComparer.Default.Equals(expected.Type, actual.Type)) {
                    return false;
                }
            } else if (!SymbolEqualityComparer.Default.Equals(expected.Type, actual.Type) &&
                       compilation.ClassifyCommonConversion(expected.Type, actual.Type) is not { IsImplicit: true, IsReference: true }) {
                return false;
            }
        }

        return true;
    }
}
