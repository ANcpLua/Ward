using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8107Tests(TestContext testContext)
{
    [TestMethod]
    public Task WD8107_PointerTypesAndWritesThroughPointer_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               public static {|WD8107:unsafe|} int Write({|WD8107:int*|} target)
                               {
                                   *target = 42;
                                   target[0] = 42;
                                   return *target;
                               }

                               public static {|WD8107:unsafe|} bool Empty()
                               {
                                   {|WD8107:int*|} address = null;
                                   return address == null;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_FunctionPointerType_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               public static {|WD8107:unsafe|} int Call({|WD8107:delegate* managed<int, int>|} callback)
                                   => callback(1);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_AddressOf_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               public static {|WD8107:unsafe|} int Read(int value) => *({|WD8107:&|}value);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_PreviewPointerAndUnsafeExpressionOutsideUnsafeBlock_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleWithMemorySafetyPreviewAsync("WD8107", """
            [Ward.FunctionalCore]
            public static class Core
            {
                public static bool Empty()
                {
                    {|WD8107:int*|} address = null;
                    return address == null;
                }

                public static int Read(int value) => {|WD8107:unsafe|}(*{|WD8107:&|}value);
            }
            """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8107_FixedStatementAndUnsafeBlock_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               public static int Change(int[] values)
                               {
                                   {|WD8107:unsafe|} {
                                       {|WD8107:fixed|} ({|WD8107:int*|} first = values)
                                           first[0] = 7;
                                   }

                                   return values.Length;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_UnsafeModifiersOnTypeAndDeclarations_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public {|WD8107:unsafe|} sealed class Core
                           {
                               private {|WD8107:unsafe|} readonly {|WD8107:int*|} pointer = null;

                               private {|WD8107:unsafe|} int Identity(int value) => value;

                               private {|WD8107:unsafe|} int Value => Identity(1);

                               private {|WD8107:unsafe|} delegate int Operation(int value);

                               public bool Read()
                               {
                                   {|WD8107:unsafe|} int Number() => Value;
                                   Operation read = Identity;
                                   return Number() == read(2) && pointer == null;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_UnionMemberSyntaxReportsOnce_Reports()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public union Count(int, string)
                           {
                               public static {|WD8107:unsafe|} int Read(int value) => *{|WD8107:&|}value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_BitwiseAndLogicalOperatorsAndSafeRef_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               public static int Read(int[] values, bool left, bool right)
                               {
                                   if (values.Length == 0) return 0;
                                   ref readonly var first = ref values[0];
                                   ReadOnlySpan<int> span = values;
                                   return (left && right ? first : span.Length) & 1;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_OutsideCore_NoReport()
    {
        return VerifyAsync("""
                           public static unsafe class Shell
                           {
                               public static int Read(int* value) => *value;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8107_GeneratedMember_NoReport()
    {
        return VerifyAsync("""
                           [Ward.FunctionalCore]
                           public static class Core
                           {
                               [System.CodeDom.Compiler.GeneratedCode("tool", "1.0")]
                               public static unsafe int Read(int* value) => *value;
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8107", source, testContext.CancellationToken);
    }
}
