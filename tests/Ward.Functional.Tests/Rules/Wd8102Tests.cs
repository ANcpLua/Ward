using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ward.Functional.Tests.Rules;

[TestClass]
public sealed class Wd8102Tests(TestContext testContext)
{
    [TestMethod]
    [DataRow("DateTime.{|WD8102:Now|}")]
    [DataRow("System.DateTime.{|WD8102:UtcNow|}")]
    [DataRow("global::System.DateTime.{|WD8102:Today|}")]
    [DataRow("DateTimeOffset.{|WD8102:Now|}")]
    [DataRow("DateTimeOffset.{|WD8102:UtcNow|}")]
    [DataRow("TimeZoneInfo.{|WD8102:Local|}")]
    [DataRow("TimeZoneInfo.{|WD8102:FindSystemTimeZoneById|}(zone)")]
    [DataRow("TimeZoneInfo.{|WD8102:TryFindSystemTimeZoneById|}(zone, out _)")]
    [DataRow("TimeZoneInfo.{|WD8102:GetSystemTimeZones|}()")]
    [DataRow("date.{|WD8102:ToLocalTime|}()")]
    [DataRow("date.{|WD8102:ToUniversalTime|}()")]
    [DataRow("offset.{|WD8102:ToLocalTime|}()")]
    [DataRow("offset.{|WD8102:LocalDateTime|}")]
    [DataRow("Guid.{|WD8102:NewGuid|}()")]
    [DataRow("Guid.{|WD8102:CreateVersion7|}()")]
    [DataRow("Guid.{|WD8102:CreateVersion7|}(offset)")]
    [DataRow("CultureInfo.{|WD8102:CurrentCulture|}")]
    [DataRow("CultureInfo.{|WD8102:CurrentUICulture|}")]
    [DataRow("CultureInfo.{|WD8102:DefaultThreadCurrentCulture|}")]
    [DataRow("CultureInfo.{|WD8102:DefaultThreadCurrentUICulture|}")]
    [DataRow("CultureInfo.{|WD8102:InstalledUICulture|}")]
    [DataRow("RegionInfo.{|WD8102:CurrentRegion|}")]
    [DataRow("NumberFormatInfo.{|WD8102:CurrentInfo|}")]
    [DataRow("DateTimeFormatInfo.{|WD8102:CurrentInfo|}")]
    [DataRow("StringComparer.{|WD8102:CurrentCulture|}")]
    [DataRow("StringComparer.{|WD8102:CurrentCultureIgnoreCase|}")]
    [DataRow("StringComparison.{|WD8102:CurrentCulture|}")]
    [DataRow("StringComparison.{|WD8102:CurrentCultureIgnoreCase|}")]
    [DataRow("char.{|WD8102:ToUpper|}(letter)")]
    [DataRow("char.{|WD8102:ToLower|}(letter)")]
    public Task WD8102_HiddenPlatformMember_Reports(string expression)
    {
        return VerifyAsync($$"""
                             using System;
                             using System.Globalization;

                             [Ward.FunctionalCore]
                             public static class Sample
                             {
                                 public static object Test(DateTime date, DateTimeOffset offset, string zone, char letter) => {{expression}};
                             }
                             """);
    }

