using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>Compiles C# against the .NET runtime the tests run on and runs every analyzer Ward.Analyzers ships.</summary>
internal static class Compiler {
    private static readonly string s_runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;

    private static readonly ImmutableArray<MetadataReference> s_runtime = [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(static path => string.Equals(Path.GetDirectoryName(path), s_runtimeDirectory, StringComparison.Ordinal))
            .Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path)),
    ];

    /// <summary>Every [DiagnosticAnalyzer] type in Ward.Analyzers, as the compiler loads them from the package.</summary>
    public static ImmutableArray<DiagnosticAnalyzer> Analyzers { get; } = [
        .. typeof(WardAnalyzer).Assembly.GetTypes()
            .Where(static type => !type.IsAbstract && type.IsDefined(typeof(DiagnosticAnalyzerAttribute), inherit: false))
            .OrderBy(static type => type.Name, StringComparer.Ordinal)
            .Select(static type => (DiagnosticAnalyzer)Activator.CreateInstance(type)!),
    ];

    public static CSharpCompilation Compile(string source, params MetadataReference[] references) => Compile("Test", source, LanguageVersion.Default, references);

    public static CSharpCompilation Compile(string assemblyName, string source, params MetadataReference[] references) =>
        Compile(assemblyName, source, LanguageVersion.Default, references);

    public static CSharpCompilation Compile(string assemblyName, string source, LanguageVersion languageVersion, params MetadataReference[] references) =>
        CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(languageVersion), path: $"{assemblyName}.cs")],
            [.. s_runtime, .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));

    public static IReadOnlyList<Diagnostic> Errors(Compilation compilation) =>
        [.. compilation.GetDiagnostics().Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

    /// <summary>A library built from source, as a package would ship it.</summary>
    public static MetadataReference Library(string assemblyName, string source) {
        var compilation = Compile(assemblyName, source);
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.IsTrue(emitted.Success, string.Join('\n', emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    /// <summary>The compiled code, ready to run: what it answers is the truth a rule is held to.</summary>
    public static Assembly Load(Compilation compilation) {
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        Assert.IsTrue(emitted.Success, string.Join('\n', emitted.Diagnostics));
        image.Position = 0;
        return new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(image);
    }

    /// <summary>What a static method answers, or the name of the exception it throws.</summary>
    public static string Answer(MethodInfo method, params object?[] arguments) {
        try {
            return method.Invoke(null, arguments)?.ToString() ?? "null";
        } catch (TargetInvocationException failure) when (failure.InnerException is not null) {
            return failure.InnerException.GetType().Name;
        }
    }

    /// <summary>The Ward findings in source that compiles; a case whose source does not compile proves nothing.</summary>
    public static Task<IReadOnlyList<Diagnostic>> FindingsAsync(string source, CancellationToken cancellationToken, params MetadataReference[] references) =>
        FindingsAsync(source, LanguageVersion.Default, cancellationToken, references);

    public static Task<IReadOnlyList<Diagnostic>> FindingsAsync(string source, LanguageVersion languageVersion, CancellationToken cancellationToken, params MetadataReference[] references) =>
        FindingsAsync(Compile("Test", source, languageVersion, references), cancellationToken);

    public static async Task<IReadOnlyList<Diagnostic>> FindingsAsync(Compilation compilation, CancellationToken cancellationToken) {
        var errors = Errors(compilation);
        Assert.IsEmpty(errors, $"The case does not compile:\n{string.Join('\n', errors)}");
        var diagnostics = await compilation.WithAnalyzers(Analyzers).GetAnalyzerDiagnosticsAsync(cancellationToken);
        var crashes = diagnostics.Where(static diagnostic => diagnostic.Id == "AD0001").ToList();
        Assert.IsEmpty(crashes, $"An analyzer threw:\n{string.Join('\n', crashes)}");
        return [.. diagnostics.Where(static diagnostic => diagnostic.Id != "WD0000").OrderBy(static diagnostic => diagnostic.Location.SourceSpan.Start)];
    }

    public static IReadOnlyList<Diagnostic> Only(this IReadOnlyList<Diagnostic> findings, string id) =>
        [.. findings.Where(diagnostic => diagnostic.Id == id)];

    /// <summary>Applies an edit at each finding, last first, as an agent following the fix would.</summary>
    public static string Edit(string source, IEnumerable<TextChange> changes) => SourceText.From(source).WithChanges(changes).ToString();

    /// <summary>The method a finding on a method name points at; null for a finding elsewhere (a lambda's `async`).</summary>
    public static MethodDeclarationSyntax? MethodAt(string source, Diagnostic finding) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().FindToken(finding.Location.SourceSpan.Start).Parent as MethodDeclarationSyntax;
}
