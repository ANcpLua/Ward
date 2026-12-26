namespace Ward;

/// <summary>
/// An `async void` method and what requires its `void`, shared by WD2001 (nothing does: `Task` is the fix)
/// and WD2005 (an override, interface member, partial declaration or void delegate does, and `Task` does
/// not compile there). 0.1.1's first cut stopped reporting the second kind; a review the same day
/// (2026-12-11) asked for it to be reported with a fix that compiles, since it hides the same bug.
/// </summary>
internal static class AsyncVoid {
    /// <summary>An `async void` method that is not an event handler, with what requires its `void`, or null.</summary>
    public static (IMethodSymbol Symbol, string? RequiredBy)? Classify(MethodDeclarationSyntax method, SemanticModel model, CancellationToken cancellationToken) {
        if (!method.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
            method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } ||
            model.GetDeclaredSymbol(method, cancellationToken) is not { } symbol ||
            IsEventHandler(symbol, model.Compilation)) {
            return null;
        }

        return (symbol, RequiredBySignature(symbol) ?? RequiredByDelegate(method, symbol, model, cancellationToken));
    }

    public static bool IsEventHandler(IMethodSymbol method, Compilation compilation) =>
        method.Parameters.Length == 2 &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        compilation.GetTypeByMetadataName("System.EventArgs") is { } eventArgs &&
        (SyntaxFacts.InheritsFrom(method.Parameters[1].Type, eventArgs) ||
         (method.Parameters[1].Type is ITypeParameterSymbol typeParam &&
          typeParam.ConstraintTypes.Any(constraint => SyntaxFacts.InheritsFrom(constraint, eventArgs))));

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
    // delegate that returns void, and with `Task` it no longer does (CS0407). Looked up in the type
    // declaration of this file, which holds such a reference for a private method. Not a requirement: a
    // conversion to `Delegate` or `object`, which takes the method's natural type, and an argument where an
    // overload takes a delegate that returns a value (`Task.Run(Process)` then picks `Func<Task>`).
    private static string? RequiredByDelegate(MethodDeclarationSyntax method, IMethodSymbol symbol, SemanticModel model, CancellationToken cancellationToken) {
        var scope = method.Parent;
        while (scope?.Parent is TypeDeclarationSyntax outer) {
            scope = outer;
        }

        if (scope is null) {
            return null;
        }

        foreach (var name in scope.DescendantNodes().OfType<SimpleNameSyntax>()) {
            if (name.Identifier.ValueText != symbol.Name) {
                continue;
            }

            SyntaxNode reference = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
            if (model.GetOperation(reference, cancellationToken) is IMethodReferenceOperation { Parent: IDelegateCreationOperation creation } target &&
                SymbolEqualityComparer.Default.Equals(target.Method.OriginalDefinition, symbol) &&
                creation.Type is INamedTypeSymbol { DelegateInvokeMethod: { ReturnsVoid: true } } delegateType &&
                creation.Parent is not IConversionOperation { Type.TypeKind: not TypeKind.Delegate } &&
                !OverloadTakesValueDelegate(creation.Parent, delegateType, model.Compilation)) {
                return $"the {delegateType.Name} it is passed as";
            }
        }

        return null;
    }

    private static bool OverloadTakesValueDelegate(IOperation? argument, INamedTypeSymbol originalDelegate, Compilation compilation) {
        if (argument is not IArgumentOperation { Parameter: { } parameter } ||
            argument.Parent switch {
                IInvocationOperation invocation => (Method: (IMethodSymbol?)invocation.TargetMethod, Arguments: invocation.Arguments),
                IObjectCreationOperation creation => (Method: creation.Constructor, Arguments: creation.Arguments),
                _ => default,
            } is not { Method: { } called, Arguments: var callArguments } ||
            compilation.GetTypeByMetadataName("System.Threading.Tasks.Task") is not { } taskType ||
            originalDelegate.DelegateInvokeMethod is not { } originalInvoke) {
            return false;
        }

        var lookupMethod = called.ReducedFrom ?? called;
        var paramOrdinal = SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, lookupMethod)
            ? parameter.Ordinal
            : parameter.Ordinal + 1;
        var providedOrdinals = new HashSet<int>();
        foreach (var callArg in callArguments) {
            if (callArg.ArgumentKind != ArgumentKind.DefaultValue && callArg.Parameter is { } argParam) {
                providedOrdinals.Add(SymbolEqualityComparer.Default.Equals(argParam.ContainingSymbol, lookupMethod)
                    ? argParam.Ordinal
                    : argParam.Ordinal + 1);
            }
        }

        foreach (var member in lookupMethod.ContainingType.GetMembers(lookupMethod.Name)) {
            if (member is IMethodSymbol overload &&
                overload.IsStatic == lookupMethod.IsStatic &&
                overload.IsExtensionMethod == lookupMethod.IsExtensionMethod &&
                overload.Parameters.Length > paramOrdinal &&
                ArgumentsFitOverload(overload, providedOrdinals) &&
                overload.Parameters[paramOrdinal].Type is INamedTypeSymbol { DelegateInvokeMethod: { ReturnsVoid: false } overloadInvoke } &&
                overloadInvoke.Parameters.Length == originalInvoke.Parameters.Length &&
                ParametersCompatible(overloadInvoke, originalInvoke, compilation) &&
                compilation.ClassifyCommonConversion(taskType, overloadInvoke.ReturnType) is { IsIdentity: true } or { IsImplicit: true, IsReference: true }) {
                return true;
            }
        }

        return false;
    }

    private static bool ArgumentsFitOverload(IMethodSymbol overload, HashSet<int> providedOrdinals) {
        foreach (var ordinal in providedOrdinals) {
            if (ordinal >= overload.Parameters.Length) {
                return false;
            }
        }

        for (var i = 0; i < overload.Parameters.Length; i++) {
            if (!providedOrdinals.Contains(i) && !overload.Parameters[i].IsOptional && !overload.Parameters[i].IsParams) {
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
