namespace Ward;

/// <summary>
/// WD0000, not a rule: when the build sets WardCheck=true (`ward check` does), one line per project
/// that says Ward ran and on how many files. A clean `ward check` otherwise reads the same as one where
/// no project referenced the package (second agent feedback round, 2026-12-11).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WardProbeAnalyzer : DiagnosticAnalyzer {
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD0000];

    public override void Initialize(AnalysisContext context) {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(static compilation => {
            if (compilation.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.WardCheck", out var value) &&
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)) {
                compilation.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.WD0000,
                    Location.None,
                    compilation.Compilation.AssemblyName ?? "?",
                    compilation.Compilation.SyntaxTrees.Count()));
            }
        });
    }
}
