using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Ward.Tests;

/// <summary>Writes a finding's fix into the code as its message says it, so that the compiler can judge the advice.</summary>
internal static partial class Fixes {
    /// <summary>The code with one finding fixed, or null where the message asks for more than an edit in place.</summary>
    public static string? Apply(string source, Diagnostic finding) {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var token = root.FindToken(finding.Location.SourceSpan.Start);
        var message = finding.GetMessage(CultureInfo.InvariantCulture);
        return finding.Id switch {
            "WD2001" when token.Parent is MethodDeclarationSyntax method => Compiler.Edit(source, [new TextChange(method.ReturnType.Span, "System.Threading.Tasks.Task")]),
            "WD2002" when !message.Contains("does not compile") && !message.Contains(" catch ") && !message.Contains("not its index") => Await(source, token, message),
            "WD2003" => Compiler.Edit(source, [new TextChange(new TextSpan(token.SpanStart, 0), "await ")]),
            _ => null,
        };
    }

    private static string? Await(string source, SyntaxToken token, string message) {
        if (Written().Match(message) is not { Success: true } written || written.Value.Contains('…') || written.Value.Contains('<')) {
            return null; // Cut to fit the line.
        }

        var replacement = written.Groups[1].Value;
        var whole = token.Parent!.FirstAncestorOrSelf<SyntaxNode>(static node => node is InvocationExpressionSyntax || node is MemberAccessExpressionSyntax { Name.Identifier.Text: "Result" })!;
        List<TextChange> changes = [new(whole.Span, whole.Parent is ExpressionStatementSyntax or ArrowExpressionClauseSyntax or LambdaExpressionSyntax ? replacement : $"({replacement})")];
        if (message.Contains("make the lambda async")) {
            var lambda = whole.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>()!;
            var staticModifier = lambda.Modifiers.FirstOrDefault(static modifier => modifier.IsKind(SyntaxKind.StaticKeyword));
            var (insertAt, inserted) = staticModifier.IsKind(SyntaxKind.StaticKeyword)
                ? (staticModifier.Span.End, " async")
                : lambda is LambdaExpressionSyntax { AttributeLists.Count: > 0 } attributed
                    ? (attributed.AttributeLists[^1].Span.End, " async")
                    : (lambda.SpanStart, "async ");
            changes.Insert(0, new TextChange(new TextSpan(insertAt, 0), inserted));
        }

        return Compiler.Edit(source, changes);
    }

    [GeneratedRegex("; write '(await .*?)'(?: and make|, which| \\(ward)")]
    private static partial Regex Written();
}
