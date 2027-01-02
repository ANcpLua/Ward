using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd7002Tests(TestContext testContext)
{
    private const string Shapes = """

                                  public interface IStraight;
                                  public closed record Shape;
                                  public sealed record Circle(int Radius) : Shape;
                                  public closed record Polygon : Shape;
                                  public sealed record Square(int Side) : Polygon, IStraight;
                                  public sealed record Triangle(int Side) : Polygon, IStraight;
                                  """;

    [TestMethod]
    public Task WD7002_SwitchOverWhatTheValuePropertyHolds_ReportsOnlyTheMissingCase()
    {
        return VerifyAsync("""
                           #nullable enable
                           public union Held(string, int);

                           public static class Area
                           {
                               public static int All(Held held)
                               {
                                   switch (held.Value)
                                   {
                                       case string: return 1;
                                       case int: return 2;
                                   }

                                   return 0;
                               }

                               public static int One(Held held)
                               {
                                   {|WD7002:switch|} (held.Value)
                                   {
                                       case string: return 1;
                                   }

                                   return 0;
                               }

                               public static int BoxedAll(Held held)
                               {
                                   switch (((System.Runtime.CompilerServices.IUnion)held).Value)
                                   {
                                       case string: return 1;
                                       case int: return 2;
                                   }

                                   return 0;
                               }

                               public static int BoxedOne(Held held)
                               {
                                   {|WD7002:switch|} (((System.Runtime.CompilerServices.IUnion)held).Value)
                                   {
                                       case string: return 1;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_UnionReadingValueOfItsOwnType_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           [System.Runtime.CompilerServices.Union]
                           public sealed class Text : System.Runtime.CompilerServices.IUnion
                           {
                               public Text(string value) => Value = value;
                               public Text(int value) => Value = value;
                               public object? Value { get; }
                               public int Kind()
                               {
                                   switch (Value)
                                   {
                                       case string: return 1;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_SwitchStatementOverClosedConstraintMissingCase_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Size<T>(T shape) where T : Shape
                               {
                                   {|WD7002:switch|} (shape)
                                   {
                                       case Circle: return 1;
                                       case Square: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    [DataRow("Circle")]
    [DataRow("{ } and Circle")]
    public Task WD7002_CompleteSwitchStatementOverClosedConstraint_NoReport(string label)
    {
        return VerifyAsync($$"""
                             public static class Area
                             {
                                 public static int Size<T>(T shape) where T : Shape
                                 {
                                     switch (shape)
                                     {
                                         case {{label}}: return 1;
                                         case Square: return 2;
                                         case Triangle: return 3;
                                     }

                                     return 0;
                                 }
                             }
                             """ + Shapes);
    }

    [TestMethod]
    [DataRow("Wide, Narrow")]
    [DataRow("Narrow, Wide")]
    public Task WD7002_CompleteSwitchOverMostDerivedConstraint_NoReport(string constraints)
    {
        return VerifyAsync($$"""
                             public static class Area
                             {
                                 public static int Size<T, Wide, Narrow>(T shape)
                                     where T : {{constraints}} where Wide : Shape where Narrow : Polygon
                                 {
                                     switch (shape)
                                     {
                                         case Square: return 1;
                                         case Triangle: return 2;
                                     }
                                     return 0;
                                 }
                             }
                             """ + Shapes);
    }

    [TestMethod]
    [DataRow("Wide, Narrow")]
    [DataRow("Narrow, Wide")]
    public Task WD7002_SwitchOverMostDerivedConstraintMissingLeaf_Reports(string constraints)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7002", $$"""
            public static class Area
            {
                public static int Size<T, Wide, Narrow>(T shape)
                    where T : {{constraints}} where Wide : Shape where Narrow : Polygon
                {
                    {|#0:switch|} (shape)
                    {
                        case Square: return 1;
                    }
                    return 0;
                }
            }
            """ + Shapes, testContext.CancellationToken,
            new DiagnosticResult("WD7002", DiagnosticSeverity.Warning).WithLocation(0).WithArguments("Polygon", "Triangle", ""));
    }

    [TestMethod]
    [DataRow("Open<T>")]
    [DataRow("Inner<T>")]
    public Task WD7002_MostDerivedConstraintWithNoCompleteCaseList_NoReport(string bound)
    {
        return VerifyAsync($$"""
            public closed class Root<T>;
            public class Open<T> : Root<T>;
            public closed class Inner<T> : Root<T>;
            public sealed class Known<T> : Inner<T>;
            public sealed class Extra<T> : Inner<System.Collections.Generic.List<T>>;

            public static class Area
            {
                public static int Size<T, Value, Wide, Narrow>(Value shape)
                    where Value : Wide, Narrow where Wide : Root<T> where Narrow : {{bound}}
                {
                    switch (shape)
                    {
                        case null: return 0;
                    }
                    return 1;
                }
            }
            """);
    }

    [TestMethod]
    public Task WD7002_MostDerivedInheritedConstraintIsASealedCase_NoReport()
    {
        return VerifyAsync("""
            public abstract class Area<Key> where Key : Shape
            {
                public abstract int Size<T, Wide>(T shape) where T : Wide, Key where Wide : Shape;
            }

            public sealed class CircleArea : Area<Circle>
            {
                public override int Size<T, Wide>(T shape)
                {
                    switch (shape)
                    {
                        case null: return 0;
                    }
                    return 1;
                }
            }
            """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_SwitchStatementMissingCase_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Size(Shape shape)
                               {
                                   {|WD7002:switch|} (shape)
                                   {
                                       case Circle circle: return circle.Radius;
                                       case Square square: return square.Side;
                                   }

                                   return 0;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    [DataRow("Circle when true")]
    [DataRow("Circle { Radius: > 0 }")]
    [DataRow("Circle(42)")]
    [DataRow("Circle when false")]
    [DataRow("Circle and not { Radius: 0 }")]
    [DataRow("Circle and not Circle(0)")]
    public Task WD7002_CaseOnlyCoveredByRestriction_Reports(string label)
    {
        return VerifyAsync($$"""
                             public static class Area
                             {
                                 public static int Size(Shape shape)
                                 {
                                     {|WD7002:switch|} (shape)
                                     {
                                         case {{label}}: return 1;
                                         case Polygon: return 2;
                                     }

                                     return 0;
                                 }
                             }
                             """ + Shapes);
    }

    [TestMethod]
    [DataRow("Circle")]
    [DataRow("Circle circle")]
    [DataRow("Circle(_)")]
    [DataRow("Circle(var radius)")]
    [DataRow("Circle { Radius: _ }")]
    [DataRow("Circle { Radius: var radius }")]
    [DataRow("Circle { }")]
    [DataRow("Circle(int radius)")]
    [DataRow("Circle { Radius: int radius }")]
    [DataRow("(Circle or Square) and not Square { Side: 0 }")]
    public Task WD7002_UnconditionalPatternsHandleEntireCase_NoReport(string label)
    {
        return VerifyAsync($$"""
                             public static class Area
                             {
                                 public static int Size(Shape shape)
                                 {
                                     switch (shape)
                                     {
                                         case {{label}}: return 1;
                                         case Polygon: return 2;
                                     }

                                     return 0;
                                 }
                             }
                             """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_LeafTypesOrInterfaceOfTheBranchHandleItsCases_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int ByLeaves(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Circle or Square: return 1;
                                       case Triangle: return 2;
                                   }

                                   return 0;
                               }

                               public static int ByInterface(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Circle: return 1;
                                       case IStraight: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    [DataRow("default")]
    [DataRow("case var unused")]
    [DataRow("case not Circle")]
    [DataRow("case { }")]
    [DataRow("case object")]
    public Task WD7002_CatchAllBelongsToWD7001_NoReport(string label)
    {
        return VerifyAsync($$"""
                             public static class Area
                             {
                                 public static int Size(Shape shape)
                                 {
                                     switch (shape)
                                     {
                                         case Circle: return 1;
                                         {{label}}: return 2;
                                     }

                                     return 0;
                                 }
                             }
                             """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_NativeUnionUnderBoxingAndNullableUnion_Reports()
    {
        return VerifyAsync("""
                           public union Choice(string, int);

                           public static class Format
                           {
                               public static int Tag(Choice value)
                               {
                                   {|WD7002:switch|} ((object)value)
                                   {
                                       case int: return 1;
                                   }

                                   return 0;
                               }

                               public static int Maybe(Choice? value)
                               {
                                   {|WD7002:switch|} (value)
                                   {
                                       case string: return 1;
                                       case null: return 0;
                                   }

                                   return -1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_UnionValueConstrainedToClosedClass_Reports()
    {
        return VerifyAsync("""
                           public static class Factory
                           {
                               public static int Tag<T>(T shape) where T : Shape
                               {
                                   {|WD7002:switch|} (shape)
                                   {
                                       case Circle: return 0;
                                   }

                                   return 1;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_NullIsHandledSeparatelyFromEveryCase_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           public union Choice(string, int);

                           public static class Format
                           {
                               public static int Tag(Choice? value)
                               {
                                   switch (value)
                                   {
                                       case string: return 1;
                                       case int: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_SwitchExpressionAndNonUnionSwitch_NoReport()
    {
        return VerifyAsync("""
                           public static class Format
                           {
                               public static int CoveredByCompiler(Shape shape) => shape switch { Circle => 1 };

                               public static int Ordinary(object value)
                               {
                                   switch (value)
                                   {
                                       case string: return 1;
                                   }

                                   return 0;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_GeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           public static class Area
                           {
                               public static int Size(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Circle: return 1;
                                   }

                                   return 0;
                               }
                           }
                           """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_SwitchStatementsMissingReferencedCases_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7002", """
            using Domain;

            public static class Format
            {
                public static int Tag(Pet pet)
                {
                    {|WD7002:switch|} (pet)
                    {
                        case Cat: return 1;
                        case null: return 0;
                    }
                    return -1;
                }

                public static int Sides(Shape shape)
                {
                    {|WD7002:switch|} (shape)
                    {
                        case Circle: return 0;
                        case Square: return 4;
                    }
                    return -1;
                }
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD7002_SwitchStatementsCoveringReferencedCases_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7002", """
            using Domain;

            public static class Format
            {
                public static int Tag(Pet pet)
                {
                    switch (pet)
                    {
                        case Cat: return 1;
                        case Dog: return 2;
                        case null: return 0;
                    }
                    return -1;
                }

                public static int Sides(Shape shape)
                {
                    switch (shape)
                    {
                        case Circle: return 0;
                        case Square: return 4;
                        case Triangle: return 3;
                    }
                    return -1;
                }
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7002_IncompleteGenericClosedHierarchy_NoReport(bool fromReference)
    {
        return VerifyGenericClosedHierarchiesAsync("""
            using Domain;

            public static class Format
            {
                public static int Tag<T>(Root<T> value, bool include)
                {
                    switch (value)
                    {
                        case Marked<T> when include: return 1;
                    }
                    return 0;
                }
            }
            """, fromReference);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7002_CompleteGenericClosedHierarchiesWithMissingCases_Reports(bool fromReference)
    {
        return VerifyGenericClosedHierarchiesAsync("""
            using System.Collections.Generic;
            using Domain;

            public static class Format
            {
                public static int Tag(Root<int> value, bool include)
                {
                    {|WD7002:switch|} (value)
                    {
                        case Marked<int> when include: return 1;
                    }
                    return 0;
                }

                public static int Tag(Root<List<int>> value)
                {
                    {|WD7002:switch|} (value)
                    {
                        case Marked<List<int>>: return 1;
                    }
                    return 0;
                }

                public static int Tag<T>(Result<T> value)
                {
                    {|WD7002:switch|} (value)
                    {
                        case Ok<T>: return 1;
                    }
                    return 0;
                }
            }
            """, fromReference);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7002_CompleteGenericClosedHierarchiesWithEveryCase_NoReport(bool fromReference)
    {
        return VerifyGenericClosedHierarchiesAsync("""
            using System.Collections.Generic;
            using Domain;

            public static class Format
            {
                public static int Tag(Root<int> value)
                {
                    switch (value)
                    {
                        case Marked<int>: return 1;
                    }
                    return 0;
                }

                public static int Tag(Root<List<int>> value)
                {
                    switch (value)
                    {
                        case Marked<List<int>>: return 1;
                        case Extra<int>: return 2;
                    }
                    return 0;
                }

                public static int Tag<T>(Result<T> value)
                {
                    switch (value)
                    {
                        case Ok<T>: return 1;
                        case Err<T>: return 2;
                    }
                    return 0;
                }
            }
            """, fromReference);
    }

    [TestMethod]
    public Task CompilerAcceptsCompleteSwitchExpressionOverClosedConstraint()
    {
        return WardFunctionalTestHost.VerifyCompilerAsync("""
                                                      public static class Area
                                                      {
                                                          public static int Size<T>(T shape) where T : Shape => shape switch
                                                          {
                                                              Circle => 1,
                                                              Square => 2,
                                                              Triangle => 3
                                                          };
                                                      }
                                                      """ + Shapes, testContext.CancellationToken);
    }

    [TestMethod]
    public Task CompilerWarnsWhenSwitchExpressionMissesCase()
    {
        return WardFunctionalTestHost.VerifyCompilerAsync("""
                                                      public static class Format
                                                      {
                                                          public static int Size(Shape shape) => shape {|#0:switch|} { Circle => 1 };
                                                      }
                                                      """ + Shapes, testContext.CancellationToken,
            DiagnosticResult.CompilerWarning("CS8509").WithLocation(0));
    }

    [TestMethod]
    public Task CompilerWarnsWhenSwitchExpressionMissesNull()
    {
        return WardFunctionalTestHost.VerifyCompilerAsync("""
                                                      #nullable enable
                                                      public static class Format
                                                      {
                                                          public static int Size(Shape? shape) => shape {|#0:switch|} { Circle => 1, Polygon => 2 };
                                                      }
                                                      """ + Shapes, testContext.CancellationToken,
            DiagnosticResult.CompilerWarning("CS8655").WithLocation(0));
    }

    // Link is a closed case of Root and a hand-written union. As a case it stands for its subtype End;
    // what it holds in Value is not a Root.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(5000, CooperativeCancellation = true)]
    public Task WD7002_ClosedCaseThatIsAlsoAUnion_Reports(bool fromReference)
    {
        const string library = """

            namespace Chains
            {
                using System.Runtime.CompilerServices;

                public closed class Root;

                [Union]
                public closed class Link : Root, IUnion
                {
                    public Link(Link next) => Value = next;
                    public Link(int value) => Value = value;
                    public object? Value { get; }
                }

                public sealed class End() : Link(0);
                public union Holder(Link, string);
            }
            """;
        const string source = """
            #nullable enable
            using Chains;

            public static class Format
            {
                public static int ByCase(Root value) { switch (value) { case Link: return 1; } return 0; }
                public static int ByLeaf(Root value) { switch (value) { case End: return 1; } return 0; }
                public static int Held(Holder value) { switch (value) { case Link: return 1; case string: return 2; } return 0; }
                public static int Missing(Root value) { {|WD7002:switch|} (value) { case null: return 1; } return 0; }
            }
            """;
        return fromReference
            ? WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7002", source, "#nullable enable" + library,
                testContext.CancellationToken)
            : VerifyAsync(source + library);
    }

    [TestMethod]
    public Task WD7002_CatchAllOnAPropertyOfACase_Reports()
    {
        return VerifyAsync("""
                           public closed record Payment;
                           public sealed record Card : Payment;
                           public sealed record Cash : Payment;

                           public closed record Order;
                           public sealed record Paid(Payment Payment) : Order;
                           public sealed record Open : Order;

                           public static class Format
                           {
                               public static int Tag(Order order)
                               {
                                   {|WD7002:switch|} (order)
                                   {
                                       case Paid { Payment: var payment }: return payment is null ? 0 : 1;
                                   }

                                   return 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_AndPatternWhoseSidesCoverTheCase_NoReport()
    {
        return VerifyAsync("""
                           public interface ILabel;
                           public closed record Figure;
                           public sealed record Point : Figure, ILabel;
                           public sealed record Curve : Figure;

                           public static class Format
                           {
                               public static int Tag(Figure figure)
                               {
                                   switch (figure)
                                   {
                                       case Point and ILabel: return 1;
                                       case Curve: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_UnionNamingAClosedClassAndItsSubtype_Reports()
    {
        return VerifyAsync("""
                           public closed record Figure;
                           public sealed record Point : Figure;
                           public union Drawn(Figure, Point);

                           public static class Format
                           {
                               public static int Named(Drawn drawn)
                               {
                                   switch (drawn)
                                   {
                                       case Point: return 1;
                                   }

                                   return 0;
                               }

                               public static int Missing(Drawn drawn)
                               {
                                   {|WD7002:switch|} (drawn)
                                   {
                                       case null: return 1;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    // A value of V is an End<int>: the subtype of the constraint, not what a Link<int> holds in Value.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7002_TypeParameterConstrainedToClosedUnionClass_Reports(bool fromReference)
    {
        const string library = """

            namespace Chains
            {
                using System.Collections.Generic;
                using System.Runtime.CompilerServices;

                public closed class Root<T>;

                [Union]
                public closed class Link<T> : Root<T>, IUnion
                {
                    public Link(int number) => Value = number;
                    public Link(string text) => Value = text;
                    public object? Value { get; }
                }

                public sealed class End<T>() : Link<T>(0);
                public sealed class Extra<T>() : Link<List<T>>(0);
            }
            """;
        const string source = """
            #nullable enable
            using Chains;

            public static class Format
            {
                public static int BySubtype<V>(V value) where V : Link<int>
                {
                    switch (value)
                    {
                        case End<int>: return 1;
                    }

                    return 0;
                }

                public static int ByContent<V>(V value) where V : Link<int>
                {
                    {|WD7002:switch|} (value)
                    {
                        case int: return 1;
                        case string: return 2;
                    }

                    return 0;
                }

                public static int Content(Link<int> value)
                {
                    switch (value)
                    {
                        case int: return 1;
                        case string: return 2;
                    }

                    return 0;
                }
            }
            """;
        return fromReference
            ? WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7002", source, "#nullable enable" + library,
                testContext.CancellationToken)
            : VerifyAsync(source + library);
    }

    // Behind the cast the labels test the Choice wrapper, so neither label is ever taken.
    [TestMethod]
    public Task WD7002_CastInFrontOfUnionThatHoldsItsCase_Reports()
    {
        return VerifyAsync("""
                           public union Choice(string, int);

                           public static class Format
                           {
                               public static int Tag(Choice choice)
                               {
                                   {|WD7002:switch|} ((object)choice)
                                   {
                                       case string: return 1;
                                       case int: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_CastInFrontOfClosedClassWithEveryCase_NoReport()
    {
        return VerifyAsync("""
                           public closed record Figure;
                           public sealed record Point : Figure;
                           public sealed record Curve : Figure;
                           public union Choice(string, int);

                           public static class Format
                           {
                               public static int Tag(Figure figure)
                               {
                                   switch ((object)figure)
                                   {
                                       case Point: return 1;
                                       case Curve: return 2;
                                   }

                                   return 0;
                               }

                               public static int Tag(Choice choice)
                               {
                                   switch (choice)
                                   {
                                       case string: return 1;
                                       case int: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    [DataRow("case var _ when flag")]
    [DataRow("case Shape when flag")]
    [DataRow("case var any when flag")]
    public Task WD7002_GuardedCatchAllDoesNotCoverMissingCases_Reports(string label)
    {
        return VerifyAsync($$"""
                             public static class Area
                             {
                                 public static int Size(Shape shape, bool flag)
                                 {
                                     {|WD7002:switch|} (shape)
                                     {
                                         case Circle: return 1;
                                         {{label}}: return 2;
                                     }

                                     return 0;
                                 }
                             }
                             """ + Shapes);
    }

    [TestMethod]
    public Task WD7002_LogicalPatternThatIsNoCatchAll_LeavesItsCasesToTheOtherLabels()
    {
        return VerifyAsync("""
                           #nullable enable
                           public sealed record Cat;
                           public sealed record Dog;
                           public union Pet(Cat, Dog);

                           public static class Area
                           {
                               public static int Empty(Pet? pet)
                               {
                                   {|WD7002:switch|} (pet)
                                   {
                                       case Cat: return 1;
                                       case not { }: return 0;
                                   }

                                   return -1;
                               }

                               public static int One(Pet pet)
                               {
                                   {|WD7002:switch|} (pet)
                                   {
                                       case not null and Cat: return 1;
                                   }

                                   return -1;
                               }

                               public static int Both(Pet pet)
                               {
                                   switch (pet)
                                   {
                                       case (Cat or Dog) and var known: return known.GetHashCode();
                                   }

                                   return -1;
                               }

                               public static int Each(Pet pet)
                               {
                                   switch (pet)
                                   {
                                       case { } and Cat: return 1;
                                       case not null and not Cat and Dog: return 2;
                                   }

                                   return -1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7002_NotThatLeavesOutAPartOfTheCase_Reports()
    {
        return VerifyAsync("""
                           public sealed record Cash(decimal Amount);
                           public record Card(string Number);
                           public sealed record GoldCard(string Number) : Card(Number);
                           public union Payment(Cash, Card);
                           public union Text(string, int);

                           public static class Shop
                           {
                               public static int Value(Payment payment)
                               {
                                   {|WD7002:switch|} (payment)
                                   {
                                       case Cash and not { Amount: 0 }: return 1;
                                       case Card: return 2;
                                   }

                                   return 0;
                               }

                               public static int Subtype(Payment payment)
                               {
                                   {|WD7002:switch|} (payment)
                                   {
                                       case Cash: return 1;
                                       case Card and not GoldCard: return 2;
                                   }

                                   return 0;
                               }

                               public static int Constant(Text text)
                               {
                                   {|WD7002:switch|} (text)
                                   {
                                       case string and not "": return 1;
                                       case int: return 2;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    [DataRow("Customer value", "value", "case not { IsVip: true }:")]
    [DataRow("Customer value", "(object)value", "case not Customer { IsVip: true }:")]
    [DataRow("Order value", "value", "case { Customer: not { IsVip: true } }:")]
    [DataRow("Order value", "(object)value", "case Order { Customer: not { IsVip: true } }:")]
    public Task WD7002_NegatedPartialPropertyPatternIsNoCatchAll_Reports(string parameter, string input, string label)
    {
        return VerifyAsync($$"""
                             public closed record Customer(bool IsVip);
                             public sealed record Person(bool IsVip) : Customer(IsVip);
                             public sealed record Company(bool IsVip) : Customer(IsVip);
                             public closed record Order(Customer Customer);
                             public sealed record OnlineOrder(Customer Customer) : Order(Customer);
                             public sealed record StoreOrder(Customer Customer) : Order(Customer);

                             public static class Pricing
                             {
                                 public static decimal Rate({{parameter}})
                                 {
                                     {|WD7002:switch|} ({{input}})
                                     {
                                         {{label}} return 0m;
                                     }

                                     return 0.1m;
                                 }
                             }
                             """);
    }

    [TestMethod]
    [DataRow("Customer value", "value", "case { Name: var name }:")]
    [DataRow("Customer value", "(object)value", "case Customer { Name: var name }:")]
    public Task WD7002_UnconditionalPropertyPatternIsCatchAll_NoReport(string parameter, string input, string label)
    {
        return VerifyAsync($$"""
                             public closed record Customer(string Name);
                             public sealed record Person(string Name) : Customer(Name);
                             public sealed record Company(string Name) : Customer(Name);

                             public static class Naming
                             {
                                 public static int Label({{parameter}})
                                 {
                                     switch ({{input}})
                                     {
                                         {{label}} return name.Length;
                                     }

                                     return 0;
                                 }
                             }
                             """);
    }

    [TestMethod]
    [DataRow("Pet value", "((IUnion)value)", "case IUnion:")]
    [DataRow("Pet value", "((IUnion)value)", "case { }:")]
    [DataRow("Pet value", "((object)value)", "case IUnion:")]
    [DataRow("Pet value", "((object)value)", "case System.ValueType:")]
    [DataRow("Text value", "((IUnion)value)", "case IUnion:")]
    [DataRow("Text value", "((IUnion)value)", "case { }:")]
    [DataRow("Two value", "((IUnion)value)", "case IUnion:")]
    [DataRow("Two value", "((object)value)", "case IUnion:")]
    public Task WD7002_UpcastUnionWrapperCatchAllBelongsToWD7001_NoReport(string parameter, string input, string label)
    {
        return VerifyAsync($$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public sealed record Cat;
                             public sealed record Dog;
                             public union Pet(Cat, Dog);
                             public union Two(IUnion, string);

                             [Union]
                             public sealed class Text : IUnion
                             {
                                 public Text(string s) => Value = s;
                                 public Text(int i) => Value = i;
                                 public object? Value { get; }
                             }

                             public static class Wrapper
                             {
                                 public static int Tag({{parameter}})
                                 {
                                     switch ({{input}})
                                     {
                                         {{label}} return 1;
                                     }

                                     return 0;
                                 }
                             }
                             """);
    }

    [TestMethod]
    [DataRow("Pet value", "((IUnion)value)", "case not IUnion:")]
    [DataRow("Pet value", "((IUnion)value)", "case not { }:")]
    [DataRow("Pet value", "((object)value)", "case not IUnion:")]
    [DataRow("Pet value", "((object)value)", "case not System.ValueType:")]
    [DataRow("Text value", "((IUnion)value)", "case not IUnion:")]
    [DataRow("Text value", "((IUnion)value)", "case not { }:")]
    [DataRow("Two value", "value", "case IUnion:")]
    [DataRow("Two value", "((IUnion)value)", "case not IUnion:")]
    public Task WD7002_ImpossibleNegationOnUpcastUnionWrapperIsNoCatchAll_Reports(string parameter, string input, string label)
    {
        return VerifyAsync($$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public sealed record Cat;
                             public sealed record Dog;
                             public union Pet(Cat, Dog);
                             public union Two(IUnion, string);

                             [Union]
                             public sealed class Text : IUnion
                             {
                                 public Text(string s) => Value = s;
                                 public Text(int i) => Value = i;
                                 public object? Value { get; }
                             }

                             public static class Wrapper
                             {
                                 public static int Tag({{parameter}})
                                 {
                                     {|WD7002:switch|} ({{input}})
                                     {
                                         {{label}} return 1;
                                     }

                                     return 0;
                                 }
                             }
                             """);
    }

    [TestMethod]
    [DataRow("Pet value", "((IUnion)value)", "case { Value: Cat }:", "case { Value: Dog }:")]
    [DataRow("Pet value", "((IUnion)value)", "case IUnion { Value: Cat }:", "case IUnion { Value: Dog }:")]
    [DataRow("Pet value", "((object)value)", "case Pet { Value: Cat }:", "case Pet { Value: Dog }:")]
    [DataRow("Pet value", "((object)value)", "case IUnion { Value: Cat }:", "case IUnion { Value: Dog }:")]
    [DataRow("Text value", "((IUnion)value)", "case { Value: string }:", "case { Value: int }:")]
    public Task WD7002_UpcastUnionWrapperReadingValueCoversAllCases_NoReport(
        string parameter, string input, string firstLabel, string secondLabel)
    {
        return VerifyAsync($$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public sealed record Cat(int Age);
                             public sealed record Dog(int Age);
                             public union Pet(Cat, Dog);

                             [Union]
                             public sealed class Text : IUnion
                             {
                                 public Text(string s) => Value = s;
                                 public Text(int i) => Value = i;
                                 public object? Value { get; }
                             }

                             public static class Wrapper
                             {
                                 public static int Tag({{parameter}})
                                 {
                                     switch ({{input}})
                                     {
                                         {{firstLabel}} return 1;
                                         {{secondLabel}} return 2;
                                     }

                                     return 0;
                                 }
                             }
                             """);
    }

    [TestMethod]
    [DataRow("((IUnion)value)", "case { Value: Cat }: return 1;", "Dog", "")]
    [DataRow("((object)value)", "case Pet { Value: Cat }: return 1;", "Dog", "")]
    [DataRow("((IUnion)value)", "case { Value: Cat { Age: 1 } }: return 1;", "Cat, Dog", "")]
    [DataRow("((object)value)", "case Cat: return 1; case Dog: return 2;", "Cat, Dog",
        "; switch on the union value itself, because behind the cast the labels test the union and not the case it holds")]
    [DataRow("((object)value)", "case Pet { Value: Cat }: return 1; case Dog: return 2;", "Dog",
        "; switch on the union value itself, because behind the cast the labels test the union and not the case it holds")]
    [DataRow("((object)value)", "case Cat { Age: 1 }: return 1;", "Cat, Dog",
        "; switch on the union value itself, because behind the cast the labels test the union and not the case it holds")]
    [DataRow("((object)value)", "case Animal: return 1;", "Cat, Dog",
        "; switch on the union value itself, because behind the cast the labels test the union and not the case it holds")]
    public Task WD7002_UpcastUnionWrapperReadingValueReportsOnlyUncoveredCases_Reports(
        string input, string cases, string expectedMissing, string expectedSuffix)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7002", $$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public abstract record Animal;
                             public sealed record Cat(int Age) : Animal;
                             public sealed record Dog(int Age) : Animal;
                             public union Pet(Cat, Dog);

                             public static class Wrapper
                             {
                                 public static int Tag(Pet value)
                                 {
                                     {|#0:switch|} ({{input}})
                                     {
                                         {{cases}}
                                     }

                                     return 0;
                                 }
                             }
                             """, testContext.CancellationToken,
            new DiagnosticResult("WD7002", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("Pet", expectedMissing, expectedSuffix));
    }

    /// <summary>The label reads the case out of the union, also where the union's own type is one of its cases.</summary>
    [TestMethod]
    [DataRow("Two", "case IUnion { Value: string }: return 1;", "IUnion")]
    [DataRow("Node", "case Node { Value: Leaf }: return 1;", "Node")]
    public Task WD7002_ValueReadBehindACast_NeedsNoWordAboutTheCast_Reports(string union, string label, string missing)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7002", $$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public sealed record Leaf;
                             public union Two(IUnion, string);
                             public union Node(Leaf, Node);

                             public static class Holder
                             {
                                 public static int Tag({{union}} value)
                                 {
                                     {|#0:switch|} ((object)value)
                                     {
                                         {{label}}
                                     }

                                     return 0;
                                 }
                             }
                             """, testContext.CancellationToken,
            new DiagnosticResult("WD7002", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments(union, missing, ""));
    }

    [TestMethod]
    [DataRow("case 1: return 1; case string: return 2;")]
    [DataRow("case > 0: return 1;")]
    public Task WD7002_ValueOfACaseBehindACast_SaysThatItAsksTheUnion_Reports(string cases)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7002", $$"""
                             public union Id(int, string);

                             public static class Ids
                             {
                                 public static int Tag(Id value)
                                 {
                                     {|#0:switch|} ((object)value)
                                     {
                                         {{cases}}
                                     }

                                     return 0;
                                 }
                             }
                             """, testContext.CancellationToken,
            new DiagnosticResult("WD7002", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("Id", "int, string",
                    "; switch on the union value itself, because behind the cast the labels test the union and not the case it holds"));
    }

    /// <summary>Without a cast <c>IUnion</c> is the case that <c>Two</c> holds, and its <c>Value</c> is that union's.</summary>
    [TestMethod]
    [DataRow("case IUnion { Value: IUnion }: return 1;")]
    [DataRow("case IUnion { Value: not null }: return 1;")]
    public Task WD7002_ValueOfAUnionHeldAsACase_CoversOnlyAPartOfIt_Reports(string label)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7002", $$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public union Two(IUnion, string);

                             public static class Holder
                             {
                                 public static int Tag(Two value)
                                 {
                                     {|#0:switch|} (value)
                                     {
                                         {{label}}
                                         case string: return 2;
                                     }

                                     return 0;
                                 }
                             }
                             """, testContext.CancellationToken,
            new DiagnosticResult("WD7002", DiagnosticSeverity.Warning)
                .WithLocation(0)
                .WithArguments("Two", "IUnion", ""));
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7002", source, testContext.CancellationToken);
    }

    private Task VerifyGenericClosedHierarchiesAsync(string source, bool fromReference)
    {
        return fromReference
            ? WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync(
                "WD7002", source, ReferencedAssemblySources.GenericClosedHierarchies, testContext.CancellationToken)
            : VerifyAsync(source + "\n" + ReferencedAssemblySources.GenericClosedHierarchies);
    }
}