    [TestMethod]
    public Task WD8102_HiddenMembersThroughAliasesStaticImportsAndMethodGroups_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using Clock = System.DateTimeOffset;
                           using static System.DateTime;

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               public static DateTime Reading() => {|WD8102:Now|};
                               public static DateTimeOffset Other() => Clock.{|WD8102:UtcNow|};
                               public static Func<Guid> Next() => Guid.{|WD8102:NewGuid|};
                               public static Func<Guid> Version7() => Guid.{|WD8102:CreateVersion7|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashCodeMethodsInCore_Reports()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Book(int pages)
                           {
                               public int GetHashCode(int seed) => pages + seed;
                           }

                           [Ward.FunctionalCore]
                           public static class Shards
                           {
                               public static int Run(Book book, object key)
                               {
                                   var hash = new HashCode();
                                   hash.{|WD8102:Add|}(key);
                                   return hash.{|WD8102:ToHashCode|}() + book.{|WD8102:GetHashCode|}(1)
                                       + key.{|WD8102:GetHashCode|}() + HashCode.{|WD8102:Combine|}(key, 10);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashingInsideGetHashCodeOverride_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public sealed class Book(string title)
                           {
                               public override int GetHashCode()
                               {
                                   var hash = new HashCode();
                                   hash.Add(title.GetHashCode());
                                   return HashCode.Combine(hash.ToHashCode(), title.Length);
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_PureMutableStaticFieldsAndProperties_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8102", """
            using Trusted;

            namespace Trusted
            {
                public static class Global
                {
                    public static int Count;
                    public static int Last { get; set; }
                }
            }

            [Ward.FunctionalCore]
            public static class Sample
            {
                public static int Read() => Global.{|WD8102:Count|} + Global.{|WD8102:Last|};
                public static int Update(int n)
                {
                    Global.{|WD8102:Count|} += n;
                    return Global.{|WD8102:Last|} = n;
                }
            }
            """, "is_global = true\nward_pure_apis = Trusted", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8102_ConstantsReadonlyStateAndInstanceMembers_NoReport()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8102", """
            using Trusted;

            namespace Trusted
            {
                public sealed class Value
                {
                    public const int Constant = 1;
                    public static readonly int ReadOnly = 2;
                    public static int Getter { get; } = 3;
                    public int Instance { get; set; }
                }
            }

            [Ward.FunctionalCore]
            public static class Sample
            {
                public static int Evaluate(Value value) => Value.Constant + Value.ReadOnly + Value.Getter + value.Instance;
            }
            """, "is_global = true\nward_pure_apis = Trusted", testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8102_ShellMembersBelongToWD8801_NoReport()
    {
        return VerifyAsync("""
                           using System;

                           public static class Edge
                           {
                               public static int State { get; set; }
                           }

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               public static int Next(Random random) => random.Next() + Environment.ProcessorCount + Edge.State;
                               public static DateTimeOffset Utc(TimeProvider provider) => provider.GetUtcNow();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_DeterministicLookalikeNameofAndOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           public static class Outside
                           {
                               public static DateTime Read() => System.DateTime.Now;
                           }

                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               public static string Name => nameof(System.DateTime.Now);
                               public static DateTimeOffset Deterministic(DateTimeOffset date, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(date, zone);
                               public static TimeZoneInfo Utc => TimeZoneInfo.Utc;
                               public static CultureInfo Culture => CultureInfo.InvariantCulture;
                               public static StringComparer Comparer => StringComparer.Ordinal;
                               public static Guid Id => Guid.Empty;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HiddenInputsInNestedAndLocalFunctions_Reports()
    {
        return VerifyAsync("""
                           using System;
                           [assembly: Ward.FunctionalCore]

                           public static class Outer
                           {
                               public static class Inner
                               {
                                   public static Func<DateTime> Clock()
                                   {
                                       DateTime Read() => DateTime.{|WD8102:Now|};
                                       return () => DateTime.{|WD8102:Today|} > Read() ? DateTime.MinValue : Read();
                                   }
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_GeneratedCode_NoReport()
    {
        return VerifyAsync("""
                           // <auto-generated/>
                           [Ward.FunctionalCore]
                           public static class Sample
                           {
                               public static System.DateTime Clock() => System.DateTime.UtcNow;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HiddenTableRows_Reports()
    {
        // C1 to C5 and C7 of the 2026-11-28 review: members whose result follows the local time zone, the machine's
        // time-zone database or the processor, without naming them.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Clock
                           {
                               public static DateTimeOffset WithOffset(DateTime time) => new {|WD8102:DateTimeOffset|}(time);

                               public static DateTimeOffset Converted(DateTime time) => {|WD8102:time|};

                               public static bool IsSummerTime(DateTime time) => time.{|WD8102:IsDaylightSavingTime|}();

                               public static DateTime ToUtc(DateTime time) => TimeZoneInfo.{|WD8102:ConvertTimeToUtc|}(time);

                               public static DateTime InVienna(DateTime time) => TimeZoneInfo.{|WD8102:ConvertTimeBySystemTimeZoneId|}(time, "Europe/Vienna");

                               public static DateTime InZone(DateTime time, TimeZoneInfo zone) => TimeZoneInfo.{|WD8102:ConvertTime|}(time, zone);

                               public static bool LowByteFirst() => BitConverter.{|WD8102:IsLittleEndian|};

                               public static string Shared(string text) => string.{|WD8102:Intern|}(text);

                               public static string Joined(int[] values) => string.{|WD8102:Join|}(",", values);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_CultureThatWD8106Reports_NoReport()
    {
        // These calls have an overload with an IFormatProvider or a StringComparison; WD8106 reports them.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Text
                           {
                               public static int Number(string text) => int.Parse(text);

                               public static string Upper(string text) => text.ToUpper();

                               public static bool Starts(string text) => text.StartsWith("a");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_ValueHashCodesAndInvariantMembers_NoReport()
    {
        // The member table classes the hash codes of int, Guid and DateTime as total: they are computed from the value.
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Values
                           {
                               public static int Hash(int number, Guid id, DateTime day) => number.GetHashCode() ^ id.GetHashCode() ^ day.GetHashCode();

                               public static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

                               public static char Upper(char letter) => char.ToUpperInvariant(letter);

                               public static char Lower(char letter) => char.ToLowerInvariant(letter);

                               public static char Cultured(char letter) => char.ToUpper(letter, CultureInfo.InvariantCulture);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UriFromAConstantAddress_NoReport()
    {
        // Shared/ConstantMembers.cs runs the Uri constructor on an ASCII address with a built-in scheme other than file:
        // the result reads no platform path rules and no registered parser, so neither hidden input applies.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Links
                           {
                               public static Uri Home() => new Uri("https://example.com/docs");

                               public static Uri Relative() => new Uri("docs/index.html", UriKind.Relative);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UriWhoseParsingDependsOnThePlatform_Reports()
    {
        // A leading slash is a file path on Unix and an error on Windows; a custom scheme can be registered; a
        // non-ASCII host goes through the platform's IDN mapping; text from a parameter can be any of these.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Links
                           {
                               public static Uri Given(string text) => new {|WD8102:Uri|}(text);

                               public static Uri Path() => new {|WD8102:Uri|}("/etc/hosts");

                               public static Uri Custom() => new {|WD8102:Uri|}("myapp://open");

                               public static Uri International() => new {|WD8102:Uri|}("https://bücher.example");
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UriFromABaseAndRelativeText_Reports()
    {
        // The text of new Uri(baseUri, relativeUri) can be an absolute address of its own, and its scheme's parser comes
        // from the process-wide UriParser registry. Measured 2026-12-04 with SDK 11.0.100 on linux-x64 and osx-arm64:
        // with a parser registered for probe-reg (DontCompressPath | NoFragment), "probe-reg://h/a/../b#frag" became
        // probe-reg://h/a/../b%23frag; the same text under an unregistered scheme became probe-unreg://h/b#frag.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Links
                           {
                               public static Uri Resolve(Uri site, string path) => new {|WD8102:Uri|}(site, path);

                               public static Uri ResolveUnescaped(Uri site, string path) => new {|WD8102:Uri|}(site, path, true);

                               public static Uri ResolveTargetTyped(Uri site, string path)
                               {
                                   Uri page = {|WD8102:new|}(site, path);
                                   return page;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UriFromABaseAndAParsedUri_Reports()
    {
        // new Uri(baseUri, relativeUri) over two Uri values combines them with the parser of the base's scheme, which
        // comes from the process-wide UriParser registry. Measured 2026-12-04 with SDK 11.0.100 on osx-arm64
        // (MemberTableRuntimeTests): the relative Uri "../c/./d#f" on a base whose scheme has a registered parser
        // (NoFragment) gave .../a/c/d%23f, on an unregistered scheme .../a/c/d#f. The audit's probe of the same day had
        // used an absolute second Uri, which comes back as it is. WD8302 reports the constructor as partial as well.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Links
                           {
                               public static Uri Resolve(Uri site, Uri path) => new {|WD8102:Uri|}(site, path);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UntypedSortAndSearchWithTheDefaultComparer_Reports()
    {
        // Without a comparer, or with a null one, Array and ArrayList order their elements with
        // System.Collections.Comparer.Default, which compares text by the culture that was current when the process
        // first used it. Measured 2026-12-04 with SDK 11.0.100 on linux-x64 and osx-arm64, one process per culture:
        // "z", "ä", "a" sorted to a,z,ä under da-DK and sv-SE and to a,ä,z under en-US and the invariant culture, and
        // a search for "ä" in a,z,ä gave 2 and -2. Array and ArrayList show no element type, so WD8106 sees no text.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections;

                           [Ward.FunctionalCore]
                           public static class Untyped
                           {
                               public static int Find(Array values, object value) => Array.{|WD8102:BinarySearch|}(values, value);

                               public static int FindIn(Array values, object value) => Array.{|WD8102:BinarySearch|}(values, 0, values.Length, value);

                               public static int FindWith(Array values, object value) => Array.{|WD8102:BinarySearch|}(values, value, null);

                               public static int FindInWith(Array values, object value) => Array.{|WD8102:BinarySearch|}(values, 0, values.Length, value, null);

                               public static int FindByDefault(Array values, object value) => Array.BinarySearch(values, value, Comparer.{|WD8102:Default|});

                               public static Array Sort(Array values, Array items)
                               {
                                   Array.{|WD8102:Sort|}(values);
                                   Array.{|WD8102:Sort|}(values, items);
                                   Array.{|WD8102:Sort|}(values, 0, values.Length);
                                   Array.{|WD8102:Sort|}(values, items, 0, values.Length);
                                   Array.{|WD8102:Sort|}(values, (IComparer?)null);
                                   Array.{|WD8102:Sort|}(values, items, null);
                                   Array.{|WD8102:Sort|}(values, 0, values.Length, null);
                                   Array.{|WD8102:Sort|}(values, items, 0, values.Length, null);
                                   return values;
                               }

                               public static int FindInList(ArrayList values, object value) => values.{|WD8102:BinarySearch|}(value);

                               public static int FindInListWith(ArrayList values, object value) => values.{|WD8102:BinarySearch|}(value, null);

                               public static int FindInListRange(ArrayList values, object value) => values.{|WD8102:BinarySearch|}(0, values.Count, value, null);

                               public static ArrayList SortList(ArrayList values)
                               {
                                   values.{|WD8102:Sort|}();
                                   values.{|WD8102:Sort|}(null);
                                   values.{|WD8102:Sort|}(0, values.Count, null);
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UntypedSortAndSearchWithAnOrderingComparer_NoReport()
    {
        // comparer(comparer): a comparer that the call names orders the elements itself. Measured the same day, one
        // process per culture: with StringComparer.Ordinal each of the ten overloads gave one result under da-DK and
        // the invariant culture, and so did Comparer.DefaultInvariant and new Comparer(CultureInfo.InvariantCulture).
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Untyped
                           {
                               public static int Find(Array values, object value) => Array.BinarySearch(values, value, StringComparer.Ordinal);

                               public static int FindIn(Array values, object value) => Array.BinarySearch(values, 0, values.Length, value, StringComparer.Ordinal);

                               public static int FindBy(Array values, object value, IComparer comparer) => Array.BinarySearch(values, value, comparer);

                               public static int FindInvariant(Array values, object value) => Array.BinarySearch(values, value, Comparer.DefaultInvariant);

                               public static int FindByCulture(Array values, object value, CultureInfo culture) => Array.BinarySearch(values, value, new Comparer(culture));

                               public static Array Sort(Array values, Array items)
                               {
                                   Array.Sort(values, StringComparer.Ordinal);
                                   Array.Sort(values, items, StringComparer.Ordinal);
                                   Array.Sort(values, 0, values.Length, StringComparer.Ordinal);
                                   Array.Sort(values, items, 0, values.Length, StringComparer.Ordinal);
                                   return values;
                               }

                               public static int FindInList(ArrayList values, object value) => values.BinarySearch(value, StringComparer.Ordinal);

                               public static int FindInListRange(ArrayList values, object value) => values.BinarySearch(0, values.Count, value, StringComparer.Ordinal);

                               public static ArrayList SortList(ArrayList values)
                               {
                                   values.Sort(StringComparer.Ordinal);
                                   values.Sort(0, values.Count, StringComparer.Ordinal);
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_TypedCopyInPlaceOfAnUntypedSort_NoReport()
    {
        // The forms that the rows of ArrayList.Sort and ArrayList.BinarySearch name. They run under every rule, since
        // WD8302 reports the untyped calls with any comparer and its message names these forms as the way out.
        return WardFunctionalTestHost.VerifyAllAsync("""
                                                 using System;
                                                 using System.Collections;
                                                 using System.Collections.Immutable;
                                                 using System.Linq;

                                                 [Ward.FunctionalCore]
                                                 public static class Typed
                                                 {
                                                     public static ImmutableArray<string> SortedCopy(ArrayList values) => values.OfType<string>().Order(StringComparer.Ordinal).ToImmutableArray();

                                                     public static int Found(ArrayList values, string value) => values.OfType<string>().ToImmutableArray().BinarySearch(value, StringComparer.Ordinal);

                                                     public static int FoundInRange(ArrayList values, string value)
                                                     {
                                                         var typed = values.OfType<string>().ToImmutableArray();
                                                         return typed.Length >= 2 ? typed.BinarySearch(0, 2, value, StringComparer.Ordinal) : -1;
                                                     }

                                                     public static ImmutableArray<string> SortedRange(ArrayList values)
                                                     {
                                                         var typed = values.OfType<string>().ToImmutableArray();
                                                         return typed.Length >= 2 ? typed.Sort(0, 2, StringComparer.Ordinal) : typed;
                                                     }

                                                     public static ImmutableArray<string> SortedArrayCopy(Array values) => values.OfType<string>().Order(StringComparer.Ordinal).ToImmutableArray();

                                                     public static ImmutableArray<string> SortedArrayRange(Array values)
                                                     {
                                                         var typed = values.OfType<string>().ToImmutableArray();
                                                         return typed.Length >= 2 ? typed.Sort(0, 2, StringComparer.Ordinal) : typed;
                                                     }

                                                     public static ImmutableArray<string> SortedArrayCaseInsensitive(Array values) => values.OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToImmutableArray();
                                                 }
                                                 """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8102_CaseInsensitiveComparerWithCurrentCulture_Reports()
    {
        // new CaseInsensitiveComparer() and CaseInsensitiveComparer.Default read CultureInfo.CurrentCulture.
        // Measured 2026-12-04 on osx-arm64 with SDK 11.0.100 (MemberTableRuntimeTests): comparing "i" against "I"
        // gave 1 under tr-TR and 0 under CultureInfo.InvariantCulture for both, and 0 under both for DefaultInvariant.
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections;

                           [Ward.FunctionalCore]
                           public static class CaseInsensitive
                           {
                               public static Array SortWithNew(Array names)
                               {
                                   Array.Sort(names, new {|WD8102:CaseInsensitiveComparer|}());
                                   return names;
                               }

                               public static Array SortWithDefault(Array names)
                               {
                                   Array.Sort(names, CaseInsensitiveComparer.{|WD8102:Default|});
                                   return names;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_CaseInsensitiveComparerExplicitOrInvariant_NoReport()
    {
        return VerifyAsync("""
                           #nullable enable
                           using System;
                           using System.Collections;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class CaseInsensitive
                           {
                               public static Array SortInvariant(Array names)
                               {
                                   Array.Sort(names, CaseInsensitiveComparer.DefaultInvariant);
                                   return names;
                               }

                               public static Array SortWithCulture(Array names, CultureInfo culture)
                               {
                                   Array.Sort(names, new CaseInsensitiveComparer(culture));
                                   return names;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_NormalizationFollowsTheUnicodeDataOfTheMachine_Reports()
    {
        // Normalization reads the Unicode data of the machine's ICU. Measured 2026-12-04 with SDK 11.0.100:
        // "\U00016D68".Normalize(NormalizationForm.FormD) gave U+16D68 on linux-x64 (ICU 74.2) and U+16D67 U+16D67 on
        // osx-arm64 (the system's ICU, which knows Unicode 16), and IsNormalized(FormD) gave true and false. On the
        // Mac U+16D67 U+16D67 composed to U+16D68 under FormC, and every member below followed that data.
        return VerifyAsync("""
                           using System;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static string Composed(string text) => text.{|WD8102:Normalize|}();

                               public static string Decomposed(string text) => text.{|WD8102:Normalize|}(NormalizationForm.FormD);

                               public static bool IsComposed(string text) => text.{|WD8102:IsNormalized|}();

                               public static bool IsDecomposed(string text) => text.{|WD8102:IsNormalized|}(NormalizationForm.FormD);

                               public static string ComposedByExtension(string text) => StringNormalizationExtensions.{|WD8102:Normalize|}(text);

                               public static string DecomposedByExtension(string text) => StringNormalizationExtensions.{|WD8102:Normalize|}(text, NormalizationForm.FormD);

                               public static bool IsComposedByExtension(string text) => StringNormalizationExtensions.{|WD8102:IsNormalized|}(text);

                               public static bool IsDecomposedByExtension(string text) => StringNormalizationExtensions.{|WD8102:IsNormalized|}(text, NormalizationForm.FormD);

                               public static bool IsDecomposedSpan(ReadOnlySpan<char> text) => text.{|WD8102:IsNormalized|}(NormalizationForm.FormD);

                               public static int DecomposedLength(ReadOnlySpan<char> text) => text.{|WD8102:GetNormalizedLength|}(NormalizationForm.FormD);

                               public static bool TryDecompose(ReadOnlySpan<char> text, Span<char> destination) => text.{|WD8102:TryNormalize|}(destination, out _, NormalizationForm.FormD);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_NormalizedTextTakenFromTheShell_NoReport()
    {
        // The shell normalizes and passes the text in; comparing and measuring it reads no Unicode data.
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Texts
                           {
                               public static bool SameName(string normalizedLeft, string normalizedRight) => string.Equals(normalizedLeft, normalizedRight, StringComparison.Ordinal);

                               public static int Length(string normalized) => normalized.Length;

                               public static bool StartsWithName(ReadOnlySpan<char> normalized, ReadOnlySpan<char> normalizedName) => normalized.StartsWith(normalizedName, StringComparison.Ordinal);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HardwareVectorWidth_Reports()
    {
        // A Vector<T> has as many lanes as the vectors of the machine are wide. Measured 2026-12-04 with SDK 11.0.100:
        // Vector<int>.Count was 8 on linux-x64 and 4 on osx-arm64, and new Vector<int>(new int[4]) threw
        // ArgumentOutOfRangeException on the first and gave a vector on the second.
        return VerifyAsync("""
                           using System;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Lanes
                           {
                               public static Vector<int> Filled(int value) => new {|WD8102:Vector|}<int>(value);

                               public static Vector<int> FilledByFactory(int value) => Vector.{|WD8102:Create|}(value);

                               public static Vector<int> First(int value) => Vector.{|WD8102:CreateScalar|}(value);

                               public static Vector<int> Loaded(ReadOnlySpan<int> values) => new {|WD8102:Vector|}<int>(values);

                               public static int Width() => Vector<int>.{|WD8102:Count|};

                               public static Vector<int> None() => Vector<int>.{|WD8102:Zero|};

                               public static Vector<int> Each() => Vector<int>.{|WD8102:One|};
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_VectorWidthLeftToTheShell_NoReport()
    {
        // The forms that the rows of Vector<T> name: a loop over the elements, or a vector that the shell passes in.
        // They run under every rule: the fixed-width Vector128, which the rows named until 2026-12-04, is a Shell type
        // (System.Runtime.Intrinsics is not on the Pure list), so WD8801 reports it in the core.
        return WardFunctionalTestHost.VerifyAllAsync("""
                                                 using System;
                                                 using System.Numerics;

                                                 [Ward.FunctionalCore]
                                                 public static class Lanes
                                                 {
                                                     public static Vector<int> Twice(Vector<int> values) => values + values;

                                                     public static int Sum(ReadOnlySpan<int> values)
                                                     {
                                                         var sum = 0;
                                                         foreach (var value in values)
                                                             sum += value;

                                                         return sum;
                                                     }

                                                     public static bool IsSet(ReadOnlySpan<int> lanes, int index) => index >= 0 && index < lanes.Length && lanes[index] != 0;
                                                 }
                                                 """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8102_UriTryCreateWithDynamicOrPlatformOrCustomScheme_Reports()
    {
        // Uri.TryCreate and Uri.IsWellFormedUriString run the same parser as new Uri(text). Measured 2026-12-04 on
        // osx-arm64 with SDK 11.0.100 (MemberTableRuntimeTests): "/etc/hosts", "C:\temp\a.txt" and "\\server\share"
        // produced file: URIs, and UriParser.Register changed TryCreate(string, UriKind, out Uri),
        // TryCreate(Uri, string, out Uri) (even for a constant relative path such as "../c/./d#f"),
        // TryCreate(Uri, Uri, out Uri) (fprog-probe-reg://h/a/c/d%23f vs fprog-probe-unreg://h/a/c/d#f) and
        // IsWellFormedUriString (false vs true).
        return VerifyAsync("""
                           using System;

                           [Ward.FunctionalCore]
                           public static class Links
                           {
                               public static bool Dynamic(string text) => Uri.{|WD8102:TryCreate|}(text, UriKind.Absolute, out _);

                               public static bool DynamicOptions(string text)
                               {
                                   var options = new UriCreationOptions();
                                   return Uri.{|WD8102:TryCreate|}(text, in options, out _);
                               }

                               public static bool UnixPath() => Uri.{|WD8102:TryCreate|}("/etc/hosts", UriKind.Absolute, out _);

                               public static bool WindowsPath() => Uri.{|WD8102:TryCreate|}(@"C:\temp\a.txt", UriKind.Absolute, out _);

                               public static bool UncPath() => Uri.{|WD8102:TryCreate|}(@"\\server\share", UriKind.Absolute, out _);

                               public static bool CustomScheme() => Uri.{|WD8102:TryCreate|}("myapp://open", UriKind.Absolute, out _);

                               public static bool NonAsciiHost() => Uri.{|WD8102:TryCreate|}("https://bücher.de/a", UriKind.Absolute, out _);

                               public static bool UndefinedKind() => Uri.{|WD8102:TryCreate|}("https://example.com", (UriKind)99, out _);

                               public static bool RelativeDynamic(Uri baseUri, string relative) => Uri.{|WD8102:TryCreate|}(baseUri, relative, out _);

                               public static bool RelativeCustomScheme(Uri baseUri) => Uri.{|WD8102:TryCreate|}(baseUri, "myapp://open", out _);

                               public static bool Dots(Uri b) => Uri.{|WD8102:TryCreate|}(b, "../c/./d#f", out _);

                               public static bool ConstantRelativeToBase(Uri baseUri) => Uri.{|WD8102:TryCreate|}(baseUri, "sub/path", out _);

                               public static bool ConstantBuiltInToBase(Uri baseUri) => Uri.{|WD8102:TryCreate|}(baseUri, "https://example.com/b", out _);

                               public static bool ParsedRelativeToBase(Uri baseUri, Uri relative) => Uri.{|WD8102:TryCreate|}(baseUri, relative, out _);

                               public static bool DynamicWellFormed(string text) => Uri.{|WD8102:IsWellFormedUriString|}(text, UriKind.Absolute);

                               public static bool CustomSchemeWellFormed() => Uri.{|WD8102:IsWellFormedUriString|}("myapp://h/a/../b#f", UriKind.Absolute);

                               public static bool UnixPathWellFormed() => Uri.{|WD8102:IsWellFormedUriString|}("/etc/hosts", UriKind.RelativeOrAbsolute);

                               // Uri drops leading whitespace before it parses, so a path behind it is still a path (finding
                               // v012-open-IsSafeAddress, 2026-12-05).
                               public static bool SpacedPath() => Uri.{|WD8102:TryCreate|}(" /etc/hosts", UriKind.RelativeOrAbsolute, out _);

                               public static bool TabbedPath() => Uri.{|WD8102:IsWellFormedUriString|}("\t/etc/hosts", UriKind.RelativeOrAbsolute);

                               public static Uri SpacedUnc() => new {|WD8102:Uri|}(@" \\server\share", UriKind.RelativeOrAbsolute);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UriTryCreateAndIsWellFormedWithConstantBuiltInScheme_NoReport()
    {
        // Constant ASCII addresses with a built-in non-file scheme (or relative path without a leading slash or
        // backslash) read neither the platform nor registered scheme parsers on the string-only overloads of
        // Uri.TryCreate and on Uri.IsWellFormedUriString.
        return WardFunctionalTestHost.VerifyAllAsync("""
                                                 using System;

                                                 [Ward.FunctionalCore]
                                                 public static class Links
                                                 {
                                                     public static bool ConstantHttps() => Uri.TryCreate("https://example.com/a", UriKind.Absolute, out _);

                                                     public static bool ConstantRelative() => Uri.TryCreate("sub/path", UriKind.Relative, out _);

                                                     public static bool ConstantOptions()
                                                     {
                                                         var options = new UriCreationOptions();
                                                         return Uri.TryCreate("https://example.com/a", in options, out _);
                                                     }

                                                     public static bool WellFormedHttps() => Uri.IsWellFormedUriString("https://example.com/a", UriKind.Absolute);

                                                     public static bool WellFormedRelative() => Uri.IsWellFormedUriString("sub/path", UriKind.Relative);
                                                 }
                                                 """, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8102_DateFormatsWithoutZoneOrClock_NoReport()
    {
        // The fifth column of the member table: formatting with a constant format without z, K or U reads no zone,
        // and exact parsing with the full year and no zone, or with AssumeUniversal and AdjustToUniversal, reads
        // neither the clock nor the local zone. An offset in the text keeps a DateTimeOffset away from the local zone.
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Dates
                           {
                               public static string Day(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                               public static string Short(DateTime day) => day.ToString("d", CultureInfo.InvariantCulture);

                               public static string Sortable(DateTime day) => day.ToString("u", CultureInfo.InvariantCulture);

                               public static DateTime? Parsed(string text)
                                   => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTime? Either(string text)
                                   => DateTime.TryParseExact(text, new[] { "yyyy-MM-dd", "yyyyMMdd HH:mm" }, CultureInfo.InvariantCulture,
                                       DateTimeStyles.AllowWhiteSpaces, out var day) ? day : null;

                               public static DateTime? Utc(string text)
                                   => DateTime.TryParseExact(text, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture,
                                       DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day) ? day : null;

                               public static DateTimeOffset? Stamp(string text)
                                   => DateTimeOffset.TryParseExact(text, "yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

                               public static DateTimeOffset? Universal(string text)
                                   => DateTimeOffset.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_DateFormatsThatReadTheZoneOrTheClock_Reports()
    {
        // K, z and U read the local zone when formatting; a format without the full year takes the date or the century
        // from the clock or the calendar; Z, AssumeLocal and AssumeUniversal without AdjustToUniversal convert to local
        // time; a DateTimeOffset without an offset in the text takes the local one.
        return VerifyAsync("""
                           using System;
                           using System.Globalization;

                           [Ward.FunctionalCore]
                           public static class Dates
                           {
                               public static string RoundTrip(DateTime day) => day.{|WD8102:ToString|}("o", CultureInfo.InvariantCulture);

                               public static string Offset(DateTime day) => day.{|WD8102:ToString|}("HH:mm zzz", CultureInfo.InvariantCulture);

                               public static string Culture(DateTime day, CultureInfo culture) => day.{|WD8102:ToString|}("yyyy-MM-dd", culture);

                               public static string Given(DateTime day, string format) => day.{|WD8102:ToString|}(format, CultureInfo.InvariantCulture);

                               public static DateTime? Time(string text)
                                   => DateTime.{|WD8102:TryParseExact|}(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTime? TwoDigits(string text)
                                   => DateTime.{|WD8102:TryParseExact|}(text, "yy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTime? Zulu(string text)
                                   => DateTime.{|WD8102:TryParseExact|}(text, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

                               public static DateTime? Assumed(string text)
                                   => DateTime.{|WD8102:TryParseExact|}(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var day) ? day : null;

                               public static DateTimeOffset? Local(string text)
                                   => DateTimeOffset.{|WD8102:TryParseExact|}(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderJoinedOrEnumerated_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Listing
                           {
                               public static string Joined(ImmutableHashSet<string> names) => string.Join(",", {|WD8102:names|});

                               public static string FirstKey(ImmutableDictionary<string, int> prices)
                               {
                                   foreach (var pair in {|WD8102:prices|})
                                       return pair.Key;

                                   return "";
                               }

                               public static int Deconstructed(ImmutableDictionary<string, int> prices)
                               {
                                   var last = 0;
                                   foreach (var (_, price) in {|WD8102:prices|})
                                       last = price;

                                   return last;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderLetOutByLinq_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Queries
                           {
                               public static string First(ImmutableHashSet<string> names) => {|WD8102:names|}.First();
                               public static List<string> List(ImmutableHashSet<string> names) => {|WD8102:names|}.ToList();
                               public static string[] Array(ImmutableHashSet<string> names) => {|WD8102:names|}.ToArray();
                               public static ImmutableArray<string> Frozen(ImmutableHashSet<string> names) => {|WD8102:names|}.ToImmutableArray();
                               public static HashSet<string> Copy(ImmutableHashSet<string> names) => {|WD8102:names|}.ToHashSet();
                               public static string Folded(ImmutableHashSet<string> names) => {|WD8102:names|}.Aggregate("", (all, name) => all + name);
                               public static bool Same(ImmutableHashSet<string> names, ImmutableArray<string> list) => {|WD8102:names|}.SequenceEqual(list);
                               public static IEnumerable<string> ByLength(ImmutableHashSet<string> names) => {|WD8102:names|}.OrderBy(name => name.Length);
                               public static int Weighted(ImmutableHashSet<string> names) => {|WD8102:names|}.Select((name, index) => name.Length * index).Sum();
                               public static double Total(ImmutableDictionary<string, double> prices) => {|WD8102:prices|}.Sum(pair => pair.Value);
                               public static string Long(ImmutableHashSet<string> names) => {|WD8102:names|}.Where(name => name.Length > 3).First();
                               public static string Folded(ImmutableHashSet<string> names, StringComparer comparer) => {|WD8102:names|}.Distinct(comparer).First();
                               public static ImmutableArray<string> Sorted(ImmutableHashSet<string> names) => [.. {|WD8102:names|}.Order()];
                               public static ImmutableArray<string> Default(ImmutableHashSet<string> names) => [.. {|WD8102:names|}.Order(Comparer<string>.Default)];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderSpreadReturnedOrPassedAsSequence_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Passing
                           {
                               public static ImmutableArray<string> Spread(ImmutableHashSet<string> names) => [.. {|WD8102:names|}];
                               public static IEnumerable<string> Returned(ImmutableHashSet<string> names) => {|WD8102:names|};
                               public static List<string> Copied(ImmutableHashSet<string> names) => new({|WD8102:names|});
                               public static ImmutableArray<string> Created(ImmutableHashSet<string> names) => ImmutableArray.CreateRange({|WD8102:names|});
                               public static int Passed(ImmutableHashSet<string> names) => Count({|WD8102:names|});
                               public static int AsSet(ImmutableHashSet<string> names) => Has({|WD8102:names|});

                               public static int Local(ImmutableHashSet<string> names)
                               {
                                   IEnumerable<string> sequence = {|WD8102:names|};
                                   return Count(sequence);
                               }

                               private static int Count(IEnumerable<string> values) => 0;
                               private static int Has(IReadOnlySet<string> values) => values.Contains("a") ? 1 : 0;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderKeysValuesItemsAndBuilders_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Parts
                           {
                               public static string FirstKey(FrozenDictionary<string, int> prices)
                               {
                                   foreach (var key in {|WD8102:prices.Keys|})
                                       return key;

                                   return "";
                               }

                               public static int FirstValue(ImmutableDictionary<string, int> prices) => {|WD8102:prices.Values|}.First();
                               public static string FirstItem(FrozenSet<string> names) => {|WD8102:names.Items|}[0];
                               public static int Position(FrozenSet<string> names) => {|WD8102:names.Items|}.IndexOf("a");
                               public static string Head(FrozenDictionary<string, int> prices) => {|WD8102:prices.Keys|} is [var first, ..] ? first : "";
                               public static ImmutableArray<string> Keys(FrozenDictionary<string, int> prices) => {|WD8102:prices.Keys|};

                               public static string Built(ImmutableHashSet<string> names)
                               {
                                   var builder = names.ToBuilder();
                                   foreach (var name in {|WD8102:builder|})
                                       return name;

                                   return "";
                               }

                               public static bool Moved(ImmutableHashSet<string> names) => {|WD8102:names|}.GetEnumerator().MoveNext();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderKeysOutsideTheStableList_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public sealed record Point(int X, int Y);
                           public readonly record struct Named(string Name, int Size);
                           public readonly record struct Hashed(int Size)
                           {
                               public override int GetHashCode() => Size;
                           }

                           [Ward.FunctionalCore]
                           public static class Keys
                           {
                               public static (int, int) Pair(ImmutableHashSet<(int, int)> pairs) => {|WD8102:pairs|}.First();
                               public static Point Record(ImmutableHashSet<Point> points) => {|WD8102:points|}.First();
                               public static Named Struct(ImmutableHashSet<Named> names) => {|WD8102:names|}.First();
                               public static Hashed Own(ImmutableHashSet<Hashed> values) => {|WD8102:values|}.First();
                               public static double Real(ImmutableHashSet<double> values) => {|WD8102:values|}.First();
                               public static T Generic<T>(ImmutableHashSet<T> values) => {|WD8102:values|}.First();
                               public static List<object> Boxed(ImmutableHashSet<object> values) => {|WD8102:values|}.ToList();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderSortedWithoutComparer_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Sorting
                           {
                               public static ImmutableSortedSet<string> Sorted(ImmutableHashSet<string> names) => {|WD8102:names|}.ToImmutableSortedSet();
                               public static SortedSet<string> Copy(ImmutableHashSet<string> names) => new({|WD8102:names|});
                               public static ImmutableSortedSet<string> Spread(ImmutableHashSet<string> names) => [.. {|WD8102:names|}];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderThroughConditionalReportsOnce_Reports()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Choice
                           {
                               public static string Pick(bool left, ImmutableHashSet<string> a, ImmutableHashSet<string> b)
                                   => ({|WD8102:left ? a : b|}).First();

                               public static string Either(ImmutableHashSet<string>? a, ImmutableHashSet<string> b)
                                   => ({|WD8102:a ?? b|}).First();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderOfCoreTypesFromReferencedAssembly_Reports()
    {
        const string library = """
                               using System.Collections.Immutable;

                               [Ward.FunctionalCore]
                               public sealed record Catalog(ImmutableHashSet<string> Names, ImmutableHashSet<int> Codes);

                               public readonly record struct Code(int Value);
                               """;
        return WardFunctionalTestHost.VerifyRuleWithReferenceAssemblyAsync("WD8102", """
                                                                                 using System.Collections.Immutable;
                                                                                 using System.Linq;

                                                                                 [Ward.FunctionalCore]
                                                                                 public static class Reader
                                                                                 {
                                                                                     public static string Name(Catalog catalog) => {|WD8102:catalog.Names|}.First();
                                                                                     public static int Code(Catalog catalog) => catalog.Codes.First();
                                                                                     public static Code Struct(ImmutableHashSet<Code> codes) => {|WD8102:codes|}.First();
                                                                                 }
                                                                                 """, library, testContext.CancellationToken);
    }

    [TestMethod]
    public Task WD8102_HashOrderMembershipAndSize_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Lookup
                           {
                               public static bool Has(ImmutableHashSet<string> names, string name) => names.Contains(name);
                               public static int Size(ImmutableHashSet<string> names) => names.IsEmpty ? 0 : names.Count;
                               public static bool Key(ImmutableDictionary<string, int> prices) => prices.ContainsKey("a") && prices.Keys.Contains("b");
                               public static int Price(ImmutableDictionary<string, int> prices) => prices.TryGetValue("a", out var price) ? price : prices.GetValueOrDefault("b");
                               public static int Frozen(FrozenDictionary<string, int> prices) => prices.Keys.Length + (prices.Values.Contains(1) ? 1 : 0);
                               public static bool Item(FrozenSet<string> names) => names.Items.Contains("a") && !names.Items.IsEmpty;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderOwnSetAlgebraAndSetComparison_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Generic;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Sets
                           {
                               public static ImmutableHashSet<string> Both(ImmutableHashSet<string> a, ImmutableHashSet<string> b)
                                   => a.Union(b).Intersect(b).Except(a).SymmetricExcept(b);

                               public static bool Compare(ImmutableHashSet<string> a, ImmutableHashSet<string> b, HashSet<string> c)
                                   => a.SetEquals(b) || a.IsSubsetOf(b) || a.IsProperSupersetOf(b) || a.Overlaps(b) || c.SetEquals(a);

                               public static ImmutableDictionary<string, int> Merged(ImmutableDictionary<string, int> a, ImmutableDictionary<string, int> b)
                                   => a.SetItems(b).RemoveRange(b.Keys);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderIntoAnotherHashOrderedCollection_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public static class Conversions
                           {
                               public static ImmutableHashSet<string> Set(ImmutableHashSet<string> names) => names.ToImmutableHashSet();
                               public static FrozenSet<string> Frozen(ImmutableHashSet<string> names) => names.ToFrozenSet();
                               public static ImmutableDictionary<string, int> Lengths(ImmutableHashSet<string> names) => names.ToImmutableDictionary(name => name, name => name.Length);
                               public static FrozenDictionary<string, int> FrozenLengths(ImmutableHashSet<string> names) => names.ToFrozenDictionary(name => name, name => name.Length);
                               public static ImmutableHashSet<string> Range(FrozenSet<string> names) => ImmutableHashSet.CreateRange(names.Items);
                               public static ImmutableHashSet<string> Spread(ImmutableHashSet<string> names) => [.. names];
                               public static ImmutableHashSet<string> Rebuilt(ImmutableHashSet<string> names) => names.ToBuilder().ToImmutable();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderIntoSortedCollectionWithComparer_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Sorting
                           {
                               public static ImmutableSortedSet<string> Sorted(ImmutableHashSet<string> names) => names.ToImmutableSortedSet(StringComparer.Ordinal);
                               public static ImmutableSortedSet<string> Range(ImmutableHashSet<string> names) => ImmutableSortedSet.CreateRange(StringComparer.Ordinal, names);
                               public static SortedSet<string> Copy(ImmutableHashSet<string> names) => new(names, StringComparer.Ordinal);
                               public static ImmutableSortedSet<string> Spread(ImmutableHashSet<string> names) => [with(StringComparer.Ordinal), .. names];
                               public static ImmutableSortedSet<string> Union(ImmutableSortedSet<string> sorted, ImmutableHashSet<string> names) => sorted.Union(names);
                               public static ImmutableSortedSet<int> Lengths(ImmutableHashSet<string> names) => names.Select(name => name.Length).ToImmutableSortedSet();

                               public static ImmutableSortedDictionary<string, int> Map(ImmutableDictionary<string, int> prices)
                                   => prices.ToImmutableSortedDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderAggregates_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Aggregates
                           {
                               public static bool Any(ImmutableHashSet<string> names) => names.Any() && names.All(name => name.Length > 0);
                               public static long Count(ImmutableHashSet<string> names) => names.Count(name => name.Length > 2) + names.LongCount();
                               public static bool Contains(ImmutableHashSet<string> names) => Enumerable.Contains(names, "a");
                               public static int Extremes(ImmutableHashSet<string> names) => names.Min(name => name.Length) + names.Max(name => name.Length);
                               public static int Sum(ImmutableDictionary<string, int> prices) => prices.Sum(pair => pair.Value);
                               public static decimal Money(ImmutableDictionary<string, decimal> prices) => prices.Values.Sum();
                               public static long? Optional(ImmutableDictionary<string, long?> prices) => prices.Values.Sum();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderSortedByOrdinalOrNonStringComparison_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Ordered
                           {
                               public static ImmutableArray<string> Names(ImmutableHashSet<string> names) => [.. names.Order(StringComparer.Ordinal)];
                               public static ImmutableArray<string> Descending(ImmutableHashSet<string> names) => [.. names.OrderDescending(StringComparer.Ordinal)];
                               public static ImmutableArray<string> Query(ImmutableHashSet<string> names) => [.. names.OrderBy(name => name, StringComparer.Ordinal)];
                               public static ImmutableArray<int> Prices(ImmutableDictionary<string, int> prices) => [.. prices.Values.Order()];
                               public static string Joined(ImmutableHashSet<string> names) => string.Join(",", names.Order(StringComparer.Ordinal));
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderDictionaryOrderedByItsKey_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class ByKey
                           {
                               public static string FirstKey(ImmutableDictionary<string, int> prices)
                               {
                                   foreach (var pair in prices.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                                       return pair.Key;

                                   return "";
                               }

                               public static ImmutableArray<int> Values(FrozenDictionary<string, int> prices)
                                   => [.. prices.OrderByDescending(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value)];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderDictionaryOrderedByAnotherKey_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class ByOther
                           {
                               public static string Culture(ImmutableDictionary<string, int> prices) => {|WD8102:prices|}.OrderBy(pair => pair.Key).First().Key;
                               public static string Value(ImmutableDictionary<string, int> prices) => {|WD8102:prices|}.OrderBy(pair => pair.Value).First().Key;

                               public static string Renamed(ImmutableDictionary<string, int> prices)
                                   => {|WD8102:prices|}.Select(pair => KeyValuePair.Create(pair.Key.ToUpperInvariant(), pair.Value))
                                       .OrderBy(pair => pair.Key, StringComparer.Ordinal).First().Key;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderChainEndsOrderFree_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Chains
                           {
                               public static int Selected(ImmutableHashSet<string> names) => names.Select(name => name.Length).Sum();
                               public static int Filtered(ImmutableHashSet<string> names) => names.Where(name => name.Length > 2).Count();
                               public static bool Flattened(ImmutableHashSet<string> names) => names.SelectMany(name => name.ToCharArray()).Any(letter => letter == 'a');
                               public static int Typed(ImmutableHashSet<object> values) => values.OfType<string>().Count() + values.Cast<object>().Count();
                               public static int Unique(ImmutableHashSet<string> names) => names.Select(name => name.Length).Distinct().Max();
                               public static ImmutableHashSet<int> Lengths(ImmutableHashSet<string> names) => names.Select(name => name.Length).ToImmutableHashSet();
                               public static ImmutableArray<string> Sorted(ImmutableHashSet<string> names)
                                   => [.. names.Where(name => name.Length > 2).Order(StringComparer.Ordinal)];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderSecondSequenceOfExceptAndIntersect_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Filters
                           {
                               public static ImmutableArray<string> Kept(ImmutableArray<string> names, ImmutableHashSet<string> excluded)
                                   => [.. names.Except(excluded)];

                               public static ImmutableArray<string> Shared(ImmutableArray<string> names, ImmutableHashSet<string> known)
                                   => [.. names.Intersect(known)];
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderOfStableKeys_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Frozen;
                           using System.Collections.Immutable;
                           using System.Linq;

                           public enum Color { Red, Green }
                           public readonly record struct Cell(int Row, int Column);
                           public readonly record struct Tagged(Color Color, Cell Cell, long? Weight);

                           [Ward.FunctionalCore]
                           public static class Stable
                           {
                               public static int Sum(ImmutableHashSet<int> values)
                               {
                                   var sum = 0;
                                   foreach (var value in values)
                                       sum = value;

                                   return sum;
                               }

                               public static string Names(ImmutableDictionary<int, string> names) => string.Join(",", names.Values);
                               public static Color First(ImmutableHashSet<Color> colors) => colors.First();
                               public static ImmutableArray<Guid> Ids(FrozenSet<Guid> ids) => [.. ids.Items];
                               public static long Last(ImmutableHashSet<long> values) => values.Last();
                               public static char Letter(ImmutableHashSet<char> letters) => letters.First();
                               public static bool Flag(ImmutableHashSet<bool> flags) => flags.First();
                               public static byte Small(ImmutableHashSet<byte> values) => values.First();
                               public static int? Optional(ImmutableHashSet<int?> values) => values.First();
                               public static Cell Cell(ImmutableHashSet<Cell> cells) => cells.First();
                               public static Tagged Tag(ImmutableHashSet<Tagged> tags) => tags.First();
                               public static T Kind<T>(ImmutableHashSet<T> kinds) where T : struct, Enum => kinds.First();
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderKeptAsItsOwnType_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           [Ward.FunctionalCore]
                           public sealed class Holder(ImmutableHashSet<string> names)
                           {
                               private readonly ImmutableHashSet<string> kept = names;

                               public ImmutableHashSet<string> Names => kept;
                               public ImmutableHashSet<string> Same() => Pass(kept);
                               public object Boxed() => kept;
                               public bool Equal(ImmutableHashSet<string> other) => kept == other || kept.Equals(other);
                               public string Text() => $"{kept.Count} names";

                               private static ImmutableHashSet<string> Pass(ImmutableHashSet<string> values) => values;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_HashOrderOutsideCore_NoReport()
    {
        return VerifyAsync("""
                           using System.Collections.Immutable;

                           public static class Shell
                           {
                               public static string Joined(ImmutableHashSet<string> names) => string.Join(",", names);
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UntypedSortWithTheDefaultComparerOfACultureFreeType_NoReport()
    {
        // culturefree(comparer): Comparer<T>.Default orders numbers, dates, chars, enums and tuples of them without the
        // culture (measured 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.DefaultComparer_MeasureCurrentCulture).
        return VerifyAsync("""
                           using System;
                           using System.Collections;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Untyped
                           {
                               public static Array Numbers(Array values)
                               {
                                   Array.Sort(values, Comparer<int>.Default);
                                   return values;
                               }

                               public static int Dates(Array values, DateTime day) => Array.BinarySearch(values, day, Comparer<DateTime>.Default);

                               public static ArrayList Pairs(ArrayList values)
                               {
                                   values.Sort(Comparer<(int, char)>.Default);
                                   return values;
                               }

                               public static ArrayList Optional(ArrayList values)
                               {
                                   values.Sort(Comparer<long?>.Default);
                                   return values;
                               }

                               public static Array Days(Array keys, Array items)
                               {
                                   Array.Sort(keys, items, Comparer<DayOfWeek>.Default);
                                   return keys;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UntypedSortWithTheDefaultComparerOfTextOrAnOpenType_Reports()
    {
        // Comparer<string>.Default and Comparer<object>.Default compare text by the current culture; a type parameter can
        // be string.
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;

                           [Ward.FunctionalCore]
                           public static class Untyped
                           {
                               public static Array Texts(Array values)
                               {
                                   Array.{|WD8102:Sort|}(values, Comparer<string>.Default);
                                   return values;
                               }

                               public static Array Objects(Array values)
                               {
                                   Array.{|WD8102:Sort|}(values, Comparer<object>.Default);
                                   return values;
                               }

                               public static Array Named(Array values)
                               {
                                   Array.{|WD8102:Sort|}(values, Comparer<(string, int)>.Default);
                                   return values;
                               }

                               public static Array Open<T>(Array values)
                               {
                                   Array.{|WD8102:Sort|}(values, Comparer<T>.Default);
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UntypedSortWithTheDefaultComparerOfANet11NumericType_NoReport()
    {
        // MINOR T16 of the 0.13.0 review: BFloat16, Decimal32, Decimal64 and Decimal128 order by value (measured
        // 2026-12-05 with SDK 11.0.100, MemberTableRuntimeTests.DefaultComparer_MeasureCurrentCulture).
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class Untyped
                           {
                               public static Array Sorted(Array values)
                               {
                                   Array.Sort(values, Comparer<BFloat16>.Default);
                                   Array.Sort(values, Comparer<Decimal32>.Default);
                                   Array.Sort(values, Comparer<Decimal64>.Default);
                                   Array.Sort(values, Comparer<Decimal128>.Default);
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_UntypedSortWithTheDefaultComparerOfNFloat_NoReport()
    {
        // M2 of verdict-0.14.0.md: System.Runtime.InteropServices.NFloat orders by value (measured 2026-12-05 with
        // SDK 11.0.100, MemberTableRuntimeTests.LegacyAfter014_Measure).
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Runtime.InteropServices;

                           [Ward.FunctionalCore]
                           public static class UntypedNFloat
                           {
                               public static Array Sorted(Array values)
                               {
                                   Array.Sort(values, Comparer<NFloat>.Default);
                                   return values;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_VectorSignal6PlatformMembers_Reports()
    {
        return VerifyAsync("""
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class VectorPlatform
                           {
                               public static Vector<float> FactoriesAndConstants()
                               {
                                   _ = Vector.{|WD8102:CreateSequence|}(1, 2);
                                   _ = Vector.{|WD8102:CreateAlternatingSequence|}(1, -1);
                                   _ = Vector.{|WD8102:CreateGeometricSequence|}(1, 2);
                                   _ = Vector.{|WD8102:CreateHarmonicSequence|}(1f, 1f);
                                   _ = Vector<float>.{|WD8102:E|};
                                   _ = Vector<float>.{|WD8102:Epsilon|};
                                   _ = Vector<float>.{|WD8102:NaN|};
                                   _ = Vector<float>.{|WD8102:NegativeInfinity|};
                                   _ = Vector<int>.{|WD8102:NegativeOne|};
                                   _ = Vector<float>.{|WD8102:NegativeZero|};
                                   _ = Vector<float>.{|WD8102:Pi|};
                                   _ = Vector<float>.{|WD8102:PositiveInfinity|};
                                   _ = Vector<int>.{|WD8102:SignSequence|};
                                   return Vector<float>.{|WD8102:Tau|};
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_VectorSignal6PureLaneOps_NoReport()
    {
        return VerifyAsync("""
                           using System.Numerics;

                           [Ward.FunctionalCore]
                           public static class VectorPureOps
                           {
                               public static bool Supported() => Vector<decimal>.IsSupported;

                               public static Vector<int> Lane(Vector<int> a, Vector<int> b)
                                   => Vector.ZipLower(Vector.Add(a, b), Vector.SquareRoot(a)) << 1;
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_EffectRowChangesProcessWideState_Reports()
    {
        return VerifyAsync("""
                           using System;
                           using System.Text;

                           [Ward.FunctionalCore]
                           public static class Setup
                           {
                               public static int Register(EncodingProvider provider)
                               {
                                   Encoding.{|WD8102:RegisterProvider|}(provider);
                                   return 0;
                               }

                               public static int Parser(UriParser parser)
                               {
                                   UriParser.{|WD8102:Register|}(parser, "fprog", 80);
                                   return 0;
                               }

                               public static Action<EncodingProvider> Group() => Encoding.{|WD8102:RegisterProvider|};

                               public static int Thread(System.Globalization.CultureInfo culture)
                               {
                                   System.Globalization.CultureInfo.{|WD8102:CurrentCulture|} = culture;
                                   return 0;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_MessageForStateTheMemberChanges_Reports()
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8102", """
                                                            [Ward.FunctionalCore]
                                                            public static class Names
                                                            {
                                                                public static string Pooled(string name) => string.{|#0:Intern|}(name);
                                                            }
                                                            """, testContext.CancellationToken,
            new Microsoft.CodeAnalysis.Testing.DiagnosticResult("WD8102", Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .WithLocation(0)
                .WithMessage("'Intern' depends on process-wide state that it changes, which no argument carries; instead: use the string itself and compare with string.Equals (ward explain WD8102)"));
    }

    [TestMethod]
    public Task WD8102_EffectRowThatWritesOnlyArguments_NoReport()
    {
        return VerifyAsync("""
                           using System.Buffers.Binary;

                           [Ward.FunctionalCore]
                           public static class Writers
                           {
                               public static byte[] Write(int value)
                               {
                                   var buffer = new byte[4];
                                   BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
                                   return buffer;
                               }
                           }
                           """);
    }

    [TestMethod]
    public Task WD8102_FilteredDictionaryOrderedByItsKey_NoReport()
    {
        return VerifyAsync("""
                           using System;
                           using System.Collections.Generic;
                           using System.Collections.Immutable;
                           using System.Linq;

                           [Ward.FunctionalCore]
                           public static class Prices
                           {
                               public static ImmutableArray<KeyValuePair<string, int>> Positive(ImmutableDictionary<string, int> prices)
                                   => [.. prices.Where(pair => pair.Value > 0).OrderBy(pair => pair.Key, StringComparer.Ordinal)];

                               public static ImmutableArray<KeyValuePair<string, int>> Renamed(ImmutableDictionary<string, int> prices)
                                   => [.. {|WD8102:prices|}.Select(pair => new KeyValuePair<string, int>("same", pair.Value))
                                       .Where(pair => pair.Value > 0).OrderBy(pair => pair.Key, StringComparer.Ordinal)];
                           }
                           """);
    }

    private Task VerifyAsync(string source)
    {
        return WardFunctionalTestHost.VerifyRuleAsync("WD8102", source, testContext.CancellationToken);
    }
}
