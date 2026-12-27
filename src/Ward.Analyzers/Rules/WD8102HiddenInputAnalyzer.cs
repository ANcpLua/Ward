using System.Collections.Generic;
using System.Collections.Immutable;
using Ward.Functional;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ward.Rules;

/// <summary>
///     WD8102 reports members whose row in the member table is <c>hidden</c>, mutable static state of Pure types, hash
///     codes of types outside the table, and uses of a hash-ordered collection that let its order out.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD8102HiddenInputAnalyzer : DiagnosticAnalyzer
{
    private const string FromTheShell = "take the value as a parameter that the shell supplies; keep static state readonly and return the new value";

    private const string HashOrderKind = "a per-process hash seed through its enumeration order";

    private const string HashOrderInstead =
        "sort before the order matters, as in Order(StringComparer.Ordinal) or, for a dictionary, OrderBy(pair => pair.Key, StringComparer.Ordinal), or hold an ImmutableSortedSet or ImmutableSortedDictionary created with StringComparer.Ordinal";
    private static readonly ImmutableArray<(string Kind, string Text)> Kinds =
    [
        ("clock", "the clock"), ("timezone", "the local time zone"), ("culture", "the current culture"),
        ("platform", "the platform"), ("hash", "a per-process hash seed"), ("random", "randomness"),
        ("global", "process-wide state"), (ChangesGlobal, "process-wide state that it changes")
    ];

    // The kind of a row with effect(global): the member writes state that every later use in the process reads.
    private const string ChangesGlobal = "effect(global)";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD8102];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            if (!CoreScope.HasAnyCoreInCompilation(start.Compilation))
                return;

            start.RegisterOperationAction(Analyze, OperationKind.PropertyReference, OperationKind.FieldReference,
                        OperationKind.Invocation, OperationKind.MethodReference, OperationKind.ObjectCreation, OperationKind.BinaryOperator,
                        OperationKind.UnaryOperator, OperationKind.Increment, OperationKind.Decrement, OperationKind.CompoundAssignment,
                        OperationKind.Conversion);
                    start.RegisterOperationAction(AnalyzeHashOrder, OperationKind.LocalReference, OperationKind.ParameterReference,
                        OperationKind.FieldReference, OperationKind.PropertyReference, OperationKind.Invocation, OperationKind.ArrayElementReference,
                        OperationKind.Conditional, OperationKind.Coalesce, OperationKind.SwitchExpression);
        });
    }

    /// <summary>
    ///     A hash-ordered collection whose key hashes differently in each process, used in a way whose result depends on
    ///     the enumeration order (docs/rules/WD8102.md).
    /// </summary>
    private static void AnalyzeHashOrder(OperationAnalysisContext context)
    {
        var operation = context.Operation;
        if (HashOrder.IsSource(operation, out var name) && CoreScope.IsInCore(context.ContainingSymbol)
                                                        && HashOrder.LetsOrderOut(operation, context.Compilation))
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8102, operation.Syntax.GetLocation(), name, HashOrderKind, HashOrderInstead));
    }

    private static void Analyze(OperationAnalysisContext context)
    {
        if (!CoreScope.IsInCore(context.ContainingSymbol))
            return;

        var operation = context.Operation;
        var uses = MemberUses.Of(operation);
        var kinds = new HashSet<string>();
        string? instead = null;
        foreach (var use in uses)
        {
            if (use.Row.EffectTargets.Contains(MemberRow.Global))
            {
                kinds.Add(ChangesGlobal);
                instead ??= use.Row.Instead;
            }

            // A row may state when the member reads none of its hidden inputs, such as a date format without a zone.
            if (!use.Row.Is(MemberClasses.Hidden)
                || use.Row.HiddenUnless is { } unless && PartialUseGuards.GuardsPrecondition(use, unless))
                continue;

            kinds.UnionWith(use.Row.HiddenKinds);
            instead ??= use.Row.Instead;
        }

        // WD8106 reports the current culture of a call with a culture-taking overload; one report is enough.
        if (kinds.Contains("culture") && operation is IInvocationOperation invocation
                                      && WD8106CurrentCultureAnalyzer.ReportedAt(invocation, context.Compilation,
                                          context.Options.AnalyzerConfigOptionsProvider) is not null)
            kinds.Remove("culture");

        // State that the member changes is also state it reads; the message names it once.
        if (kinds.Contains(ChangesGlobal))
            kinds.Remove("global");

        // The body of a GetHashCode override is the place for hash codes.
        if (kinds.Count == 1 && kinds.Contains("hash") && IsInHashCodeOverride(context.ContainingSymbol))
            return;

        if (kinds.Count > 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8102, uses[0].Location, uses[0].Name, Describe(kinds), instead));
            return;
        }

        ReportStateAndHashCodes(context, !uses.IsEmpty);
    }

    /// <summary>
    ///     Mutable static state of a Pure type, and a <c>GetHashCode</c> call that the member table does not cover: on a
    ///     core type, a source type, a Shell type or a type named in <c>ward_pure_apis</c>.
    /// </summary>
    private static void ReportStateAndHashCodes(OperationAnalysisContext context, bool hasRow)
    {
        var operation = context.Operation;
        var member = operation switch
        {
            IPropertyReferenceOperation property => (ISymbol)property.Property,
            IFieldReferenceOperation field => field.Field,
            IInvocationOperation invocation => invocation.TargetMethod,
            _ => null
        };

        if (member is null || InsideNameOf(operation))
            return;

        var pure = Purity.Classify(member.ContainingType, context.Options.AnalyzerConfigOptionsProvider, operation.Syntax.SyntaxTree)
                   == PurityClass.Pure;
        string kind;
        if (pure && IsMutableStatic(member))
            kind = "mutable static state";
        else if (!hasRow && operation is IInvocationOperation && member.Name == "GetHashCode" && !IsInHashCodeOverride(context.ContainingSymbol))
            kind = "a per-process hash seed or the object's identity";
        else
            return;

        var name = MemberSyntax.NameToken(operation.Syntax);
        if (name.RawKind != 0)
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD8102, name.GetLocation(), name.ValueText, kind, FromTheShell));
    }

    private static bool IsMutableStatic(ISymbol member)
    {
        return member is IFieldSymbol { IsStatic: true, IsConst: false, IsReadOnly: false, IsImplicitlyDeclared: false }
            or IPropertySymbol { IsStatic: true, SetMethod.IsInitOnly: false };
    }

    private static string Describe(HashSet<string> kinds)
    {
        var parts = new List<string>();
        foreach (var (kind, text) in Kinds)
            if (kinds.Contains(kind))
                parts.Add(text);

        return parts.Count == 1 ? parts[0] : string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " and " + parts[parts.Count - 1];
    }

    private static bool IsInHashCodeOverride(ISymbol? symbol)
    {
        for (var current = symbol; current is IMethodSymbol method; current = current.ContainingSymbol)
            if (method is { Name: "GetHashCode", IsOverride: true, Parameters.Length: 0 })
                return true;

        return false;
    }

    private static bool InsideNameOf(IOperation operation)
    {
        for (var parent = operation.Parent; parent is not null; parent = parent.Parent)
            if (parent is INameOfOperation)
                return true;

        return false;
    }
}
