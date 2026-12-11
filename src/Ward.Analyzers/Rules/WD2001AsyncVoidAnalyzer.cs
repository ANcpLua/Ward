namespace Ward.Rules;

/// <summary>`async void` outside an event handler: methods (AL1300) and, new in Ward, async lambdas that
/// become a void-returning delegate, such as `list.ForEach(async x => await SaveAsync(x))`.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2001AsyncVoidAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2001];

    protected override void Register(AnalysisContext context) {
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.MethodDeclaration);
        context.RegisterOperationAction(AnalyzeLambda, OperationKind.AnonymousFunction);
    }

    private static void AnalyzeLambda(OperationAnalysisContext context) {
        var lambda = (IAnonymousFunctionOperation)context.Operation;
        if (!lambda.Symbol.IsAsync || !lambda.Symbol.ReturnsVoid || IsEventHandler(lambda.Symbol, context.Compilation) ||
            lambda.Syntax is not AnonymousFunctionExpressionSyntax syntax) {
            return;
        }

        var target = lambda.Parent is IDelegateCreationOperation { Parent: IArgumentOperation { Parent: IInvocationOperation call } }
            ? $"The async lambda passed to {call.TargetMethod.Name}"
            : "The async lambda";
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, syntax.AsyncKeyword.GetLocation(), target));
    }

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var method = (MethodDeclarationSyntax)context.Node;
        if (!method.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
            method.ReturnType is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword } ||
            context.SemanticModel.GetDeclaredSymbol(method, context.CancellationToken) is not { } symbol ||
            IsEventHandler(symbol, context.SemanticModel.Compilation) ||
            SignatureIsFixed(symbol) ||
            IsVoidDelegateTarget(method, symbol, context.SemanticModel, context.CancellationToken)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2001, method.Identifier.GetLocation(), $"'{symbol.Name}'"));
    }

    private static bool IsEventHandler(IMethodSymbol method, Compilation compilation) =>
        method.Parameters.Length == 2 &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        compilation.GetTypeByMetadataName("System.EventArgs") is { } eventArgs &&
        SyntaxFacts.InheritsFrom(method.Parameters[1].Type, eventArgs);

    // An override, an interface implementation or a partial method takes its return type from the base,
    // the interface or the partial declaration, so the fix (`void` to `Task`) does not compile there:
    // CS0508, CS0738, CS9334, and for the `partial void On...Changed` hooks that CommunityToolkit.Mvvm
    // generates, a partial pair that no longer matches. The 2026-12-11 debunk applied it to `ICommand.Execute`.
    private static bool SignatureIsFixed(IMethodSymbol method) {
        if (method.IsOverride || method.ExplicitInterfaceImplementations.Length > 0 ||
            method.PartialDefinitionPart is not null || method.PartialImplementationPart is not null) {
            return true;
        }

        var type = method.ContainingType;
        foreach (var contract in type.AllInterfaces) {
            foreach (var member in contract.GetMembers(method.Name)) {
                if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), method)) {
                    return true;
                }
            }
        }

        return false;
    }

    // `new Timer(OnTick)`, `button.Clicked += OnClicked` with an Action: the method group converts to a
    // delegate that returns void, and with `Task` it no longer does (CS0407). Looked up in the type
    // declaration of this file, which holds such a reference for a private method. Still reported: a
    // conversion to `Delegate` or `object`, which takes the method's natural type, and an argument where an
    // overload takes a delegate that returns a value (`Task.Run(Process)` then picks `Func<Task>`).
    private static bool IsVoidDelegateTarget(MethodDeclarationSyntax method, IMethodSymbol symbol, SemanticModel model, CancellationToken cancellationToken) {
        var scope = method.Parent;
        while (scope?.Parent is TypeDeclarationSyntax outer) {
            scope = outer;
        }

        if (scope is null) {
            return false;
        }

        foreach (var name in scope.DescendantNodes().OfType<IdentifierNameSyntax>()) {
            if (name.Identifier.ValueText != symbol.Name) {
                continue;
            }

            SyntaxNode reference = name.Parent is MemberAccessExpressionSyntax access && access.Name == name ? access : name;
            if (model.GetOperation(reference, cancellationToken) is IMethodReferenceOperation { Parent: IDelegateCreationOperation creation } target &&
                SymbolEqualityComparer.Default.Equals(target.Method.OriginalDefinition, symbol) &&
                creation.Type is INamedTypeSymbol { DelegateInvokeMethod.ReturnsVoid: true } &&
                creation.Parent is not IConversionOperation { Type.TypeKind: not TypeKind.Delegate } &&
                !OverloadTakesValueDelegate(creation.Parent)) {
                return true;
            }
        }

        return false;
    }

    private static bool OverloadTakesValueDelegate(IOperation? argument) {
        if (argument is not IArgumentOperation { Parameter: { } parameter } ||
            argument.Parent switch {
                IInvocationOperation invocation => invocation.TargetMethod,
                IObjectCreationOperation creation => creation.Constructor,
                _ => null,
            } is not { } called) {
            return false;
        }

        foreach (var member in called.ContainingType.GetMembers(called.Name)) {
            if (member is IMethodSymbol overload && overload.Parameters.Length > parameter.Ordinal &&
                overload.Parameters[parameter.Ordinal].Type is INamedTypeSymbol { DelegateInvokeMethod.ReturnsVoid: false }) {
                return true;
            }
        }

        return false;
    }
}
