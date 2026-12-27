using System.Threading.Tasks;
using Ward.Functional.Tests.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd7003Tests(TestContext testContext)
{
    private const string Pets = """

                                 public sealed record Cat(string Name);
                                 public sealed record Dog(string Name);
                                 public union Pet(Cat, Dog);
                                 """;

    private const string InitializedUnion = """

                                             [System.Runtime.CompilerServices.Union]
                                             public struct Filled : System.Runtime.CompilerServices.IUnion
                                             {
                                                 public Filled(int number) => Value = number;
                                                 public Filled(string text) => Value = text;
                                                 public object? Value { get; init; }
                                                 public string? Label { get; init; }
                                             }
                                             """;

    private const string PartialValueUnion = """

                                              [System.Runtime.CompilerServices.Union]
                                              public partial struct Kept : System.Runtime.CompilerServices.IUnion
                                              {
                                                  public Kept(int number) => Value = number;
                                                  public Kept(string text) => Value = text;
                                                  public partial object? Value { get; private set; }
                                              }

                                              public partial struct Kept
                                              {
                                                  public partial object? Value { get; private set => field = value; }
                                              }
                                              """;

    private const string HandWrittenUnions = """

                                              namespace Custom
                                              {
                                                  using System.Runtime.CompilerServices;

                                                  [Union]
                                                  public readonly struct BoxedAmount : IUnion
                                                  {
                                                      public BoxedAmount(int number) => Value = number;
                                                      public BoxedAmount(string text) => Value = text;
                                                      public object? Value { get; }
                                                  }

                                                  [Union]
                                                  public readonly struct Amount : IUnion
                                                  {
                                                      private readonly int _number;
                                                      private readonly string? _text;

                                                      public Amount(int number) => _number = number;
                                                      public Amount(string text) => _text = text;
                                                      public object Value => _text is null ? (object)_number : _text;
                                                  }

                                                  [Union]
                                                  public struct FieldBackedAmount : IUnion
                                                  {
                                                      public FieldBackedAmount(int number) => Value = number;
                                                      public FieldBackedAmount(string text) => Value = text;
                                                      public object? Value { get => field ?? 0; private set; }
                                                  }
                                              }
                                              """;

    private const string AutoValueUses = """
                                         #nullable enable
                                         using Custom;

                                         public static class Amounts
                                         {
                                             public static BoxedAmount ByDefaultLiteral() => {|WD7003:default|};
                                             public static BoxedAmount ByDefaultExpression() => {|WD7003:default(BoxedAmount)|};
                                             public static BoxedAmount ByConstructor() => {|WD7003:new BoxedAmount()|};
                                             public static BoxedAmount ByTargetTypedConstructor() => {|WD7003:new()|};
                                         }
                                         """;

    private const string ComputedValueUses = """
                                              #nullable enable
                                              using Custom;

                                              public static class Amounts
                                              {
                                                  public static Amount ByDefaultLiteral() => default;
                                                  public static Amount ByDefaultExpression() => default(Amount);
                                                  public static Amount ByConstructor() => new Amount();
                                                  public static Amount ByTargetTypedConstructor() => new();

                                                  public static int Evaluate(Amount amount) => amount switch
                                                  {
                                                      int number => number,
                                                      string text => text.Length
                                                  };

                                                  public static FieldBackedAmount BackedByDefaultLiteral() => default;
                                                  public static FieldBackedAmount BackedByDefaultExpression() => default(FieldBackedAmount);
                                                  public static FieldBackedAmount BackedByConstructor() => new FieldBackedAmount();
                                                  public static FieldBackedAmount BackedByTargetTypedConstructor() => new();
                                              }
                                              """;

    [TestMethod]
    public Task WD7003_DefaultLiteral_Reports()
    {
        return VerifyAsync("public static class Shelter { public static Pet Empty => {|WD7003:default|}; }" + Pets);
    }

    [TestMethod]
    public Task WD7003_DefaultExpression_Reports()
    {
        return VerifyAsync("public static class Shelter { public static Pet Empty => {|WD7003:default(Pet)|}; }" + Pets);
    }

    [TestMethod]
    public Task WD7003_ImplicitParameterlessConstructor_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Shelter { public static Pet Empty => {|WD7003:new Pet()|}; }
                           """ + Pets);
    }

    [TestMethod]
    public Task WD7003_TargetTypedParameterlessConstructor_Reports()
    {
        return VerifyAsync("public static class Shelter { public static Pet Empty => {|WD7003:new()|}; }" + Pets);
    }

    [TestMethod]
    public Task WD7003_EmptyGenericUnion_Reports()
    {
        return VerifyAsync("""
                           public union Choice<T>(T, string);

                           public static class Choices
                           {
                               public static Choice<int> Empty => {|WD7003:new Choice<int>()|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD7003_UnionBuiltFromCase_NoReport()
    {
        return VerifyAsync("""
                           public static class Shelter
                           {
                               public static Pet Adopt(Cat cat) => new Pet(cat);
                               public static Pet Found(Dog dog) => dog;
                           }
                           """ + Pets);
    }

    [TestMethod]
    public Task WD7003_NullableClosedAndOrdinaryStructs_NoReport()
    {
        return VerifyAsync("""
                           public closed class Payment;
                           public sealed class Cash : Payment;
                           public readonly record struct Money(int Cents);

                           public static class Values
                           {
                               public static Money Zero => default;
                               public static Money Empty => new Money();
                               public static Payment? MaybePayment => default;
                               public static Pet? Missing => default(Pet?);
                               public static Pet? MissingExplicitly => new Pet?();
                           }
                           """ + Pets);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7003_EmptyReferencedUnionStruct_Reports(bool referenceAssembly)
    {
        return VerifyFromMetadataAsync("""
            using Domain;

            public static class Shelter
            {
                public static Pet ByDefaultLiteral() => {|WD7003:default|};
                public static Pet ByDefaultExpression() => {|WD7003:default(Pet)|};
                public static Pet ByConstructor() => {|WD7003:new Pet()|};
                public static Pet ByTargetTypedConstructor() => {|WD7003:new()|};
            }
            """, ReferencedAssemblySources.Unions, referenceAssembly);
    }

    [TestMethod]
    public Task WD7003_HandWrittenAutoValueProperty_Reports()
    {
        return VerifyAsync(AutoValueUses + HandWrittenUnions);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7003_ReferencedHandWrittenAutoValueProperty_Reports(bool referenceAssembly)
    {
        return VerifyFromMetadataAsync(AutoValueUses, HandWrittenUnions, referenceAssembly);
    }

    [TestMethod]
    public Task WD7003_HandWrittenComputedValueProperty_NoReport()
    {
        return VerifyAsync(ComputedValueUses + HandWrittenUnions);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7003_ReferencedHandWrittenComputedValueProperty_NoReport(bool referenceAssembly)
    {
        return VerifyFromMetadataAsync(ComputedValueUses, HandWrittenUnions, referenceAssembly);
    }

    [TestMethod]
    public Task WD7003_ReferencedClosedAndFilledUnion_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync("WD7003", """
            #nullable enable
            using Domain;

            public static class Shelter
            {
                public static Pet Adopt(Cat cat) => new Pet(cat);
                public static Shape? Missing() => default(Shape);
            }
            """, ReferencedAssemblySources.Unions, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD7003_GeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           public static class Shelter { public static Pet Empty => default; }
                           """ + Pets);
    }

    [TestMethod]
    public Task WD7003_ObjectInitializerAssignsValue_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Fill
                           {
                               public static Filled Number() => new Filled { Value = 42 };
                               public static Filled Text() { Filled text = new() { Value = "ready" }; return text; }
                           }
                           """ + InitializedUnion);
    }

    [TestMethod]
    public Task WD7003_ObjectInitializerWithoutValue_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Fill
                           {
                               public static Filled Nothing() => {|WD7003:new Filled { }|};
                               public static Filled Label() => {|WD7003:new Filled { Label = "empty" }|};
                           }
                           """ + InitializedUnion);
    }

    [TestMethod]
    public Task WD7003_PartialValueWithAutoGetter_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           public static class Keep
                           {
                               public static Kept ByDefault() => {|WD7003:default|};
                               public static Kept ByConstructor() => {|WD7003:new Kept()|};
                           }
                           """ + PartialValueUnion);
    }

    // Metadata marks the getter of an auto-property as compiler generated, but not the getter of a
    // partial property. From there a partial auto getter looks like a computed one.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7003_ReferencedPartialValueWithAutoGetter_NoReport(bool referenceAssembly)
    {
        return VerifyFromMetadataAsync("""
                                       public static class Keep
                                       {
                                           public static Kept ByDefault() => default;
                                           public static Kept ByConstructor() => new Kept();
                                       }
                                       """, "#nullable enable" + PartialValueUnion, referenceAssembly);
    }

    [TestMethod]
    public Task WD7003_DefaultPackageOptionInSource_NoReport()
    {
        return VerifyAsync(PackageSources.WardTypesWithDefine + """

            namespace Uses
            {
                using Ward;

                public static class Lookup
                {
                    public static Option<int> Missing() => new None();
                    public static Option<int> ByDefaultLiteral() => default;
                    public static Option<int> ByDefaultExpression() => default(Option<int>);
                    public static Option<int> ByConstructor() => new Option<int>();
                }
            }
            """);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7003_DefaultPackageOptionFromReferencedProject_NoReport(bool referenceAssembly)
    {
        return VerifyFromMetadataAsync("""
            using Ward;

            public static class Lookup
            {
                public static Option<int> Missing() => new None();
                public static Option<int> ByDefaultLiteral() => default;
                public static Option<int> ByDefaultExpression() => default(Option<int>);
                public static Option<int> ByConstructor() => new Option<int>();
            }
            """, PackageSources.WardTypesWithDefine, referenceAssembly);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public Task WD7003_EmptyPackageResultFromReferencedProject_Reports(bool referenceAssembly)
    {
        return VerifyFromMetadataAsync("""
            using Ward;

            public static class Lookup
            {
                public static Result<int, string> Empty() => {|WD7003:default|};
                public static Result<int, string> EmptyCtor() => {|WD7003:new Result<int, string>()|};
            }
            """, PackageSources.WardTypesWithDefine, referenceAssembly);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD7003", source, testContext.CancellationToken);
    }

    private Task VerifyFromMetadataAsync(string source, string librarySource, bool referenceAssembly)
    {
        return referenceAssembly
            ? WardFunctionalTestHost.VerifyRuleWithReferenceAssemblyAsync(
                "WD7003", source, librarySource, testContext.CancellationToken)
            : WardFunctionalTestHost.VerifyRuleWithReferencedAssemblyAsync(
                "WD7003", source, librarySource, testContext.CancellationToken);
    }
}
