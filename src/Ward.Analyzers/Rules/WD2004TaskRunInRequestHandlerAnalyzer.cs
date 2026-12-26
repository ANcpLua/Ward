namespace Ward.Rules;

/// <summary>`Task.Run` in an MVC action or Razor Pages handler. Migrated from AL1109.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2004TaskRunInRequestHandlerAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2004];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            var compilation = start.Compilation;
            var task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            var controller = compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Mvc.ControllerBase");
            var page = compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Mvc.RazorPages.PageModel");
            if (task is null || (controller is null && page is null)) {
                return;
            }

            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, task, controller, page), SyntaxKind.InvocationExpression);
        });

    private static void Analyze(SyntaxNodeAnalysisContext context, INamedTypeSymbol task, INamedTypeSymbol? controller, INamedTypeSymbol? page) {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression is not (MemberAccessExpressionSyntax { Name.Identifier.Text: "Run" } or SimpleNameSyntax { Identifier.Text: "Run" }) ||
            context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol run ||
            !SymbolEqualityComparer.Default.Equals(run.ContainingType, task)) {
            return;
        }

        for (var current = invocation.Parent; current is not null; current = current.Parent) {
            if (current is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax) {
                return;
            }

            if (current is not MethodDeclarationSyntax method ||
                context.SemanticModel.GetDeclaredSymbol(method, context.CancellationToken) is not { ContainingType: { } owner } symbol) {
                continue;
            }

            var isAction = !symbol.IsStatic && controller is not null && SyntaxFacts.InheritsFrom(owner, controller) && symbol.DeclaredAccessibility == Accessibility.Public;
            var isHandler = !symbol.IsStatic && page is not null && SyntaxFacts.InheritsFrom(owner, page) && symbol.DeclaredAccessibility == Accessibility.Public && IsPageHandler(symbol.Name);
            if (isAction || isHandler) {
                context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2004, invocation.GetLocation(), symbol.Name));
            }

            return;
        }
    }

    private static bool IsPageHandler(string name) =>
        name.StartsWith("OnGet", StringComparison.Ordinal) || name.StartsWith("OnPost", StringComparison.Ordinal) ||
        name.StartsWith("OnPut", StringComparison.Ordinal) || name.StartsWith("OnDelete", StringComparison.Ordinal) ||
        name.StartsWith("OnPatch", StringComparison.Ordinal);
}
