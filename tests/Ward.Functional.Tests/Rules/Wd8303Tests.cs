using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8303Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8303_ReturnNullFromMethod_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static string{|WD8303:?|} Find(int key)
                               {
                                   if (key < 0)
                                       return {|WD8303:null|};

                                   return "found";
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ReturnDefaultLiteralAndDefaultOfType_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static string{|WD8303:?|} Literal(int key)
                               {
                                   if (key < 0)
                                       return {|WD8303:default|};

                                   return "found";
                               }

                               public static object{|WD8303:?|} Typed() => {|WD8303:default(object)|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ExpressionBodiedMethod_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static string{|WD8303:?|} Nothing() => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ExpressionAndBlockLambda_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Factories
                           {
                               public static System.Func<string{|WD8303:?|}> Expression() => () => {|WD8303:null|};

                               public static System.Func<int, string{|WD8303:?|}> Block() => key =>
                               {
                                   if (key < 0)
                                       return {|WD8303:default|};

                                   return "found";
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_LambdaInFieldInitializer_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Factories
                           {
                               public static readonly System.Func<string?> Empty = () => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_LocalFunction_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static int Length(string text)
                               {
                                   return Trimmed(text)?.Length ?? 0;

                                   static string{|WD8303:?|} Trimmed(string value)
                                   {
                                       if (value.Length == 0)
                                           return {|WD8303:null|};

                                       return value.Trim();
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullAndDefaultForNullableValueType_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int{|WD8303:?|} None() => {|WD8303:null|};

                               public static int{|WD8303:?|} Zero() => {|WD8303:default|};

                               public static int{|WD8303:?|} Typed() => {|WD8303:default(int?)|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_DefaultOfValueTypeConvertedToNullableOrReference_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int{|WD8303:?|} Lifted() => {|WD8303:default(int)|};

                               public static object Boxed() => {|WD8303:default(int)|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_DefaultForNonNullableValueType_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Numbers
                           {
                               public static int Zero() => default;

                               public static int Typed() => default(int);

                               public static System.DateTime Epoch(bool reset) => reset ? default : System.DateTime.UnixEpoch;

                               public static System.Func<int> Factory() => () => default;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_AsyncTaskOfReferenceTypeReturnsNull_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Loader
                           {
                               public static async System.Threading.Tasks.Task<string{|WD8303:?|}> Load(System.Threading.Tasks.Task<int> pending)
                               {
                                   if (await pending < 0)
                                       return {|WD8303:null|};

                                   return "loaded";
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_AsyncTaskOfIntReturnsDefault_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Loader
                           {
                               public static async System.Threading.Tasks.Task<int> Load(System.Threading.Tasks.Task<int> pending)
                               {
                                   if (await pending < 0)
                                       return default;

                                   return 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullInConditionalBranches_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Choice
                           {
                               public static string{|WD8303:?|} First(bool flag) => flag ? {|WD8303:null|} : "value";

                               public static string{|WD8303:?|} Second(bool flag)
                               {
                                   return flag ? "value" : {|WD8303:default|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullInSwitchExpressionArm_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Days
                           {
                               public static string{|WD8303:?|} Name(int day) => day switch
                               {
                                   0 => "Sunday",
                                   1 => {|WD8303:default|},
                                   _ => {|WD8303:null|}
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullOnRightSideOfCoalesce_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Fallback
                           {
                               public static string{|WD8303:?|} Pick(string? first, bool flag) => first ?? (flag ? "second" : {|WD8303:null|});

                               public static string{|WD8303:?|} Other(string? first) => first ?? {|WD8303:default|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_DefaultOfUnconstrainedTypeParameter_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Generic
                           {
                               public static T Typed<T>() => {|WD8303:default(T)|};

                               public static T{|WD8303:?|} Literal<T>() => {|WD8303:default|};

                               public static T{|WD8303:?|} Nullable<T>() where T : struct => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_DefaultOfStructConstrainedTypeParameter_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Generic
                           {
                               public static T Typed<T>() where T : struct => default(T);

                               public static T Literal<T>() where T : unmanaged => default;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullForgivingLiteralAndOperator_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Lies
                           {
                               public static string Never() => {|WD8303:null|}{|WD8303:!|};

                               public static string Also() => {|WD8303:default|}{|WD8303:!|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_CastNullReportsAtNullLiteral_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Casts
                           {
                               public static object{|WD8303:?|} Cast() => (string?){|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_YieldReturnNullForReferenceElement_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sequences
                           {
                               public static System.Collections.Generic.IEnumerable<string{|WD8303:?|}> Items()
                               {
                                   yield return "first";
                                   yield return {|WD8303:null|};
                                   yield return {|WD8303:default|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_YieldReturnDefaultForValueElement_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Sequences
                           {
                               public static System.Collections.Generic.IEnumerable<int> Items()
                               {
                                   yield return default;
                                   yield break;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_PropertyGetterAndOperatorCountAsMethods_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               public string? Label => {|WD8303:null|};

                               public string? Tag
                               {
                                   get { return {|WD8303:default|}; }
                               }

                               public static string{|WD8303:?|} operator +(Box left, Box right) => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullPointerCountsAsNull_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static unsafe class Pointers
                           {
                               public static int* Nowhere() => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_InTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public static class Inner
                               {
                                   public static string{|WD8303:?|} Nothing() => {|WD8303:null|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_UnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public static class Anywhere
                           {
                               public static string{|WD8303:?|} Nothing() => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static string? Nothing() => null;

                               public static string? Default() => default;

                               public static System.Func<string?> Factory() => () => null;

                               public static string? Choice(bool flag) => flag ? null : "value";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullUsedButNotReturned_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Checks
                           {
                               public static string Describe(string? text) => text is null ? "none" : text;

                               public static bool Missing(object? value) => value == null;

                               public static string Joined(string? text) => Or(text, null);

                               private static string Or(string? first, string? second) => first ?? second ?? "";

                               public static string Fallback(string? text) => text ?? "none";

                               public static int Length(string? text) => text?.Length ?? default;

                               public static System.Func<string, string> Identity() => value => value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_CompilerGeneratedRecordMembers_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed record Person(string Name, string? Nickname);

                           [Ward.FunctionalCore]
                           public abstract record Shape
                           {
                               public sealed record Circle(double Radius) : Shape;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_AnonymousMethod_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Factories
                           {
                               public static System.Func<string{|WD8303:?|}> Empty() => delegate { return {|WD8303:null|}; };

                               public static System.Func<int, object{|WD8303:?|}> Typed() => delegate (int key) { return key < 0 ? {|WD8303:default|} : key; };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_AsyncLambdaAndAsyncLocalFunction_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Loader
                           {
                               public static System.Func<System.Threading.Tasks.Task<string{|WD8303:?|}>> Lambda() => async () =>
                               {
                                   await System.Threading.Tasks.Task.Yield();
                                   return {|WD8303:null|};
                               };

                               public static System.Threading.Tasks.ValueTask<int{|WD8303:?|}> Local()
                               {
                                   return Inner();

                                   static async System.Threading.Tasks.ValueTask<int{|WD8303:?|}> Inner()
                                   {
                                       await System.Threading.Tasks.Task.Yield();
                                       return {|WD8303:default|};
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ExpressionTreeLambda_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Trees
                           {
                               public static System.Linq.Expressions.Expression<System.Func<string{|WD8303:?|}>> Empty() => () => {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_QuerySelectClauseIsALambda_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Queries
                           {
                               public static IEnumerable<string{|WD8303:?|}> Blanks(IEnumerable<string> words)
                                   => from word in words
                                      select word.Length == 0 ? {|WD8303:null|} : word;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_IndexerAndConversionOperators_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Box
                           {
                               public string? this[int index] => {|WD8303:null|};

                               public object? this[string key]
                               {
                                   get { return {|WD8303:default|}; }
                               }

                               public static implicit operator string{|WD8303:?|}(Box box) => {|WD8303:null|};

                               public static explicit operator int{|WD8303:?|}(Box box) => {|WD8303:default(int?)|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ExtensionBlockMembers_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class TextExtensions
                           {
                               extension(string text)
                               {
                                   public string? Blank => {|WD8303:null|};

                                   public string{|WD8303:?|} Head() => text.Length == 0 ? {|WD8303:default|} : text.Substring(0, 1);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_RecordStructInterfaceAndGenericTypeMembers_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public readonly record struct Point(int X, int Y)
                           {
                               public string{|WD8303:?|} Label() => {|WD8303:null|};
                           }

                           [Ward.FunctionalCore]
                           public static class Holder
                           {
                               public interface IShape
                               {
                                   string{|WD8303:?|} Name() => {|WD8303:null|};
                               }

                               public sealed class Box<T>
                               {
                                   public T{|WD8303:?|} Get() => {|WD8303:default|};

                                   public TOther{|WD8303:?|} Map<TOther>() where TOther : class => {|WD8303:null|};

                                   public TKey{|WD8303:?|} Key<TKey>() where TKey : notnull => {|WD8303:default(TKey)|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_PartialMethodAndPartialProperty_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed partial class Parts
                           {
                               public partial string{|WD8303:?|} Name();

                               public partial string{|WD8303:?|} Name() => {|WD8303:null|};

                               public partial string? Label { get; }

                               public partial string? Label => {|WD8303:default|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NestedConditionalsSwitchesAndParentheses_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Nested
                           {
                               public static string{|WD8303:?|} Deep(bool a, bool b, int c)
                                   => a
                                       ? (b ? ({|WD8303:null|}) : "x")
                                       : c switch
                                       {
                                           0 => b ? "y" : {|WD8303:default|},
                                           1 => (string?)"z" ?? {|WD8303:null|},
                                           _ => "w"
                                       };

                               public static string{|WD8303:?|} Parenthesized() { return ({|WD8303:null|}); }

                               public static string{|WD8303:?|} Trimmed(string? text) => text?.Trim() ?? {|WD8303:null|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_SpanOfQualifiedAliasedAndCastDefaults_Reports()
    {
        return VerifyAsync("""
                           using Text = System.String;

                           [Ward.FunctionalCore]
                           public static class Spans
                           {
                               public static string{|WD8303:?|} Global() => {|WD8303:default(global::System.String)|};

                               public static string{|WD8303:?|} Alias() => {|WD8303:default(Text)|};

                               public static System.Collections.Generic.List<int>{|WD8303:?|} Generic() => {|WD8303:default(System.Collections.Generic.List<int>?)|};

                               public static string{|WD8303:?|} CastDefault() => (string?){|WD8303:default|};

                               public static string{|WD8303:?|} Commented()
                               {
                                   return /* nothing */ {|WD8303:default /* type */ (
                                       string)|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_FunctionPointerAndVoidPointer_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static unsafe class Pointers
                           {
                               public static delegate*<int> NoFunction() => {|WD8303:null|};

                               public static void* NoAddress() => {|WD8303:default|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_AsyncIteratorAndNullableValueElements_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Streams
                           {
                               public static async System.Collections.Generic.IAsyncEnumerable<string{|WD8303:?|}> Names()
                               {
                                   await System.Threading.Tasks.Task.Yield();
                                   yield return {|WD8303:null|};
                               }

                               public static System.Collections.Generic.IEnumerable<int{|WD8303:?|}> Numbers()
                               {
                                   yield return {|WD8303:default|};
                               }

                               public static System.Collections.IEnumerable Untyped()
                               {
                                   yield return {|WD8303:null|};
                               }

                               public static async System.Threading.Tasks.Task<int{|WD8303:?|}> Missing(System.Threading.Tasks.Task<int> pending)
                               {
                                   await pending;
                                   return {|WD8303:null|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_DynamicAndNullableDisabledContext_Reports()
    {
        return VerifyAsync("""
                           #nullable disable
                           [Ward.FunctionalCore]
                           public static class Legacy
                           {
                               public static string Oblivious() => {|WD8303:null|};

                               public static dynamic Anything() => {|WD8303:default|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NestedLambdasReportOnlyInnermostNull_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Curried
                           {
                               public static System.Func<System.Func<System.Func<string{|WD8303:?|}>>> Make() => () => () => () => {|WD8303:null|};

                               public static System.Func<string{|WD8303:?|}> Pick(int day) => day switch
                               {
                                   0 => () => {|WD8303:default|},
                                   _ => static () => "x"
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_LambdasInInitializersAndPrimaryConstructorBase_Reports()
    {
        return VerifyAsync("""
                           public class Source(System.Func<string?> create)
                           {
                               public System.Func<string?> Create { get; } = create;
                           }

                           [Ward.FunctionalCore]
                           public sealed class Empty() : Source(() => {|WD8303:null|})
                           {
                               public System.Func<string?>[] All { get; } = [() => {|WD8303:default|}, static () => "x"];

                               public System.Func<int, string?> Lookup { get; init; } = key => key < 0 ? {|WD8303:null|} : "x";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_CoreStructAndCoreNestedInShell_Reports()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static string? Outside() => null;

                               [Ward.FunctionalCore]
                               public readonly struct Inside
                               {
                                   public static string{|WD8303:?|} Nothing() => {|WD8303:null|};
                               }

                               public static class Sibling
                               {
                                   public static string? Outside() => default;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ValueTypesWhoseDefaultHoldsNothing_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           public enum Color { Red, Green }

                           public readonly record struct Money(decimal Amount, string Currency);

                           [Ward.FunctionalCore]
                           public static class Values
                           {
                               public static Color First() => default;

                               public static Money Zero() => default(Money);

                               public static ImmutableArray<string> Nothing() => default;

                               public static System.ReadOnlySpan<char> Blank() => default;

                               public static KeyValuePair<string, string> Pair() => default;

                               public static System.Threading.Tasks.ValueTask<int> Ready() => default;

                               public static System.Func<Color> Factory() => () => default(Color);

                               public static T Struct<T>() where T : struct, System.Enum => default;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullHeldInLocalsInitializersAndArguments_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public sealed record Person(string Name, string? Nick = null)
                           {
                               public string? Alias { get; init; } = null;

                               public Person Forget() => this with { Nick = null, Alias = default };

                               public static Person Anonymous() => new("anonymous") { Alias = null };

                               public static string Describe(IEnumerable<string> names, string? fallback = null)
                               {
                                   string? found = null;
                                   foreach (var name in names)
                                       found ??= name;

                                   return found ?? fallback ?? "";
                               }

                               public static string Label(string? text) => text is null or "" ? "none" : $"{text}{null}";

                               public static bool IsMissing(string? text) => text == default;

                               public static System.Action Nothing() => () => { return; };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_GeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public static class Generated
                           {
                               public static string? Nothing() => null;

                               public static string? Default() => default;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullableMethodReturnWithoutBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public abstract partial class Shapes
                           {
                               public abstract string{|WD8303:?|} Name();

                               public abstract string? Label { get; }

                               [System.Runtime.InteropServices.DllImport("native")]
                               public static extern string{|WD8303:?|} Native();

                               partial void Hook();

                               public delegate string? Factory();

                               public interface IShape
                               {
                                   string{|WD8303:?|} Name();

                                   static abstract string{|WD8303:?|} Create();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullAssignedInReturnedExpression_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Assignments
                           {
                               public static string{|WD8303:?|} Coalesce(string? text) => text ??= {|WD8303:null|};

                               public static string{|WD8303:?|} Simple(string? text)
                               {
                                   return text = {|WD8303:default|};
                               }

                               public static string Kept(string? text) => text ??= "none";
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NewNullableValueTypeReportsOnlyReturnAnnotation_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Probe
                           {
                               public static int{|WD8303:?|} Created() => new int?();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ConstantHoldingNullReportsOnlyReturnAnnotation_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Probe
                           {
                               private const string? Nothing = null;

                               public static string{|WD8303:?|} Named() => Nothing;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_ReturnsInsideStatementsAndConstructorLocalFunctions_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Statements : Statements.IShape
                           {
                               public interface IShape
                               {
                                   string? Name { get; }

                                   string{|WD8303:?|} Describe();
                               }

                               static Statements()
                               {
                                   _ = Local();

                                   static string{|WD8303:?|} Local() => {|WD8303:null|};
                               }

                               string? IShape.Name => {|WD8303:null|};

                               string{|WD8303:?|} IShape.Describe() => {|WD8303:default|};

                               public static string{|WD8303:?|} Day(int day)
                               {
                                   switch (day)
                                   {
                                       case 0:
                                           return {|WD8303:null|};
                                   }

                                   try
                                   {
                                       if (day > 6)
                                           return {|WD8303:default|};
                                   }
                                   finally
                                   {
                                       _ = day;
                                   }

                                   return "weekday";
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullableTupleElementsAndTypeArguments_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static (string{|WD8303:?|} Name, ImmutableArray<(object{|WD8303:?|} Tag, int{|WD8303:?|} Count)> Data)[] Make()
                                   => [(null, [(null, null)])];

                               public static int Find()
                               {
                                   return Local().Count ?? 0;

                                   static (string{|WD8303:?|} Name, int{|WD8303:?|} Count) Local() => default;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullableReturnThroughLocalOrOtherMember_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static string{|WD8303:?|} Find(bool found)
                               {
                                   string? name = null;
                                   if (found) name = "found";
                                   return name;
                               }

                               public static ImmutableArray<string{|WD8303:?|}> Slots() => [null, default, "x"];

                               public static string{|WD8303:?|} First(IEnumerable<string> names) => names.FirstOrDefault();

                               public static string{|WD8303:?|} Cast(object value) => value as string;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullForgivingOutsideReturnAndNullableReturnInUnionBody_Reports()
    {
        return VerifyAsync("""
                           #nullable enable
                           [Ward.FunctionalCore]
                           public union Choice(int, string)
                           {
                               public string{|WD8303:?|} Pick(string? input) => input;

                               public int Length(string? text)
                               {
                                   var exact = text{|WD8303:!|};
                                   return exact.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullableNonReturnPositionsAndLogicalNot_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           [Ward.FunctionalCore]
                           public sealed class Checker
                           {
                               private readonly string? _fallback;

                               public Checker(string? fallback) => _fallback = fallback;

                               public string? Fallback => _fallback;

                               public delegate string? Read();

                               public static bool Invert(bool value) => !value;

                               public string Value(string? text)
                               {
                                   string? local = text;
                                   return local ?? Fallback ?? "";
                               }
                           }

                           public static class Shell
                           {
                               public static string? Unchecked(string? text) => text!;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8303_NullForgivingInTypeAndMethodAttributes_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public sealed class NoteAttribute(string message) : Attribute
                           {
                               public string Message { get; } = message;
                           }

                           [Ward.FunctionalCore]
                           [Note(null{|WD8303:!|})]
                           public sealed class Core
                           {
                               [Note(null{|WD8303:!|})]
                               public static int Size() => 1;
                           }

                           [Note(null!)]
                           public sealed class Shell;
                           """);
    }

    [TestMethod]
    public Task WD8303_NullableThatAReturnedDelegateOrInterfaceTakes_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Combinators
                           {
                               public static Func<string?, int> Measure() => static text => text is null ? 0 : text.Length;

                               public static IComparer<string?> Order() => StringComparer.Ordinal;

                               public static Func<int?, IReadOnlyList<string>> Nested() => static number => [];

                               public static Func<string?, string{|WD8303:?|}> Echo() => static text => text;

                               // The function that is passed in takes the null, so the returned one gives it.
                               public static Func<Func<string{|WD8303:?|}, int>, int> Callback() => static use => use("");

                               public static Func<string?, int>{|WD8303:?|} Missing() => static text => 0;
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8303", source, testContext.CancellationToken);
    }
}