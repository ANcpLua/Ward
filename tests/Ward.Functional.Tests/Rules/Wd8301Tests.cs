using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8301Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8301_ThrowStatementInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pricing
                           {
                               public static int Half(int value)
                               {
                                   if (value < 0)
                                       {|WD8301:throw|} new System.ArgumentOutOfRangeException(nameof(value));

                                   return value / 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowExpressionInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Names
                           {
                               public static string Required(string? name)
                                   => name ?? {|WD8301:throw|} new System.ArgumentNullException(nameof(name));
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ExpressionBodiedMemberThatOnlyThrows_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Later
                           {
                               public static int Pending() => {|WD8301:throw|} new System.NotImplementedException();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_RethrowInCatch_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Retry
                           {
                               public static int Run(System.Func<int> work)
                               {
                                   try
                                   {
                                       return work();
                                   }
                                   catch (System.InvalidOperationException)
                                   {
                                       {|WD8301:throw|};
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInSwitchExpressionArm_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Days
                           {
                               public static string Name(int day) => day switch
                               {
                                   0 => "Sunday",
                                   1 => "Monday",
                                   _ => {|WD8301:throw|} new System.ArgumentOutOfRangeException(nameof(day))
                               };
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInLambdaAndLocalFunctionInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Closures
                           {
                               public static System.Func<int> Lambda() => () => {|WD8301:throw|} new System.InvalidOperationException();

                               public static int Local()
                               {
                                   return Fail();

                                   static int Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInPropertyAndFieldInitializerInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Settings
                           {
                               private static readonly string? Raw = System.Environment.GetEnvironmentVariable("FP");

                               public static readonly string Value = Raw ?? {|WD8301:throw|} new System.InvalidOperationException();

                               public string Name
                               {
                                   get => {|WD8301:throw|} new System.NotSupportedException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInTypeNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Outer
                           {
                               public static class Inner
                               {
                                   public static void Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public static class Anywhere
                           {
                               public static void Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static class Shell
                           {
                               public static void Fail() => throw new System.InvalidOperationException();

                               public static int Half(int value)
                               {
                                   if (value < 0)
                                       throw new System.ArgumentOutOfRangeException(nameof(value));

                                   return value / 2;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ExceptionCreatedAndReturnedInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Errors
                           {
                               public static System.Exception Describe(string message) => new System.InvalidOperationException(message);

                               public static System.Exception? Find(bool failed)
                                   => failed ? new System.TimeoutException() : null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_TryCatchWithoutThrowInCore_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Safe
                           {
                               public static int ParseOrZero(string text)
                               {
                                   try
                                   {
                                       return int.Parse(text);
                                   }
                                   catch (System.FormatException)
                                   {
                                       return 0;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInUnionBodyNestedInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static Pet Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInTopLevelUnionUnderAssemblyCoreReportsOnce_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           namespace Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static Pet Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInClassNestedInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           public record Cat;
                           public record Dog;

                           public union Pet(Cat, Dog)
                           {
                               public static class Helpers
                               {
                                   public static int Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_SeveralThrowsInUnionBodyInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static Pet Fail() => {|WD8301:throw|} new System.InvalidOperationException();

                                   public static string Name(string? name) => name ?? {|WD8301:throw|} new System.ArgumentNullException(nameof(name));

                                   public static int Retry(System.Func<int> work)
                                   {
                                       try
                                       {
                                           return work();
                                       }
                                       catch (System.InvalidOperationException)
                                       {
                                           {|WD8301:throw|};
                                       }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInUnionBodyOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           namespace Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static Pet Fail() => throw new System.InvalidOperationException();
                               }

                               public static class Shell
                               {
                                   public record Fish;
                                   public record Bird;

                                   public union Animal(Fish, Bird)
                                   {
                                       public static Animal Fail() => throw new System.InvalidOperationException();
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInCoreClassNestedInUnionOutsideCore_Reports()
    {
        return VerifyAsync("""
                           public record Cat;
                           public record Dog;

                           public union Pet(Cat, Dog)
                           {
                               public static Pet Loud() => throw new System.InvalidOperationException();

                               [Ward.FunctionalCore]
                               public static class Rules
                               {
                                   public static int Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInPrimaryConstructorBaseArgumentInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Shapes
                           {
                               public abstract record Named(string Name);

                               public sealed record Circle(string? Label) : Named(Label ?? {|WD8301:throw|} new System.ArgumentNullException(nameof(Label)));
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowStatementInConstructorAccessorAndOperatorInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public sealed class Money
                           {
                               public Money(int cents)
                               {
                                   if (cents < 0)
                                       {|WD8301:throw|} new System.ArgumentOutOfRangeException(nameof(cents));

                                   Cents = cents;
                               }

                               public int Cents { get; }

                               public static int Rate
                               {
                                   get { {|WD8301:throw|} new System.NotSupportedException(); }
                               }

                               public static Money operator +(Money left, Money right)
                               {
                                   {|WD8301:throw|} new System.NotSupportedException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInPropertyInitializerAndLambdaInFieldInitializerInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Defaults
                           {
                               private static int? Seed() => null;

                               public static int Start { get; } = Seed() ?? {|WD8301:throw|} new System.InvalidOperationException();

                               public static readonly System.Func<int> Fail = () => {|WD8301:throw|} new System.InvalidOperationException();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInClassPrimaryConstructorBaseArgumentInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Shapes
                           {
                               public class B(int x)
                               {
                                   public int X => x;
                               }

                               public sealed class D(int x) : B(x > 0 ? x : {|WD8301:throw|} new System.InvalidOperationException());
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInThisAndBaseConstructorInitializerInCore_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Shapes
                           {
                               public class B(int x)
                               {
                                   public int X => x;
                               }

                               public sealed class E : B
                               {
                                   public E(int x) : base(x > 0 ? x : {|WD8301:throw|} new System.ArgumentOutOfRangeException(nameof(x))) { }

                                   public E(string text) : this(text.Length > 0 ? text.Length : {|WD8301:throw|} new System.ArgumentException(nameof(text))) { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInTopLevelStatementsUnderAssemblyLevelCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           {|CS8805:int? seed = null;|}
                           if (seed is null)
                               {|WD8301:throw|} new System.InvalidOperationException();
                           System.Func<int> fail = () => {|WD8301:throw|} new System.InvalidOperationException();
                           static int Local() => {|WD8301:throw|} new System.InvalidOperationException();

                           public record Cat;
                           public record Dog;

                           public union Pet(Cat, Dog)
                           {
                               public static Pet Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowStatementInMethodConstructorAccessorAndOperatorInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   private Pet(int lives) : this(new Cat())
                                   {
                                       if (lives < 0)
                                           {|WD8301:throw|} new System.ArgumentOutOfRangeException(nameof(lives));
                                   }

                                   public static Pet Pick(int index)
                                   {
                                       if (index < 0)
                                           {|WD8301:throw|} new System.ArgumentOutOfRangeException(nameof(index));

                                       return new Pet(new Cat());
                                   }

                                   public static int Count
                                   {
                                       get { {|WD8301:throw|} new System.NotSupportedException(); }
                                   }

                                   public static Pet operator +(Pet left, Pet right)
                                   {
                                       {|WD8301:throw|} new System.NotSupportedException();
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInLocalFunctionAndLambdaInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static System.Func<Pet> Lambda() => () => {|WD8301:throw|} new System.InvalidOperationException();

                                   public static Pet Local()
                                   {
                                       return Fail();

                                       static Pet Fail()
                                       {
                                           {|WD8301:throw|} new System.InvalidOperationException();
                                       }
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInInitializersInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   private static int? Seed() => null;

                                   public static readonly int Lives = Seed() ?? {|WD8301:throw|} new System.InvalidOperationException();

                                   public static int Legs { get; } = Seed() ?? {|WD8301:throw|} new System.InvalidOperationException();

                                   public static readonly System.Func<int> Fail = () => {|WD8301:throw|} new System.InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInPrimaryConstructorBaseArgumentInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public class B(int x)
                                   {
                                       public int X => x;
                                   }

                                   public sealed class D(int x) : B(x > 0 ? x : {|WD8301:throw|} new System.InvalidOperationException());

                                   public abstract record Named(string Name);

                                   public sealed record Tag(string? Label) : Named(Label ?? {|WD8301:throw|} new System.ArgumentNullException(nameof(Label)));
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInThisConstructorInitializerInUnionBody_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   private Pet(string name) : this(name.Length > 0 ? new Cat() : {|WD8301:throw|} new System.ArgumentException(nameof(name))) { }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInUnionNestedInUnionBodyInCore_Reports()
    {
        return VerifyAsync("""
                           [assembly: Ward.FunctionalCore]

                           namespace Zoo
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public union Inner(Cat, Dog)
                                   {
                                       public static Inner Fail() => {|WD8301:throw|} new System.InvalidOperationException();
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowInInitializersAndBaseArgumentsInUnionBodyOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           namespace Zoo
                           {
                               [Ward.FunctionalCore]
                               public static class Rules
                               {
                                   public static int Zero() => 0;
                               }

                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   private static int? Seed() => null;

                                   public static readonly int Lives = Seed() ?? throw new System.InvalidOperationException();

                                   public static int Legs { get; } = Seed() ?? throw new System.InvalidOperationException();

                                   private Pet(string name) : this(name.Length > 0 ? new Cat() : throw new System.ArgumentException(nameof(name))) { }

                                   public class B(int x)
                                   {
                                       public int X => x;
                                   }

                                   public sealed class D(int x) : B(x > 0 ? x : throw new System.InvalidOperationException());
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_FrameworkThrowHelpersInCore_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Guard
                           {
                               public static int Positive(int value)
                               {
                                   ArgumentOutOfRangeException.{|WD8301:ThrowIfNegativeOrZero|}(value);
                                   ArgumentOutOfRangeException.{|WD8301:ThrowIfGreaterThan|}<int>(value, 10);
                                   System.ArgumentOutOfRangeException.{|WD8301:ThrowIfEqual|}(value, 3);
                                   return value;
                               }

                               public static string Named(string? name)
                               {
                                   ArgumentNullException.{|WD8301:ThrowIfNull|}(name);
                                   ArgumentException.{|WD8301:ThrowIfNullOrWhiteSpace|}(name);
                                   global::System.ArgumentException.{|WD8301:ThrowIfNullOrEmpty|}(name);
                                   return name;
                               }

                               public static int Disposed(bool gone, object owner)
                               {
                                   ObjectDisposedException.{|WD8301:ThrowIf|}(gone, owner);
                                   return 1;
                               }

                               public static int Inherited(string text)
                               {
                                   ArgumentNullException.{|WD8301:ThrowIfNullOrEmpty|}(text);
                                   return text.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowHelperThroughUsingStaticLambdaAndLocalFunction_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using static System.ArgumentNullException;

                           [Ward.FunctionalCore]
                           public static class Guard
                           {
                               public static string Named(string? name)
                               {
                                   {|WD8301:ThrowIfNull|}(name);
                                   return name;
                               }

                               public static Func<int, int> Check() => n =>
                               {
                                   ArgumentOutOfRangeException.{|WD8301:ThrowIfNegative|}(n);
                                   return Local(n);

                                   int Local(int m)
                                   {
                                       ArgumentOutOfRangeException.{|WD8301:ThrowIfZero|}(m);
                                       return m;
                                   }
                               };

                               public static int Initialized { get; } = Make(1);

                               private static int Make(int n)
                               {
                                   ArgumentOutOfRangeException.{|WD8301:ThrowIfNegative|}(n);
                                   return n;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_StaticThrowHelperOnUserExceptionType_Reports()
    {
        return VerifyAsync("""
                           using System;

                           public sealed class NotFoundException(string message) : InvalidOperationException(message)
                           {
                               public static void Throw(string what) => throw new NotFoundException(what);

                               public static void ThrowIfMissing(object? value, string what)
                               {
                                   if (value is null)
                                       throw new NotFoundException(what);
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static object Find(object? value)
                               {
                                   NotFoundException.{|WD8301:ThrowIfMissing|}(value, "value");
                                   if (value is string)
                                       NotFoundException.{|WD8301:Throw|}("text");
                                   return value!;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowHelperInUnionBodyInCoreReportedOnce_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Pets
                           {
                               public record Cat;
                               public record Dog;

                               public union Pet(Cat, Dog)
                               {
                                   public static Pet Make(Cat? cat)
                                   {
                                       System.ArgumentNullException.{|WD8301:ThrowIfNull|}(cat);
                                       return cat;
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowHelpersOutOfScope_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Threading;

                           public static class ShellGuard
                           {
                               public static T Fail<T>(string message) => throw new InvalidOperationException(message);

                               public static void ThrowIfNegative(int value)
                               {
                                   if (value < 0)
                                       throw new ArgumentOutOfRangeException(nameof(value));
                               }
                           }

                           public sealed class RichException(string message) : Exception(message)
                           {
                               public void ThrowAgain() => throw this;
                           }

                           [Ward.FunctionalCore]
                           public static class Uses
                           {
                               public static int Cancel(CancellationToken ct)
                               {
                                   ct.ThrowIfCancellationRequested();
                                   return 1;
                               }

                               public static int Helper(int v)
                               {
                                   ShellGuard.ThrowIfNegative(v);
                                   return v < 0 ? ShellGuard.Fail<int>("negative") : v;
                               }

                               public static int Instance(RichException e)
                               {
                                   e.ThrowAgain();
                                   return 1;
                               }

                               public static int Marshalled(int hr)
                               {
                                   System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
                                   return hr;
                               }

                               public static Action<object?, string?> Group() => ArgumentNullException.ThrowIfNull;

                               public static string Name() => nameof(ArgumentNullException.ThrowIfNull);

                               public static Exception Make() => new ArgumentNullException("x");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_ThrowHelperOutsideCoreAndInGeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           public static class Shell
                           {
                               public static string Named(string? name)
                               {
                                   System.ArgumentNullException.ThrowIfNull(name);
                                   return name;
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class Generated
                           {
                               public static int Positive(int value)
                               {
                                   System.ArgumentOutOfRangeException.ThrowIfNegative(value);
                                   return value;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_DoesNotReturnAnnotationOnStaticInstanceAndLocalMethods_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Diagnostics.CodeAnalysis;
                           using System.Runtime.ExceptionServices;

                           public sealed class Validator
                           {
                               [DoesNotReturn]
                               public static void Fail() => throw new InvalidOperationException();

                               [DoesNotReturn]
                               public void Reject<T>() => throw new InvalidOperationException();
                           }

                           [Ward.FunctionalCore]
                           public static class Domain
                           {
                               public static int Validate(Validator? validator, Exception error, int choice)
                               {
                                   switch (choice)
                                   {
                                       case 0: Validator.{|WD8301:Fail|}(); break;
                                       case 1: validator?.{|WD8301:Reject|}<int>(); break;
                                       case 2: ExceptionDispatchInfo.{|WD8301:Throw|}(error); break;
                                       case 3: ExceptionDispatchInfo.Capture(error).{|WD8301:Throw|}(); break;
                                       case 4: System.Diagnostics.Debug.{|WD8301:Fail|}("x"); break;
                                       default: {|WD8301:Abort|}(); break;
                                   }

                                   return choice;

                                   [DoesNotReturn]
                                   static void Abort() => {|WD8301:throw|} new InvalidOperationException();
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8301_DoesNotReturnMethodGroupLookalikeAndOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Diagnostics.CodeAnalysis;

                           namespace Local
                           {
                               public sealed class DoesNotReturnAttribute : Attribute;
                           }

                           public static class Helpers
                           {
                               [DoesNotReturn]
                               public static void Fail() => throw new Exception();

                               [Local.DoesNotReturn]
                               public static int Finish() => 1;

                               public static int Outside()
                               {
                                   Fail();
                                   return 0;
                               }
                           }

                           [Ward.FunctionalCore]
                           public static class Domain
                           {
                               public static Action Failure() => Helpers.Fail;

                               public static int Finish() => Helpers.Finish();
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8301", source, testContext.CancellationToken);
    }
}
