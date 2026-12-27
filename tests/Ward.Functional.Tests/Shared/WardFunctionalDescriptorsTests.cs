using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Ward;

namespace Ward.Functional.Tests.Shared;

[TestClass]
public sealed class WardFunctionalDescriptorsTests
{
    private static readonly string[] UnionRules = ["WD7001", "WD7002", "WD7003", "WD7004", "WD7005"];

    private static readonly string[] FunctionalRules =
    [
        "WD8101", "WD8102", "WD8103", "WD8104", "WD8105", "WD8106", "WD8107",
        "WD8201", "WD8202", "WD8203",
        "WD8301", "WD8302", "WD8303", "WD8304",
        "WD8401", "WD8405",
        "WD8601", "WD8701",
        "WD8801", "WD8802", "WD8803",
        "WD8901"
    ];

    [TestMethod]
    public void EveryUnionAndFunctionalRule_HasExpectedCategoryAndSeverity()
    {
        var descriptors = typeof(WardAnalyzer).Assembly.GetTypes()
            .Where(static type => !type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type))
            .SelectMany(static type => ((DiagnosticAnalyzer)Activator.CreateInstance(type)!).SupportedDiagnostics)
            .ToDictionary(static d => d.Id, StringComparer.Ordinal);

        foreach (var id in UnionRules)
        {
            Assert.IsTrue(descriptors.TryGetValue(id, out var descriptor), $"Missing {id}");
            Assert.IsNotNull(descriptor, id);
            Assert.AreEqual("Unions", descriptor.Category, id);
            Assert.AreEqual(DiagnosticSeverity.Warning, descriptor.DefaultSeverity, id);
            Assert.IsTrue(descriptor.IsEnabledByDefault, id);
        }

        foreach (var id in FunctionalRules)
        {
            Assert.IsTrue(descriptors.TryGetValue(id, out var descriptor), $"Missing {id}");
            Assert.IsNotNull(descriptor, id);
            Assert.AreEqual("Functional", descriptor.Category, id);
            Assert.AreEqual(DiagnosticSeverity.Error, descriptor.DefaultSeverity, id);
            Assert.IsTrue(descriptor.IsEnabledByDefault, id);
            if (id == "WD8901")
                Assert.Contains(WellKnownDiagnosticTags.NotConfigurable, descriptor.CustomTags, id);
            else
                Assert.DoesNotContain(WellKnownDiagnosticTags.NotConfigurable, descriptor.CustomTags, id);
        }
    }
}
