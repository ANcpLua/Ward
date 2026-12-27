using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd7005Tests(TestContext testContext)
{
    private const string Shapes = """

                                  public interface IRound;
                                  public closed record Shape;
                                  public sealed record Circle(int Radius) : Shape, IRound;
                                  public sealed record Square(int Side) : Shape;

                                  public union Choice(string, int);
                                  """;

    [TestMethod]
    public Task WD7005_IsWithTypeDeclarationOrRecursivePattern_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static bool IsCircle(Shape shape) => shape is {|WD7005:Circle|};
                               public static bool Positive(Shape shape) =>
                                   shape is {|WD7005:Circle circle|} && circle.Radius > 0;
                               public static bool PositiveRadius(Shape shape) =>
                                   shape is {|WD7005:Circle { Radius: > 0 }|};
                               public static bool Either(Shape shape) => shape is {|WD7005:Circle or Square|};
                               public static bool Negative(Shape shape) => shape is {|WD7005:not Square|};
                               public static bool Nested(Shape shape) => shape is {|WD7005:Circle { Radius: int radius }|} && radius > 0;
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7005_IsNativeUnionAndNullableUnionReportsOnlyPattern_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static bool IsText(Choice value) => value is {|WD7005:string|};
                               public static bool HasText(Choice? value) => value is {|WD7005:string text|} && text.Length > 0;
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7005_AsBehindCastOrThroughClosedConstraint_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Area
                           {
                               public static Circle? Round(Shape shape) => shape as {|WD7005:Circle|};
                               public static IRound? Boxed(Shape shape) => ((object)shape) as {|WD7005:IRound|};
                               public static Circle? Constrained<T>(T shape) where T : Shape
                                   => shape as {|WD7005:Circle|};
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7005_TypeTestsOnWhatTheValuePropertyHolds_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Area
                           {
                               public static bool IsText(Choice choice) => choice.Value is {|WD7005:string|};
                               public static string? Text(Choice choice) => choice.Value as {|WD7005:string|};
                               public static bool Nullable(Choice? choice) => choice?.Value is {|WD7005:string|};
                               public static bool Boxed(Choice choice) =>
                                   ((System.Runtime.CompilerServices.IUnion)choice).Value is {|WD7005:string|};
                               public static bool BoxedNullable(Choice? choice) =>
                                   ((System.Runtime.CompilerServices.IUnion?)choice)?.Value is {|WD7005:string|};
                               public static bool Chained(Order? order) => order?.Choice?.Value is {|WD7005:string|};
                           }

                           public sealed record Order(Choice? Choice);
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7005_ValuePropertyWithoutCaseTestOrOutsideAUnion_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           public sealed record Box(object? Value);

                           public static class Area
                           {
                               public static bool Empty(Choice choice) => choice.Value is null;
                               public static bool Present(Choice choice) => choice.Value is not null;
                               public static bool Held(Box box) => box.Value is string;
                               public static bool Object(Choice choice) => choice.Value is object;
                               public static bool ObjectDecl(Choice choice) => choice.Value is object o && o.GetHashCode() != 0;
                               public static bool Copied(Choice choice)
                               {
                                   var held = choice.Value;
                                   return held is string;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7005_UnionReadingValueOfItsOwnType_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           [System.Runtime.CompilerServices.Union]
                           public sealed class Text : System.Runtime.CompilerServices.IUnion
                           {
                               public Text(string value) => Value = value;
                               public object? Value { get; }
                               public bool IsText() => Value is string;
                               public bool Same(Text other) => other.Value is string;
                           }
                           """);
    }

    [TestMethod]
    public Task WD7005_NullVarUntypedPatternAndSwitchCases_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Area
                           {
                               public static bool Missing(Shape? shape) => shape is null;
                               public static bool Present(Shape? shape) => shape is not null;
                               public static bool PresentPattern(Shape? shape) => shape is { };
                               public static bool Bind(Shape? shape) => shape is var current && current is not null;
                               public static int Switch(Shape shape) => shape switch { Circle => 1, Square => 2 };
                               public static bool Ordinary(object value) => value is Circle;
                               public static Circle? TryCircle(object value) => value as Circle;
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7005_TypeTestsOnReferencedUnions_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7005", """
            #nullable enable
            using Domain;

            public static class Checks
            {
                public static bool IsCat(Pet pet) => pet is {|WD7005:Cat|};
                public static Circle? AsCircle(Shape shape) => shape as {|WD7005:Circle|};
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD7005_NullTestsOnReferencedUnions_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7005", """
            #nullable enable
            using Domain;

            public static class Checks
            {
                public static bool Empty(Pet pet) => pet is null;
                public static bool Missing(Shape? shape) => shape is null;
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7005_IncompleteGenericClosedHierarchy_NoReport(bool fromReference)
    {
        return VerifyGenericClosedHierarchiesAsync("""
            #nullable enable
            using Domain;

            public static class Checks
            {
                public static bool IsMarked<T>(Root<T> value) => value is Marked<T>;
                public static IMarked? AsMarked<T, TValue>(TValue value) where TValue : Root<T>
                    => (object)value as IMarked;
            }
            """, fromReference);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7005_CompleteGenericClosedHierarchies_Reports(bool fromReference)
    {
        return VerifyGenericClosedHierarchiesAsync("""
            #nullable enable
            using System.Collections.Generic;
            using Domain;

            public static class Checks
            {
                public static bool IsMarked(Root<int> value) => value is {|WD7005:Marked<int>|};
                public static bool IsExtra(Root<List<int>> value) => value is {|WD7005:Extra<int>|};
                public static Ok<T>? AsOk<T, TValue>(TValue value) where TValue : Result<T>
                    => (object)value as {|WD7005:Ok<T>|};
            }
            """, fromReference);
    }

    [TestMethod]
    public Task WD7005_GeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           public static class ShapeChecks
                           {
                               public static bool IsRound(Shape shape) => shape is Circle;
                           }
                           """ + Shapes);
    }

    // Link<T> has a subtype that only exists at Link<List<T>>, so the compiler cannot list the subtypes of the
    // constraint. WD8601 covers the test in core.
    [TestMethod]
    public Task WD7005_TypeParameterConstrainedToIncompleteClosedUnionClass_NoReport()
    {
        return VerifyAsync("""
            #nullable enable
            using Chains;

            public static class Format
            {
                public static bool IsEnd<T, V>(V value) where V : Link<T> => value is End<T>;
            }

            namespace Chains
            {
                using System.Collections.Generic;
                using System.Runtime.CompilerServices;

                [Union]
                public closed class Link<T> : IUnion
                {
                    public Link(int number) => Value = number;
                    public Link(string text) => Value = text;
                    public object? Value { get; }
                }

                public sealed class End<T>() : Link<T>(0);
                public sealed class Extra<T>() : Link<List<T>>(0);
            }
            """);
    }

    [TestMethod]
    public Task WD7005_PropertySubpatternNamingMemberTypeOnUnion_NoReport()
    {
        return VerifyAsync("""
            #nullable enable
            public closed record Event(object Payload);
            public sealed record Created(object Payload) : Event(Payload);
            public sealed record Deleted(object Payload) : Event(Payload);

            public static class Checks
            {
                public static bool HasText(Event e) => e is { Payload: string text } && text.Length > 0;
                public static bool HasStringType(Event e) => e is { Payload: string };
            }
            """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7005", source, testContext.CancellationToken);
    }

    private Task VerifyGenericClosedHierarchiesAsync(string source, bool fromReference)
    {
        return fromReference
            ? WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync(
                "WD7005", source, ReferencedAssemblySources.GenericClosedHierarchies, testContext.CancellationToken)
            : VerifyAsync(source + "\n" + ReferencedAssemblySources.GenericClosedHierarchies);
    }
}
