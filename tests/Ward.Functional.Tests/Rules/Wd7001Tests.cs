using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd7001Tests(TestContext testContext)
{
    private const string Shape = """

                                 public abstract record Entity;

                                 public interface IShape { }

                                 public interface IRound { }

                                 public closed record Shape : Entity, IShape
                                 {
                                     public sealed record Circle(double Radius) : Shape, IRound;

                                     public sealed record Square(double Side) : Shape;
                                 }
                                 """;

    // Switch expressions: every catch-all form of the catalog row.

    [TestMethod]
    public Task WD7001_CatchAllOverWhatTheValuePropertyHolds_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public union Held(string, int);

                           public static class Area
                           {
                               public static int Size(Held held) => held.Value switch
                               {
                                   string text => text.Length,
                                   {|WD7001:_|} => 0
                               };

                               public static int Nullable(Held? held) => held?.Value switch
                               {
                                   string text => text.Length,
                                   {|WD7001:_|} => 0
                               };

                               public static int Boxed(Held held) => ((System.Runtime.CompilerServices.IUnion)held).Value switch
                               {
                                   string text => text.Length,
                                   {|WD7001:_|} => 0
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_UnionReadingValueOfItsOwnType_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           [System.Runtime.CompilerServices.Union]
                           public sealed class Text : System.Runtime.CompilerServices.IUnion
                           {
                               public Text(string value) => Value = value;
                               public object? Value { get; }
                               public int Length() => Value switch { string s => s.Length, _ => 0 };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_DiscardArm_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static double Of(Shape shape) => shape switch
                               {
                                   Shape.Circle c => c.Radius,
                                   {|WD7001:_|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_VarPatternArm_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:var other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_VarDiscardArm_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:var _|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_VarDeconstructionPatternOfUnion_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static double Of(Pair pair) => pair switch
                               {
                                   Pair.Two => 2,
                                   {|WD7001:var (left, right)|} => left + right
                               };
                           }

                           public closed record Pair
                           {
                               public void Deconstruct(out double left, out double right) => (left, right) = (1, 2);

                               public sealed record One : Pair;

                               public sealed record Two : Pair;
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_EmptyPropertyPatternArm_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:{ }|} => 0
                               };

                               public static int Named(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:{ } other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_NotNullArm_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:not null|} => 0,
                                   null => -1
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_TypePatternOfUnionItself_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_DeclarationPatternOfUnionItself_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape other|} => other.GetHashCode()
                               };

                               public static int Discarded(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape _|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_ObjectTypeAndDeclarationPattern_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:object|} => 0
                               };

                               public static int Named(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:object other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_BaseClassOfUnion_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Entity entity|} => entity.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_InterfaceImplementedByUnionCountsAsBaseType_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:IShape|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_UnionTypeWithEmptyPropertyPattern_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape { } other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CatchAllWithWhenClause_NoReport()
    {
        // A guarded catch-all leaves the compiler (CS8509) requiring an unguarded arm for new cases.
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape, bool strict) => shape switch
                               {
                                   Shape.Circle => 1,
                                   _ when strict => 0,
                                   Shape.Square => 2
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CatchAllOnOneSideOfTopLevelOr_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   {|WD7001:Shape.Circle or _|} => 1
                               };

                               public static int Typed(Shape shape) => shape switch
                               {
                                   Shape.Square => 2,
                                   {|WD7001:Shape.Circle or Shape|} => 1
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CatchAllBeforeTheNarrowingSideOfAnd_NoReport()
    {
        // `not null and Shape.Square` only matches Shape.Square and does not catch a newly added case.
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle and var circle => circle.GetHashCode(),
                                   not null and Shape.Square => 2
                               };

                               public static int Empty(Shape shape) => shape switch
                               {
                                   Shape.Square and { } => 3,
                                   Shape.Circle => 1
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CaseAndVarIsNotACatchAll_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static double Of(Shape shape) => shape switch
                               {
                                   Shape.Circle { Radius: > 0 } and var circle => circle.Radius,
                                   Shape.Circle => 0,
                                   Shape.Square and { Side: var side } => side
                               };
                           }
                           """ + Shape);
    }

    // Both sides of the "and" are catch-alls (an "or" counts as one when either side is), so the arm
    // still matches every value; Ward reports one diagnostic on the catching arm/label with fix advice.
    [TestMethod]
    public Task WD7001_AndOfTwoCatchAlls_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:not null and var rest|} => rest.GetHashCode(),
                                   null => -1
                               };

                               public static int Nested(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape other and ({ } and not null)|} => other.GetHashCode()
                               };

                               public static int Statement(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:(Shape.Square or _) and var rest|}:
                                           return rest.GetHashCode();
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CatchAllStillUsesTheInputTypeAtThatPosition_Reports()
    {
        // Only arms whose combined pattern can match a newly added case are catch-alls.
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   (Shape.Circle or Shape.Square) and var known => known.GetHashCode()
                               };

                               public static double Named(Shape shape) => shape switch
                               {
                                   Shape.Circle and { } circle => circle.Radius,
                                   Shape.Square and not null => 0
                               };

                               public static int Rest(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:{ } rest and not Shape.Circle|} => rest.GetHashCode()
                               };

                               public static int Grouped(Shape shape) => shape switch
                               {
                                   (Shape.Circle or _) and Shape.Square => 2,
                                   Shape.Circle => 1
                               };

                               public static string Statement(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case not null and Shape.Square and var square:
                                           return square.ToString();
                                       case (Shape.Circle or Shape.Square) and var known:
                                           return known.ToString();
                                       case null:
                                           return "none";
                                   }

                                   return "";
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_ParenthesizedCatchAllReportsInnerPattern_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   ({|WD7001:_|}) => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_InsideCoreNestedTypeAndAssemblyCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           [Ward.FunctionalCore]
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };

                               public static class Inner
                               {
                                   public static int Of(Shape shape) => shape switch
                                   {
                                       Shape.Circle => 1,
                                       {|WD7001:_|} => 0
                                   };
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_InLambdaAndLocalFunction_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static System.Func<Shape, int> Lambda() => shape => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };

                               public static int Local(Shape shape)
                               {
                                   return Inner(shape);

                                   static int Inner(Shape value) => value switch
                                   {
                                       Shape.Circle => 1,
                                       {|WD7001:var other|} => 0
                                   };
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_NullableUnionValue_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Area
                           {
                               public static int Of(Shape? shape) => shape switch
                               {
                                   null => -1,
                                   Shape.Circle => 1,
                                   {|WD7001:Shape other|} => other.GetHashCode()
                               };

                               public static int Discard(Shape? shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_GenericUnionOfConstructedType_Reports()
    {
        return VerifyAsync("""
                           public static class Values
                           {
                               public static int Of(Result<int> result) => result switch
                               {
                                   Result<int>.Ok ok => ok.Value,
                                   {|WD7001:Result<int> other|} => other.GetHashCode()
                               };
                           }

                           public closed record Result<T>
                           {
                               public sealed record Ok(T Value) : Result<T>;

                               public sealed record Error(string Message) : Result<T>;
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_TypeParameterConstrainedToUnion_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of<TShape>(TShape shape) where TShape : Shape => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };

                               public static int Typed<TShape>(TShape shape) where TShape : Shape => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape other|} => other.GetHashCode()
                               };

                               public static int Self<TShape>(TShape shape) where TShape : Shape => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:TShape other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CompleteSwitchExpressionOverClosedConstraint_NoReport()
    {
        return VerifyAsync("""
                           public closed class Choice;
                           public sealed class Left : Choice;
                           public sealed class Right : Choice;

                           public static class Select
                           {
                               public static int Of<T>(T choice) where T : Choice => choice switch
                               {
                                   Left => 1,
                                   Right => 2
                               };
                           }
                           """);
    }

    // Switch statements.

    [TestMethod]
    public Task WD7001_DefaultLabelReportsKeyword_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       {|WD7001:default|}:
                                           return 0;
                                   }
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_DefaultLabelSharingSectionWithCase_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                       {|WD7001:default|}:
                                           return 0;
                                   }
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchStatementVarAndDiscard_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:var other|}:
                                           return other.GetHashCode();
                                   }

                                   return -1;
                               }

                               public static int Either(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case {|WD7001:Shape.Circle or _|}:
                                           return 1;
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchStatementTypePatterns_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Union(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:Shape|}:
                                           return 0;
                                   }

                                   return -1;
                               }

                               public static int Declared(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:Shape other|}:
                                           return other.GetHashCode();
                                   }

                                   return -1;
                               }

                               public static int Object(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:object|}:
                                           return 0;
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchStatementEmptyPropertyAndNotNull_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Empty(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:{ }|}:
                                           return 0;
                                   }

                                   return -1;
                               }

                               public static int NotNull(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:not null|}:
                                           return 0;
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchStatementCatchAllWithWhen_ReportsOnlyDefault()
    {
        // Guarded `case var other when strict:` leaves the remaining cases to `default:`, which is reported.
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape, bool strict)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case var other when strict:
                                           return other.GetHashCode();
                                       {|WD7001:default|}:
                                           return 0;
                                   }
                               }
                           }
                           """ + Shape);
    }

    // Similar code that is correct.

    [TestMethod]
    public Task WD7001_EveryCaseNamed_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Area
                           {
                               public static double Of(Shape shape) => shape switch
                               {
                                   Shape.Circle c => c.Radius * c.Radius,
                                   Shape.Square { Side: var side } => side * side,
                                   null => 0
                               };

                               public static double Statement(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle c:
                                           return c.Radius;
                                       case Shape.Square(var side) when side > 0:
                                           return side;
                                       case Shape.Square or null:
                                           return 0;
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CatchAllInsideNonUnionSubpattern_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle { Radius: _ } => 1,
                                   Shape.Square(var side) => (int)side
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_InterfaceImplementedOnlyByCase_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   IRound => 1,
                                   Shape.Square => 2
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_CatchAllInNestedSwitchOverComponent_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle { Radius: var r } => r switch
                                   {
                                       > 1 => 2,
                                       _ => 1
                                   },
                                   Shape.Square => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchOverNonUnionValue_NoReport()
    {
        return VerifyAsync("""
                           public static class Days
                           {
                               public static string Name(int day) => day switch
                               {
                                   0 => "Sunday",
                                   _ => "Other"
                               };

                               public static int Of(object value)
                               {
                                   switch (value)
                                   {
                                       case string:
                                           return 1;
                                       default:
                                           return 0;
                                   }
                               }

                               public static int Abstract(Entity entity) => entity switch
                               {
                                   Shape.Circle => 1,
                                   _ => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchOverCaseTypedValueIsNotUnionValue_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape.Circle circle) => circle switch
                               {
                                   { Radius: > 1 } => 2,
                                   _ => 1
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_IsExpressionIsNotASwitch_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static bool Known(Shape shape) => shape is not null;

                               public static bool Any(Shape shape) => shape is var other && other is { } && shape is Shape && shape is object;
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_UnionRecordWithSynthesizedMembersOnly_NoReport()
    {
        return VerifyAsync(Shape);
    }

    [TestMethod]
    public Task WD7001_GeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           public static class Area
                           {
                               public static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   _ => 0
                               };
                           }
                           """ + Shape);
    }

    // Second pass: other places a switch can live.

    [TestMethod]
    public Task WD7001_FieldAndPropertyInitializersWithPrimaryConstructor_Reports()
    {
        return VerifyAsync("""
                           public sealed class Holder(Shape shape)
                           {
                               private static readonly System.Func<Shape, int> Measure = value => value switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Shape|} => 0
                               };

                               private readonly int _tag = shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };

                               public int Tag { get; } = shape switch
                               {
                                   Shape.Square => 2,
                                   {|WD7001:var other|} => other.GetHashCode()
                               };

                               public int Sum => _tag + Tag + Measure(shape);
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_ConstructorIndexerOperatorAndBlockAccessor_Reports()
    {
        return VerifyAsync("""
                           public readonly record struct Measure
                           {
                               public Measure(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           Value = 1;
                                           break;
                                       {|WD7001:default|}:
                                           Value = 0;
                                           break;
                                   }
                               }

                               public int Value { get; }

                               public int this[Shape shape] => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:{ }|} => 0
                               };

                               public static int operator +(Measure measure, Shape shape) => measure.Value + (shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:not null|} => 0,
                                   null => -1
                               });

                               public static int Block(Shape shape)
                               {
                                   return shape switch
                                   {
                                       Shape.Circle => 1,
                                       {|WD7001:Shape other|} => other.GetHashCode()
                                   };
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_PartialMethodInterfaceMemberAndGenericType_Reports()
    {
        return VerifyAsync("""
                           public static partial class Area
                           {
                               public static partial int Of(Shape shape);

                               public static partial int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };
                           }

                           public interface IMeasure
                           {
                               static int Of(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:object|} => 0
                               };
                           }

                           public sealed class Box<T>
                           {
                               public static int Of(Shape shape, T value) => shape switch
                               {
                                   Shape.Circle => value!.GetHashCode(),
                                   {|WD7001:_|} => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_AsyncIteratorAndQueryExpression_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;
                           using System.Threading.Tasks;

                           public static class Area
                           {
                               public static async Task<int> OfAsync(Shape shape)
                               {
                                   await Task.Yield();
                                   return shape switch
                                   {
                                       Shape.Circle => 1,
                                       {|WD7001:_|} => 0
                                   };
                               }

                               public static IEnumerable<int> Each(IEnumerable<Shape> shapes)
                               {
                                   foreach (var shape in shapes)
                                   {
                                       yield return shape switch
                                       {
                                           Shape.Circle => 1,
                                           {|WD7001:var other|} => other.GetHashCode()
                                       };
                                   }
                               }

                               public static IEnumerable<int> Query(IEnumerable<Shape> shapes)
                                   => from shape in shapes
                                      let tag = shape switch { Shape.Circle => 1, {|WD7001:{ }|} => 0 }
                                      select tag;
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_InterpolationObjectInitializerAndCollectionExpression_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           public sealed class Label
                           {
                               public string Text { get; init; } = "";

                               public static string Of(Shape shape) => $"{(shape switch { Shape.Circle => "c", {|WD7001:_|} => "?" })}";

                               public static Label Make(Shape shape) => new()
                               {
                                   Text = shape switch { Shape.Square => "s", {|WD7001:Shape other|} => other.ToString() }
                               };

                               public static ImmutableArray<int> Tags(Shape shape) => [shape switch { Shape.Circle => 1, {|WD7001:not null|} => 0, null => -1 }];
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_ExtensionBlockMembers_Reports()
    {
        return VerifyAsync("""
                           public static class ShapeExtensions
                           {
                               extension(Shape shape)
                               {
                                   public int Tag => shape switch
                                   {
                                       Shape.Circle => 1,
                                       {|WD7001:_|} => 0
                                   };

                                   public int Rank()
                                   {
                                       switch (shape)
                                       {
                                           case Shape.Square:
                                               return 2;
                                           {|WD7001:default|}:
                                               return 0;
                                       }
                                   }
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SwitchOverThisInsideUnion_Reports()
    {
        return VerifyAsync("""
                           public closed record Light
                           {
                               public int Tag => this switch
                               {
                                   Red => 1,
                                   {|WD7001:_|} => 0
                               };

                               public int Rank()
                               {
                                   switch (this)
                                   {
                                       case Green:
                                           return 2;
                                       case {|WD7001:Light|}:
                                           return 0;
                                   }

                                   return -1;
                               }

                               public sealed record Red : Light;

                               public sealed record Green : Light;
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_ClassUnionNestedInGenericType_Reports()
    {
        return VerifyAsync("""
                           public static class Outer<T>
                           {
                               public closed class Option
                               {
                                   public sealed class Some(T value) : Option
                                   {
                                       public T Value { get; } = value;
                                   }

                                   public sealed class None : Option;
                               }

                               public static int Of(Option option) => option switch
                               {
                                   Option.Some => 1,
                                   {|WD7001:Outer<T>.Option other|} => other.GetHashCode()
                               };

                               public static int Closed(Outer<int>.Option option) => option switch
                               {
                                   Outer<int>.Option.Some some => some.Value,
                                   {|WD7001:_|} => 0
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_NestedUnionValueAgainstOuterUnionType_Reports()
    {
        return VerifyAsync("""
                           public closed record Node
                           {
                               public sealed record Leaf : Node;

                               public closed record Branch : Node
                               {
                                   public sealed record Pair : Branch;

                                   public sealed record Triple : Branch;
                               }
                           }

                           public static class Walk
                           {
                               public static int Of(Node.Branch branch) => branch switch
                               {
                                   Node.Branch.Pair => 2,
                                   {|WD7001:Node other|} => other.GetHashCode()
                               };
                           }
                           """);
    }

    // Second pass: spans.

    [TestMethod]
    public Task WD7001_QualifiedAliasedAndCommentedPatterns_Reports()
    {
        return VerifyAsync("""
                           using S = Shape;
                           using O = System.Object;

                           public static class Area
                           {
                               public static int Global(Shape shape) => shape switch
                               {
                                   global::Shape.Circle => 1,
                                   {|WD7001:global::Shape other|} => other.GetHashCode()
                               };

                               public static int Alias(Shape shape) => shape switch
                               {
                                   S.Circle => 1,
                                   {|WD7001:S|} => 0
                               };

                               public static int AliasObject(Shape shape) => shape switch
                               {
                                   S.Circle => 1,
                                   {|WD7001:O other|} => other.GetHashCode()
                               };

                               public static int Qualified(Shape shape) => shape switch
                               {
                                   S.Circle => 1,
                                   {|WD7001:global::System.Object|} => 0
                               };

                               public static int Commented(Shape shape) => shape switch
                               {
                                   S.Circle => 1,
                                   {|WD7001:var /* the rest */
                                       other|} => other.GetHashCode()
                               };

                               public static int Statement(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case S.Circle:
                                           return 1;
                                       case {|WD7001:global::Shape|}:
                                           return 0;
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_ParenthesizedPatternsReportCatchAllArm_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Mixed(Shape shape) => shape switch
                               {
                                   {|WD7001:(Shape.Circle or _) and ({ })|} => 1
                               };

                               public static int Arm(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:((Shape))|} => 0
                               };

                               public static int Statement(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case {|WD7001:(Shape)|}:
                                           return 0;
                                   }

                                   return -1;
                               }

                               public static int Object(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case ((object)) when shape.GetHashCode() > 0:
                                           return 0;
                                   }

                                   return -1;
                               }

                               public static int Var(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle:
                                           return 1;
                                       case ({|WD7001:var other|}):
                                           return other.GetHashCode();
                                   }
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_NotNullWrittenWithParenthesesOrTypedDefault_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Parenthesized(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:not (null)|} => 0,
                                   null => -1
                               };

                               public static int Typed(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:not default(Shape)|} => 0,
                                   null => -1
                               };
                           }
                           """ + Shape);
    }

    // Second pass: shapes of the switched value.

    [TestMethod]
    public Task WD7001_ConditionalAccessAndCastValue_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public sealed record Holder(Shape Shape);

                           public static class Area
                           {
                               public static int Conditional(Holder? holder) => holder?.Shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };

                               public static int Cast(Entity entity) => ((Shape)entity) switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:Entity other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_ChainedTypeParameterAndImplementedInterfaces_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Chained<T, TBase>(T value) where T : TBase where TBase : Shape => value switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:TBase other|} => other.GetHashCode()
                               };

                               public static int Interface<T>(T value) where T : Shape => value switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:IShape|} => 0
                               };

                               public static int Equatable(Shape shape) => shape switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:System.IEquatable<Shape> other|} => other.GetHashCode()
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_DefaultLabelBesideOnlyNullCase_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Of(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case null:
                                           return -1;
                                       {|WD7001:default|}:
                                           return 0;
                                   }
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_UnsafeExternAbstractAndEmptySwitch_Reports()
    {
        return VerifyAsync("""
                           public abstract unsafe class Native
                           {
                               [System.Runtime.InteropServices.DllImport("native")]
                               public static extern int Measure(int* value);

                               public abstract int Of(Shape shape);

                               public static int Read(Shape shape, int* value) => shape switch
                               {
                                   Shape.Circle => *value,
                                   {|WD7001:_|} => 0
                               };

                               public static int Empty(Shape shape)
                               {
                                   switch (shape)
                                   {
                                   }

                                   return 0;
                               }
                           }
                           """ + Shape);
    }

    // Second pass: correct code that looks similar.

    [TestMethod]
    public Task WD7001_CaseTypesWithEmptyPropertyPatternOrDiscardDesignation_NoReport()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static double Of(Shape shape) => shape switch
                               {
                                   Shape.Circle { } c => c.Radius,
                                   Shape.Square _ => 0,
                                   null => -1
                               };

                               public static int Statement(Shape shape)
                               {
                                   switch (shape)
                                   {
                                       case Shape.Circle { }:
                                           return 1;
                                       case Shape.Square and { Side: > 0 }:
                                           return 2;
                                   }

                                   return -1;
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_PositionalPatternOverUnionWithVarOrDiscardComponents_Reports()
    {
        // A positional pattern over the base union with all-var/discard components catches a new subtype too.
        return VerifyAsync("""
                           public static class Area
                           {
                               public static double Of(Pair pair) => pair switch
                               {
                                   Pair.One => 1,
                                   {|WD7001:(var left, var right)|} => left + right
                               };

                               public static double Discards(Pair pair) => pair switch
                               {
                                   Pair.Two => 2,
                                   {|WD7001:(_, _)|} => 0
                               };
                           }

                           public closed record Pair
                           {
                               public void Deconstruct(out double left, out double right) => (left, right) = (1, 2);

                               public sealed record One : Pair;

                               public sealed record Two : Pair;
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_SwitchOverBoxedValueOrTupleOfUnions_Reports()
    {
        return VerifyAsync("""
                           public static class Area
                           {
                               public static int Boxed(Shape shape) => ((object)shape) switch
                               {
                                   Shape.Circle => 1,
                                   {|WD7001:_|} => 0
                               };

                               public static int Both(Shape left, Shape right) => (left, right) switch
                               {
                                   (Shape.Circle, {|WD7001:_|}) => 1,
                                   ({|WD7001:_|}, Shape.Circle) => 2,
                                   {|WD7001:_|} => 0
                               };

                               public static int Statement(Shape left, Shape right)
                               {
                                   switch (left, right)
                                   {
                                       case (Shape.Square, {|WD7001:var other|}):
                                           return other.GetHashCode();
                                       {|WD7001:default|}:
                                           return 0;
                                   }
                               }
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_FunctionalCoreWithLinqAndLocalMutation_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Geometry
                           {
                               public static double Total(ImmutableArray<Shape> shapes)
                               {
                                   var total = 0.0;
                                   foreach (var shape in shapes)
                                       total += Area(shape);

                                   return total;
                               }

                               public static double Area(Shape shape) => shape switch
                               {
                                   Shape.Circle { Radius: > 0 and var r } => r * r * 3.14,
                                   Shape.Circle => 0,
                                   Shape.Square(var side) => side * side,
                                   null => 0
                               };

                               public static ImmutableArray<string> Names(ImmutableArray<Shape> shapes)
                                   => [.. shapes.Select(shape => shape switch
                                   {
                                       Shape.Circle c when c.Radius is var r && r > 1 => "big circle",
                                       Shape.Circle => "circle",
                                       Shape.Square { Side: _ } => "square",
                                       null => "none"
                                   })];

                               public static int Nested(int day, Shape shape) => day switch
                               {
                                   0 => Area(shape) switch { > 1 => 1, _ => 0 },
                                   _ => shape switch { Shape.Circle => 2, Shape.Square => 3, null => 4 }
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_NativeUnionAndNullableNativeUnion_Reports()
    {
        return VerifyAsync("""
                           public union Choice(string, int);

                           public static class Format
                           {
                               public static int Tag(Choice value) => value switch
                               {
                                   string => 1,
                                   {|WD7001:_|} => 0
                               };

                               public static int Maybe(Choice? value) => value switch
                               {
                                   null => -1,
                                   string => 1,
                                   {|WD7001:var other|} => 0
                               };

                               public static int Boxed(Choice value) => (object)value switch
                               {
                                   {|WD7001:object|} => 0
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_CatchAllInsidePropertiesAndPositionalPatterns_Reports()
    {
        return VerifyAsync("""
                           public sealed record Drawing(Shape Shape, (int Copies, Shape Print) PrintJob);

                           public static class Samples
                           {
                               public static int ByProperty(Drawing drawing) => drawing switch
                               {
                                   { Shape: {|WD7001:var selected|} } => selected.GetHashCode()
                               };

                               public static int ByPosition(Drawing drawing) => drawing switch
                               {
                                   Drawing(Shape.Circle, (_, Shape.Square)) => 1,
                                   Drawing({|WD7001:_|}, (_, {|WD7001:not Shape.Circle|})) => 2,
                                   _ => 0
                               };
                           }
                           """ + Shape);
    }

    [TestMethod]
    public Task WD7001_SharedInterfaceOfCases_Reports()
    {
        return VerifyAsync("""
                           public interface IStamped;
                           public closed record Proof;
                           public sealed record Ticket : Proof, IStamped;
                           public sealed record Receipt : Proof, IStamped;

                           public static class Samples
                           {
                               public static int Tag(Proof proof) => proof switch
                               {
                                   {|WD7001:IStamped stamped|} => 1
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_NativeCasesAndEmptyValue_NoReport()
    {
        return VerifyAsync("""
                           public union Choice(string, int);

                           public static class Format
                           {
                               public static int Tag(Choice value) => value switch
                               {
                                   string => 1,
                                   int => 2,
                                   null => -1
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_ExplicitOnlyCaseInClosedHierarchy_NoReport()
    {
        return VerifyAsync("""
                           public closed class Shape;
                           public sealed class Circle : Shape;

                           public static class Format
                           {
                               public static int Tag(Shape shape) => shape switch { Circle => 1 };
                           }
                           """);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7001_IncompleteGenericClosedHierarchy_NoReport(bool fromReference)
    {
        return VerifyGenericClosedHierarchiesAsync("""
            using Domain;

            public static class Format
            {
                public static int Tag<T>(Root<T> value) => value switch { Marked<T> => 1, _ => 0 };

                public static int TagByInterface<T>(Root<T> value)
                {
                    switch (value)
                    {
                        case IMarked: return 1;
                    }
                    return 0;
                }
            }
            """, fromReference);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7001_CompleteGenericClosedHierarchies_Reports(bool fromReference)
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
                        case {|WD7001:IMarked|}: return 1;
                    }
                    return 0;
                }

                public static int Tag(Root<List<int>> value) => value switch
                {
                    Marked<List<int>> => 1,
                    {|WD7001:_|} => 0
                };

                public static int Tag<T>(Result<T> value) => value switch { Ok<T> => 1, {|WD7001:_|} => 0 };
            }
            """, fromReference);
    }

    [TestMethod]
    public Task WD7001_CatchAllOverReferencedUnions_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7001", """
            using Domain;

            public static class Format
            {
                public static int Tag(Pet pet) => pet switch
                {
                    {|WD7001:IAnimal animal|} => 1,
                    null => 0
                };

                public static int Sides(Shape shape) => shape switch
                {
                    Circle => 0,
                    {|WD7001:_|} => 1
                };
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD7001_EveryReferencedCaseNamed_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7001", """
            using Domain;

            public static class Format
            {
                public static int Tag(Pet pet) => pet switch { Cat => 1, Dog => 2, null => 0 };
                public static int Sides(Shape shape) => shape switch { Circle => 0, Square => 4, Triangle => 3 };
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    [Timeout(5000, CooperativeCancellation = true)]
    public Task WD7001_UnionThatNamesItselfAsCase_Reports(bool fromReference)
    {
        const string library = """

            namespace Chains
            {
                using System.Collections.Generic;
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

                public closed class Root<T>;

                [Union]
                public closed class Link<T> : Root<T>, IUnion
                {
                    public Link(Link<List<T>> next) => Value = next;
                    public Link(int value) => Value = value;
                    public object? Value { get; }
                }

                public sealed class End<T>() : Link<T>(0);
            }
            """;
        const string source = """
            #nullable enable
            using Chains;

            public static class Format
            {
                public static int Tag(Root value) => value switch { {|WD7001:_|} => 0 };
                public static int Tag(Root<int> value) => value switch { {|WD7001:_|} => 0 };
            }
            """;
        return fromReference
            ? WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7001", source, "#nullable enable" + library,
                testContext.CancellationToken)
            : VerifyAsync(source + library);
    }

    [TestMethod]
    public Task WD7001_OnlyLeafNamedTwiceByTheUnion_NoReport()
    {
        return VerifyAsync("""
                           public closed record Figure;
                           public sealed record Point : Figure;
                           public union Drawn(Figure, Point);

                           public static class Format
                           {
                               public static int Tag(Drawn drawn) => drawn switch { Point => 1, null => 0 };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_OnlyCaseIsObjectOrAnInterface_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Runtime.CompilerServices;

                           public union One<T>(T);

                           public static class Format
                           {
                               public static int Any(One<object> one) => one switch { object => 1, null => 0 };

                               public static int Wrapped(One<IUnion> one)
                               {
                                   switch (one)
                                   {
                                       case IUnion: return 1;
                                   }

                                   return 0;
                               }
                           }
                           """);
    }

    // `and`, `or` and `not` mean the same under a property, in a tuple and behind `?.Value` as they do on the union itself.
    [TestMethod]
    public Task WD7001_LogicalPatternAwayFromTheUnionItself_IsJudgedAsAWhole()
    {
        return VerifyAsync("""
                           #nullable enable
                           public sealed record Cat;
                           public sealed record Dog;
                           public union Pet(Cat, Dog);
                           public sealed record Order(Pet? Pet, int Count);

                           public static class Area
                           {
                               public static int Property(Order order) => order switch
                               {
                                   { Pet: (Cat or Dog) and var known } => known.GetHashCode(),
                                   { Pet: not { } } => 0
                               };

                               public static int Element(Pet pet, int count) => (pet, count) switch
                               {
                                   (not null and Cat, _) => 1,
                                   ((Cat or Dog) and var known, _) => known.GetHashCode(),
                                   (null, _) => 0
                               };

                               public static int Value(Pet? pet) => pet?.Value switch
                               {
                                   (Cat or Dog) and var known => known.GetHashCode(),
                                   not { } => 0
                               };

                               public static int Rest(Order order) => order switch
                               {
                                   { Pet: Cat } => 1,
                                   { Pet: {|WD7001:not null and var rest|} } => rest.GetHashCode(),
                                   { Pet: null } => 0
                               };

                               public static int Others(Order order) => order switch
                               {
                                   { Pet: {|WD7001:not Cat|} } => 1,
                                   { Pet: Cat } => 2
                               };
                           }
                           """);
    }

    // Issue 51: `not { ... }` takes only a part of a new case, so it is no catch-all under a property either.
    [TestMethod]
    public Task WD7001_NegatedPartialPropertyPatternUnderProperty_NoReport()
    {
        return VerifyAsync("""
                           public closed record Customer(bool IsVip);
                           public sealed record Person(bool IsVip) : Customer(IsVip);
                           public sealed record Company(bool IsVip) : Customer(IsVip);
                           public sealed record Order(Customer Customer);

                           public static class Pricing
                           {
                               public static decimal OnTheProperty(Order order) => order switch
                               {
                                   { Customer: { IsVip: true } } => 0.1m,
                                   { Customer: not { IsVip: true } } => 0m,
                               };

                               public static decimal OnTheUnion(Customer customer) => customer switch
                               {
                                   { IsVip: true } => 0.1m,
                                   not { IsVip: true } => 0m,
                               };

                               public static decimal InStatement(Order order)
                               {
                                   switch (order)
                                   {
                                       case { Customer: { IsVip: true } }: return 0.1m;
                                       case { Customer: not { IsVip: true } }: return 0m;
                                   }

                                   return 0m;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_NegatedPartialPropertyPatternInTupleElement_NoReport()
    {
        return VerifyAsync("""
                           public closed record Customer(bool IsVip);
                           public sealed record Person(bool IsVip) : Customer(IsVip);
                           public sealed record Company(bool IsVip) : Customer(IsVip);

                           public static class Pricing
                           {
                               public static decimal Discount(Customer customer, bool seasonal) => (customer, seasonal) switch
                               {
                                   ({ IsVip: true }, true) => 0.2m,
                                   ({ IsVip: true }, false) => 0.1m,
                                   (not { IsVip: true }, _) => 0m,
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_UnconditionalPropertyPatternOverUnionUnderProperty_Reports()
    {
        return VerifyAsync("""
                           public closed record Customer(string Name);
                           public sealed record Person(string Name) : Customer(Name);
                           public sealed record Company(string Name) : Customer(Name);
                           public sealed record Order(Customer Customer);

                           public static class Naming
                           {
                               public static int Label(Order order) => order switch
                               {
                                   { Customer: {|WD7001:{ Name: var name }|} } => name.Length,
                               };

                               public static int Extended(Order order) => order switch
                               {
                                   { {|WD7001:Customer|}.Name: var name } => name.Length,
                               };

                               public static int InTuple(Customer customer, int count) => (customer, count) switch
                               {
                                   ({|WD7001:{ Name: var name }|}, _) => name.Length,
                               };

                               public static int Specific(Order order) => order switch
                               {
                                   { Customer: { Name: "Ada" } } => 1,
                                   { Customer: not { Name: "Ada" } } => 0,
                               };
                           }
                           """);
    }

    [TestMethod]
    [DataRow("Pet value", "((IUnion)value)", "IUnion")]
    [DataRow("Pet value", "((IUnion)value)", "{ }")]
    [DataRow("Pet value", "((IUnion)value)", "{ Value: not null }")]
    [DataRow("Pet value", "((object)value)", "IUnion")]
    [DataRow("Pet value", "((object)value)", "System.ValueType")]
    [DataRow("Pet value", "((System.ValueType)value)", "{ }")]
    [DataRow("Text value", "((IUnion)value)", "IUnion")]
    [DataRow("Text value", "((IUnion)value)", "{ }")]
    [DataRow("CustomUnion value", "((Base)value)", "Base")]
    [DataRow("CustomUnion value", "((object)value)", "Base")]
    [DataRow("Two value", "((IUnion)value)", "IUnion")]
    [DataRow("Two value", "((object)value)", "IUnion")]
    [DataRow("EmptyShape value", "value", "IShape")]
    [DataRow("EmptyShape value", "((IShape)value)", "IShape")]
    [DataRow("EmptyShape value", "((IShape)value)", "{ }")]
    [DataRow("EmptyShape value", "((object)value)", "IShape")]
    public Task WD7001_UpcastUnionWrapperAndEmptyClosedClassCatchAlls_Reports(string parameter, string input, string pattern)
    {
        return VerifyAsync($$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public sealed record Cat;
                             public sealed record Dog;
                             public union Pet(Cat, Dog);
                             public union Two(IUnion, string);

                             public class Base;
                             public sealed class Derived : Base;

                             [Union]
                             public sealed class CustomUnion : Base, IUnion
                             {
                                 public CustomUnion(Derived d) => Value = d;
                                 public CustomUnion(string s) => Value = s;
                                 public object? Value { get; }
                             }

                             [Union]
                             public sealed class Text : IUnion
                             {
                                 public Text(string s) => Value = s;
                                 public Text(int i) => Value = i;
                                 public object? Value { get; }
                             }

                             public interface IShape;
                             public closed class EmptyShape : IShape;

                             public static class Wrapper
                             {
                                 public static int Tag({{parameter}}) => {{input}} switch
                                 {
                                     {|WD7001:{{pattern}}|} => 1,
                                 };
                             }
                             """);
    }

    [TestMethod]
    [DataRow("Pet value", "((IUnion)value)", "not IUnion")]
    [DataRow("Pet value", "((IUnion)value)", "not { }")]
    [DataRow("Pet value", "((IUnion)value)", "{ Value: Cat }")]
    [DataRow("Pet value", "((object)value)", "not IUnion")]
    [DataRow("Pet value", "((object)value)", "not System.ValueType")]
    [DataRow("Text value", "((IUnion)value)", "not IUnion")]
    [DataRow("Text value", "((IUnion)value)", "not { }")]
    [DataRow("CustomUnion value", "value", "Base")]
    [DataRow("CustomUnion value", "((Base)value)", "not Base")]
    [DataRow("Two value", "value", "IUnion")]
    [DataRow("Two value", "((IUnion)value).Value", "IUnion")]
    [DataRow("Two value", "((IUnion)value)", "not IUnion")]
    [DataRow("EmptyShape value", "((IShape)value)", "not IShape")]
    [DataRow("EmptyShape value", "((IShape)value)", "not { }")]
    [DataRow("EmptyShape value", "((object)value)", "not IShape")]
    public Task WD7001_ImpossibleNegationOnUpcastUnionWrapperOrEmptyClosedClass_NoReport(string parameter, string input, string pattern)
    {
        return VerifyAsync($$"""
                             #nullable enable
                             using System.Runtime.CompilerServices;

                             public sealed record Cat;
                             public sealed record Dog;
                             public union Pet(Cat, Dog);
                             public union Two(IUnion, string);

                             public class Base;
                             public sealed class Derived : Base;

                             [Union]
                             public sealed class CustomUnion : Base, IUnion
                             {
                                 public CustomUnion(Derived d) => Value = d;
                                 public CustomUnion(string s) => Value = s;
                                 public object? Value { get; }
                             }

                             [Union]
                             public sealed class Text : IUnion
                             {
                                 public Text(string s) => Value = s;
                                 public Text(int i) => Value = i;
                                 public object? Value { get; }
                             }

                             public interface IShape;
                             public closed class EmptyShape : IShape;

                             public static class Wrapper
                             {
                                 public static int Tag({{parameter}}) => {{input}} switch
                                 {
                                     {{pattern}} => 1,
                                     {|WD7001:_|} => 0,
                                 };
                             }
                             """);
    }

    /// <summary>What stands beside the `not` leaves only values that hold no union there, or one of its known cases.</summary>
    [TestMethod]
    [DataRow("Owner value", "not Person { Pet: Cat } and Shelter")]
    [DataRow("Pet[] value", "not [Cat] and [Dog]")]
    [DataRow("Pet[] value", "not [.., Cat] and []")]
    [DataRow("(int, Pet) value", "not (_, Cat) and { Item2: Dog }")]
    [DataRow("object value", "not Person { Pet: Cat } and string")]
    [DataRow("Person? value", "not { Pet: Cat } and null")]
    [DataRow("Person value", "not { Pet: _ }")]
    public Task WD7001_NegationThatNoNewCaseReaches_NoReport(string parameter, string pattern)
    {
        return VerifyAsync($$"""
                             #nullable enable
                             public sealed record Cat;
                             public sealed record Dog;
                             public union Pet(Cat, Dog);
                             public sealed record Person(Pet Pet);
                             public sealed record Shelter;
                             public union Owner(Person, Shelter);

                             public static class Owners
                             {
                                 public static int Count({{parameter}})
                                 {
                                     switch (value)
                                     {
                                         case {{pattern}}: return 1;
                                     }

                                     return 0;
                                 }
                             }
                             """);
    }

    /// <summary>A third box may hold nothing, so the first arm does not take every new case.</summary>
    [TestMethod]
    public Task WD7001_ValueOfAUnionHeldAsACase_IsNoCatchAll_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Runtime.CompilerServices;

                           [Union]
                           public sealed class BoxA : IUnion
                           {
                               public BoxA(string s) => Value = s;
                               public object? Value { get; }
                           }

                           [Union]
                           public sealed class BoxB : IUnion
                           {
                               public BoxB(int i) => Value = i;
                               public object? Value { get; }
                           }

                           public union Boxes(BoxA, BoxB);

                           public static class Holder
                           {
                               public static int Tag(Boxes value) => value switch
                               {
                                   IUnion { Value: not null } => 1,
                                   {|WD7001:_|} => 2,
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD7001_UpcastUnionWrapperInsideTuple_ReportsOnlyWrapperCatchAll()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Runtime.CompilerServices;

                           public sealed record Cat;
                           public sealed record Dog;
                           public union Pet(Cat, Dog);

                           public static class Wrapper
                           {
                               public static int Tag(Pet value, int count) => (((IUnion)value), count) switch
                               {
                                   (not IUnion, 0) => 0,
                                   (not { }, 1) => 1,
                                   ({|WD7001:IUnion|}, _) => 2,
                               };
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7001", source, testContext.CancellationToken);
    }

    private Task VerifyGenericClosedHierarchiesAsync(string source, bool fromReference)
    {
        return fromReference
            ? WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync(
                "WD7001", source, ReferencedAssemblySources.GenericClosedHierarchies, testContext.CancellationToken)
            : VerifyAsync(source + "\n" + ReferencedAssemblySources.GenericClosedHierarchies);
    }
}
