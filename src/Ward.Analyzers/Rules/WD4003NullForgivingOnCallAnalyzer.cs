namespace Ward.Rules;

/// <summary>`!` on the result of a lookup into input that may return null. New in Ward, from the first agent
/// feedback round on nami (2026-12-11): `f.GetString()!` on tool input.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD4003NullForgivingOnCallAnalyzer : WardAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD4003];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (!SyntaxFacts.IsTestAssembly(start.Compilation)) {
                start.RegisterSyntaxNodeAction(Analyze, SyntaxKind.SuppressNullableWarningExpression);
            }
        });

    private static void Analyze(SyntaxNodeAnalysisContext context) {
        var suppression = (PostfixUnaryExpressionSyntax)context.Node;
        var operand = suppression.Operand;
        while (operand is ParenthesizedExpressionSyntax parenthesized) {
            operand = parenthesized.Expression;
        }

        var isAwaited = operand is AwaitExpressionSyntax;
        var call = operand is AwaitExpressionSyntax awaited ? awaited.Expression : operand;
        if (call is not InvocationExpressionSyntax invocation ||
            context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method ||
            !s_lookups.Contains(method.Name) ||
            !ReturnsMaybeNull(method, isAwaited)) {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD4003, suppression.GetLocation(), Shorten(suppression.ToString()), method.Name));
    }

    // Lookups into input whose null means "missing". Any call returning `T?` reported 76 findings in four
    // repositories on 2026-12-11; 17 were Path.GetDirectoryName on a full path and 24 System.CommandLine's
    // GetValue on a required argument, where null cannot happen. JSON reads, environment variables and
    // *OrDefault lookups are where it does.
    private static readonly ImmutableHashSet<string> s_lookups = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "GetString", "GetEnvironmentVariable", "Deserialize", "DeserializeAsync", "ReadFromJsonAsync", "GetFromJsonAsync",
        "FirstOrDefault", "SingleOrDefault", "LastOrDefault", "ElementAtOrDefault", "Find", "GetValueOrDefault");

    // The declared return annotation: the semantic model reports the operand of `!` as not null.
    private static bool ReturnsMaybeNull(IMethodSymbol method, bool awaited) {
        if (!awaited) {
            return method.ReturnNullableAnnotation == NullableAnnotation.Annotated;
        }

        return method.ReturnType is INamedTypeSymbol { TypeArguments.Length: 1 } task &&
               task.TypeArgumentNullableAnnotations[0] == NullableAnnotation.Annotated;
    }

    private static string Shorten(string text) => text.Length <= 60 && text.IndexOf('\n') < 0 ? text : "...!";
}
