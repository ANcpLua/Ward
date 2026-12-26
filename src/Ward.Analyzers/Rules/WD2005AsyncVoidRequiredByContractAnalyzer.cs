namespace Ward.Rules;

/// <summary>`async void` whose `void` an override, interface member, partial declaration or void delegate
/// requires (<see cref="AsyncVoid"/>): `Task` does not compile there, so the fix keeps the member
/// synchronous and moves the work into an async Task method that catches its failure. New in Ward 0.1.1.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2005AsyncVoidRequiredByContractAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2005];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var eventArgs = start.Compilation.GetTypeByMetadataName("System.EventArgs");
            var taskType = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            var systemException = start.Compilation.GetTypeByMetadataName("System.Exception");
            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, eventArgs, taskType, systemException), SyntaxKind.MethodDeclaration);
        });

    private static void Analyze(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol? eventArgs,
        INamedTypeSymbol? taskType,
        INamedTypeSymbol? systemException) {
        var method = (MethodDeclarationSyntax)context.Node;
        if (!method.Identifier.IsMissing &&
            AsyncVoid.Classify(method, context.SemanticModel, eventArgs, taskType, context.CancellationToken) is { RequiredBy: { } requiredBy } &&
            !CatchesEverything(method, context.SemanticModel, systemException, context.CancellationToken)) {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2005, method.Identifier.GetLocation(), method.Identifier.Text, requiredBy));
        }
    }

    // A body that is one `try` with a `catch` or `catch (Exception)`, without a filter or any `throw` escaping
    // a catch or finally block, is what the fix builds: no exception leaves the member. Up to 0.1.2 it was reported (issue 1).
    private static bool CatchesEverything(
        MethodDeclarationSyntax method,
        SemanticModel model,
        INamedTypeSymbol? systemException,
        CancellationToken cancellationToken) {
        if (method.Body is not { Statements.Count: 1 } body || body.Statements[0] is not TryStatementSyntax attempt) {
            return false;
        }

        if (attempt.Finally is { Block: var finalBlock } && ContainsThrow(finalBlock)) {
            return false;
        }

        var catchesAll = false;
        foreach (var clause in attempt.Catches) {
            if (ContainsThrow(clause.Block)) {
                return false;
            }

            if (clause.Filter is null &&
                (clause.Declaration is null ||
                 (systemException is not null &&
                  SymbolEqualityComparer.Default.Equals(model.GetTypeInfo(clause.Declaration.Type, cancellationToken).Type, systemException)))) {
                catchesAll = true;
            }
        }

        return catchesAll;
    }

    private static bool ContainsThrow(BlockSyntax block) =>
        block.DescendantNodes(static node => node is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax)
            .Any(static node => node is ThrowStatementSyntax or ThrowExpressionSyntax);
}
