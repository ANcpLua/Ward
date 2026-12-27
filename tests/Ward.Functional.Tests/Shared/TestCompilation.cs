using System;
using System.IO;
using System.Linq;
using Basic.Reference.Assemblies;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Shared;

/// <summary>
///     Compiles test source together with <see cref="WardFunctionalTestHost.AnnotationsSource" /> against the
///     .NET 11 reference assemblies, with C# 15 syntax and nullable reference types enabled.
///     The test sources are the first syntax trees, named <c>Test0.cs</c>, <c>Test1.cs</c> and so on.
/// </summary>
internal static class TestCompilation
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp15);

    /// <summary>Compiles <paramref name="source" /> and fails the test if it does not compile.</summary>
    public static CSharpCompilation Create(string source, string assemblyName = "Tests",
        params MetadataReference[] references)
    {
        return Create([source], assemblyName, references);
    }

    /// <summary>
    ///     Compiles <paramref name="sources" />, each as its own file, into one assembly and fails the test
    ///     if they do not compile.
    /// </summary>
    public static CSharpCompilation Create(string[] sources, string assemblyName = "Tests",
        params MetadataReference[] references)
    {
        var compilation = Compile(sources, assemblyName, OutputKind.DynamicallyLinkedLibrary, references);
        AssertNoErrors(compilation);
        return compilation;
    }

    /// <summary>Compiles <paramref name="source" /> as a console program, so it can have top-level statements.</summary>
    public static CSharpCompilation CreateProgram(string source)
    {
        var compilation = Compile([source], "Program", OutputKind.ConsoleApplication, []);
        AssertNoErrors(compilation);
        return compilation;
    }

    /// <summary>Emits <paramref name="compilation" /> and references it as a metadata (DLL) reference.</summary>
    public static MetadataReference ToImageReference(CSharpCompilation compilation, bool metadataOnly = false)
    {
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream,
            options: new EmitOptions(metadataOnly: metadataOnly, includePrivateMembers: !metadataOnly));
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    /// <summary>The type with the metadata name <paramref name="metadataName" />, for example <c>N.Outer+Inner</c>.</summary>
    public static INamedTypeSymbol GetNamedType(this Compilation compilation, string metadataName)
    {
        var type = compilation.GetTypeByMetadataName(metadataName);
        Assert.IsNotNull(type, $"Type '{metadataName}' not found.");
        return type;
    }

    /// <summary>The declaration of the only method named <paramref name="methodName" /> in the test sources.</summary>
    public static MethodDeclarationSyntax GetMethodDeclaration(this Compilation compilation, string methodName)
    {
        return compilation.SyntaxTrees
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Single(method => method.Identifier.Text == methodName);
    }

    /// <summary>
    ///     Attaches <paramref name="analyzer" />. Roslyn marks the <c>WithAnalyzers</c> overload that takes a
    ///     cancellation token obsolete, so the caller passes its token to <c>GetAnalysisResultAsync</c> instead.
    /// </summary>
    public static CompilationWithAnalyzers WithAnalyzer(this Compilation compilation, DiagnosticAnalyzer analyzer)
    {
        return compilation.WithAnalyzers([analyzer]);
    }

    /// <summary>The operation of the only <c>switch</c> expression in the method named <paramref name="methodName" />.</summary>
    public static ISwitchExpressionOperation GetSwitchExpression(this Compilation compilation, string methodName)
    {
        var syntax = compilation.GetMethodDeclaration(methodName).DescendantNodes().OfType<SwitchExpressionSyntax>()
            .Single();
        var operation =
            compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax) as ISwitchExpressionOperation;
        Assert.IsNotNull(operation, $"No switch expression operation for '{syntax}'.");
        return operation;
    }

    private static CSharpCompilation Compile(string[] sources, string assemblyName, OutputKind outputKind,
        MetadataReference[] references)
    {
        return CSharpCompilation.Create(
            assemblyName,
            [
                .. sources.Select((source, index) =>
                    CSharpSyntaxTree.ParseText(source, ParseOptions, $"Test{index}.cs")),
                CSharpSyntaxTree.ParseText(WardFunctionalTestHost.AnnotationsSource, ParseOptions, "Ward.Annotations.cs")
            ],
            [.. Net110.References.All, .. references],
            new CSharpCompilationOptions(outputKind, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static void AssertNoErrors(CSharpCompilation compilation)
    {
        var errors = Errors(compilation);
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
    }

    private static Diagnostic[] Errors(CSharpCompilation compilation)
    {
        return compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
    }
}
