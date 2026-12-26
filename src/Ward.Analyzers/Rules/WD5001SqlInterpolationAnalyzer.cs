namespace Ward.Rules;

/// <summary>Shared registration for the two SQL CommandText interpolation rules (WD5001, WD5002).</summary>
public abstract class SqlInterpolationAnalyzer : WardAnalyzer {
    private readonly SqlPosition _position;
    private readonly DiagnosticDescriptor _descriptor;

    internal SqlInterpolationAnalyzer(SqlPosition position, DiagnosticDescriptor descriptor) {
        _position = position;
        _descriptor = descriptor;
    }

    public sealed override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [_descriptor];

    protected sealed override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(start => {
            if (SqlHoles.CreateSymbols(start.Compilation) is not { } symbols) {
                return;
            }

            start.RegisterSyntaxNodeAction(
                ctx => {
                    if (SqlHoles.FindFirst((AssignmentExpressionSyntax)ctx.Node, ctx.SemanticModel, symbols, _position, ctx.CancellationToken) is var (hole, expression)) {
                        ctx.ReportDiagnostic(Diagnostic.Create(_descriptor, hole.GetLocation(), SyntaxFacts.Quote(expression)));
                    }
                },
                SyntaxKind.SimpleAssignmentExpression,
                SyntaxKind.AddAssignmentExpression,
                SyntaxKind.CoalesceAssignmentExpression);
        });
}

/// <summary>A string hole in value position of an interpolated CommandText, where a parameter goes. Migrated
/// from AL1306. Holes outside value position are WD5002's (<see cref="SqlHoles"/>).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD5001SqlInterpolationAnalyzer() : SqlInterpolationAnalyzer(SqlPosition.Value, Descriptors.WD5001);
