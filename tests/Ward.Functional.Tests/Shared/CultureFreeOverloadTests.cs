using System.Collections.Generic;
using System.Linq;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Shared;

/// <summary>
///     WD8106 skips the members of the culture-free types (docs/rules/WD8106.md), so a member of such a
///     type that has an overload with a culture or format provider is checked by nothing unless the member table has a
///     row for it. This test lists every such member of the pinned reference pack: each one needs a row or a reason
///     below, so a member that a new SDK adds shows up here.
/// </summary>
[TestClass]
public sealed class CultureFreeOverloadTests
{
    private static readonly string[] CultureFreeTypes =
    [
        "System.Char", "System.Boolean", "System.Enum", "System.Guid", "System.Version", "System.Uri",
        "System.Text.Rune",
    ];

    // The provider overload exists for an interface and ignores the provider: on 2026-12-03 with SDK 11.0.100 each
    // gave the same result under the invariant, tr-TR, ar-SA, de-DE, fa-IR and th-TH cultures.
    private static readonly Dictionary<string, string> ProviderIgnored = new()
    {
        ["M:System.Char.ToString"] = "char.ToString(IFormatProvider) returns the character itself",
        ["M:System.Boolean.ToString"] = "bool.ToString(IFormatProvider) returns \"True\" or \"False\"",
        ["M:System.Enum.ToString"] = "Enum.ToString(IFormatProvider) is obsolete and formats as ToString()",
        ["M:System.Enum.ToString(System.String)"] =
            "Enum.ToString(string, IFormatProvider) formats as ToString(string)",
        ["M:System.Guid.ToString(System.String)"] =
            "Guid.ToString(string, IFormatProvider) formats as ToString(string)",
        ["M:System.Version.ToString"] = "Version formats digits and dots only",
        ["M:System.Guid.TryParse(System.String,System.Guid@)"] =
            "Guid.TryParse(string, IFormatProvider, out Guid) parses as without one",
        ["M:System.Guid.TryParse(System.ReadOnlySpan{System.Char},System.Guid@)"] =
            "the span form ignores the provider as well",
        ["M:System.Guid.TryParse(System.ReadOnlySpan{System.Byte},System.Guid@)"] =
            "the UTF-8 form ignores the provider as well",
    };

    [TestMethod]
    public void EveryCultureFreeMemberWithACultureOverload_HasARowOrAReason()
    {
        var compilation = TestCompilation.Create("");
        var missing = new List<string>();
        foreach (var name in CultureFreeTypes)
        {
            var type = compilation.GetTypeByMetadataName(name);
            Assert.IsNotNull(type, name);
            var methods = type.GetMembers().OfType<IMethodSymbol>()
                .Where(static method => method.DeclaredAccessibility == Accessibility.Public
                                        && method.MethodKind == MethodKind.Ordinary)
                .ToList();
            foreach (var method in methods.Where(static method => !method.Parameters.Any(IsCulture)))
            {
                var hasCultureOverload = methods.Any(other => other.Name == method.Name
                                                              && other.Parameters.Length == method.Parameters.Length + 1
                                                              && other.Parameters.Count(IsCulture) == 1
                                                              && other.Parameters.Where(static p => !IsCulture(p))
                                                                  .Select(static p => p.Type)
                                                                  .SequenceEqual(
                                                                      method.Parameters.Select(static p => p.Type),
                                                                      SymbolEqualityComparer.Default));
                var id = method.GetDocumentationCommentId()!;
                if (hasCultureOverload && MemberTable.Find(method) is null && !ProviderIgnored.ContainsKey(id))
                    missing.Add(id);
            }
        }

        Assert.IsEmpty(missing, "Members without a row or a reason:\n" + string.Join("\n", missing));
    }

    private static bool IsCulture(IParameterSymbol parameter)
    {
        return parameter.Type.ToDisplayString() is "System.IFormatProvider" or "System.Globalization.CultureInfo"
            or "System.IFormatProvider?" or "System.Globalization.CultureInfo?";
    }
}
