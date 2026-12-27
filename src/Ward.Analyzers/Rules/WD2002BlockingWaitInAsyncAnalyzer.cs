using Ward.Functional;

namespace Ward.Rules;

/// <summary>
///     What holds a thread in async code until a task is done: `.Result`, `.Wait(…)`, `.GetAwaiter().GetResult()`,
///     `Task.WaitAll`, `Task.WaitAny` and `Thread.Sleep`. A lambda that `Task.Run` puts on a pool thread counts as async
///     code, since `Task.Run` takes an async one as well. Migrated from AL1305.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WD2002BlockingWaitInAsyncAnalyzer : WardAnalyzer {
    private static readonly string[] s_awaitables = [
        "System.Threading.Tasks.Task", "System.Threading.Tasks.Task`1", "System.Threading.Tasks.ValueTask", "System.Threading.Tasks.ValueTask`1",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable", "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable", "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1",
    ];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptors.WD2002];

    protected override void Register(AnalysisContext context) =>
        context.RegisterCompilationStartAction(static start => {
            if (Known.In(start.Compilation) is { } known) {
                start.RegisterSyntaxNodeAction(ctx => AnalyzeResult(ctx, known), SyntaxKind.SimpleMemberAccessExpression);
                start.RegisterSyntaxNodeAction(ctx => AnalyzeConditionalResult(ctx, known), SyntaxKind.MemberBindingExpression);
                start.RegisterSyntaxNodeAction(ctx => AnalyzeInvocation(ctx, known), SyntaxKind.InvocationExpression);
            }
        });

    private static void AnalyzeResult(SyntaxNodeAnalysisContext context, Known known) {
        var access = (MemberAccessExpressionSyntax)context.Node;
        if (access.Name.Identifier.Text == "Result" &&
            MayBeInAsyncOrTaskRun(access) &&
            known.IsAwaitable(context, access.Expression) &&
            !IsInsideNameOf(context, access)) {
            Report(context, known, access, access.Name.GetLocation(), ".Result", Await(access.Expression, access), "");
        }
    }

    private static void AnalyzeConditionalResult(SyntaxNodeAnalysisContext context, Known known) {
        var binding = (MemberBindingExpressionSyntax)context.Node;
        if (binding.Name.Identifier.Text == "Result" &&
            SyntaxFacts.EnclosingConditionalAccess(binding) is { } conditional &&
            MayBeInAsyncOrTaskRun(conditional) &&
            known.IsAwaitable(context, conditional.Expression)) {
            var resultType = context.SemanticModel.GetTypeInfo(binding, context.CancellationToken).Type;
            Report(context, known, conditional, binding.Name.GetLocation(), "?.Result",
                ConditionalAwaitValue(context, conditional.Expression, binding, resultType), "");
        }
    }

    private static bool MayBeInAsyncOrTaskRun(SyntaxNode node) {
        if (SyntaxFacts.IsInAsyncCode(node)) {
            return true;
        }

        for (var current = node.Parent; current is not null; current = current.Parent) {
            if (current is AnonymousFunctionExpressionSyntax) {
                return true;
            }

            if (current is MemberDeclarationSyntax or LocalFunctionStatementSyntax) {
                return false;
            }
        }

        return false;
    }

    private static bool IsInsideNameOf(SyntaxNodeAnalysisContext context, SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            if (current is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "nameof" } } invocation &&
                context.SemanticModel.GetOperation(invocation, context.CancellationToken) is INameOfOperation) {
                return true;
            }

            if (current is StatementSyntax or MemberDeclarationSyntax) {
                return false;
            }
        }

        return false;
    }

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, Known known) {
        var call = (InvocationExpressionSyntax)context.Node;
        SyntaxToken nameToken;
        ExpressionSyntax? receiver = null;
        var conditional = false;
        switch (call.Expression) {
            case MemberAccessExpressionSyntax access:
                nameToken = access.Name.Identifier;
                receiver = access.Expression;
                break;
            case MemberBindingExpressionSyntax binding when SyntaxFacts.EnclosingConditionalAccess(binding) is { } cond:
                nameToken = binding.Name.Identifier;
                receiver = cond.Expression;
                conditional = true;
                break;
            case SimpleNameSyntax simple:
                nameToken = simple.Identifier;
                break;
            default:
                return;
        }

        var place = nameToken.GetLocation();
        SyntaxNode waitNode = conditional ? SyntaxFacts.EnclosingConditionalAccess(call.Expression)! : call;
        if (nameToken.Text is not ("GetResult" or "Wait" or "WaitAll" or "WaitAny" or "Sleep") ||
            !MayBeInAsyncOrTaskRun(waitNode)) {
            return;
        }

        switch (nameToken.Text) {
            case "GetResult" when !conditional && receiver is not null &&
                                  SyntaxFacts.UnwrapExpression(receiver) is InvocationExpressionSyntax awaiterCall: {
                if (awaiterCall.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } awaiter &&
                    known.IsAwaitable(context, awaiter.Expression)) {
                    Report(context, known, call, place, ".GetAwaiter().GetResult()", Await(awaiter.Expression, call), "");
                } else if (awaiterCall.Expression is MemberBindingExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } awaiterBinding &&
                           SyntaxFacts.EnclosingConditionalAccess(awaiterBinding) is { } condAwait &&
                           known.IsAwaitable(context, condAwait.Expression)) {
                    var resultType = context.SemanticModel.GetTypeInfo(call, context.CancellationToken).Type;
                    var advice = resultType is null or { SpecialType: SpecialType.System_Void }
                        ? $"if ({Target(condAwait.Expression)} is {{ }} t) await t"
                        : ConditionalAwaitValue(context, condAwait.Expression, call, resultType);
                    Report(context, known, condAwait, place, "?.GetAwaiter().GetResult()", advice, "");
                }

                break;
            }
            case "Wait" when receiver is not null && Called(context, call) is { } wait && known.IsTask(wait.ContainingType): {
                var limit = Limit(context, known, call, wait, skip: 0);
                var shown = $"{(conditional ? "?." : ".")}Wait{SyntaxFacts.Quote(call.ArgumentList)}";
                var code = conditional
                    ? $"if ({Target(receiver)} is {{ }} t) await t{limit.Code}"
                    : $"await {Target(receiver)}{limit.Code}";
                Report(context, known, waitNode, place, shown, code, limit.Note);
                break;
            }
            case "WaitAll" or "WaitAny" when !conditional && Called(context, call) is { } wait && known.IsTask(wait.ContainingType): {
                var limit = Limit(context, known, call, wait, skip: 1);
                var arguments = wait.Parameters.Length == 1
                    ? SyntaxFacts.Quote(call.ArgumentList)
                    : FindArgument(call, wait, 0) is { } tasksArg
                        ? $"({SyntaxFacts.Quote(tasksArg.Expression)})"
                        : SyntaxFacts.Quote(call.ArgumentList);
                var note = nameToken.Text == "WaitAny" && IsUsed(call) ? ", which gives the task that came first and not its index" : "";
                var taskType = receiver is not null ? SyntaxFacts.Quote(receiver) : Spell(context, known.Task, call);
                var whenMethod = nameToken.Text == "WaitAll" ? "WhenAll" : "WhenAny";
                Report(context, known, call, place, $"Task.{nameToken.Text}",
                    $"await {taskType}.{whenMethod}{arguments}{limit.Code}", note + limit.Note);
                break;
            }
            case "Sleep" when !conditional && Called(context, call) is { } sleep && SymbolEqualityComparer.Default.Equals(sleep.ContainingType, known.Thread) && call.ArgumentList.Arguments.Count == 1: {
                var token = TokenInScope(context, known, call) is { } name ? $", {name}" : "";
                Report(context, known, call, call.GetLocation(), "Thread.Sleep",
                    $"await {Spell(context, known.Task, call)}.Delay({SyntaxFacts.Quote(call.ArgumentList.Arguments[0].Expression)}{token})", "");
                break;
            }
        }
    }

    private static void Report(SyntaxNodeAnalysisContext context, Known known, SyntaxNode wait, Location place, string shown, string code, string note) {
        if (CoreScope.IsInCore(context.ContainingSymbol)) {
            return;
        }

        var pool = false;
        if (!SyntaxFacts.IsInAsyncCode(wait)) {
            pool = IsInTaskRun(context, known, wait);
            if (!pool) {
                return;
            }
        }

        var before = SyntaxFacts.WhatForbidsAwaitAt(wait) is { } inside ? $" before the {inside}, since await does not compile in it" : "";
        var lambda = pool ? " and make the lambda async" : "";
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.WD2002, place, shown, $"'{code}'{before}{lambda}{note}"));
    }

    private static string Target(ExpressionSyntax task) =>
        SyntaxFacts.Quote(task) is var text && text.EndsWith("…", StringComparison.Ordinal) ? "<the task>" : text;

    private static string Await(ExpressionSyntax task, SyntaxNode waitNode) {
        var awaited = $"await {Target(task)}";
        return NeedsParentheses(waitNode) ? $"({awaited})" : awaited;
    }

    private static bool NeedsParentheses(SyntaxNode waitNode) => waitNode.Parent switch {
        MemberAccessExpressionSyntax member => member.Expression == waitNode,
        ElementAccessExpressionSyntax element => element.Expression == waitNode,
        ConditionalAccessExpressionSyntax conditional => conditional.Expression == waitNode,
        InvocationExpressionSyntax invocation => invocation.Expression == waitNode,
        PostfixUnaryExpressionSyntax => true,
        _ => false,
    };

    private static string ConditionalAwaitValue(SyntaxNodeAnalysisContext context, ExpressionSyntax task, SyntaxNode at, ITypeSymbol? resultType) {
        if (resultType is { IsValueType: true } && resultType.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T) {
            var typeName = resultType.ToMinimalDisplayString(context.SemanticModel, at.SpanStart);
            return $"{Target(task)} is {{ }} t ? ({typeName}?)await t : null";
        }

        return $"{Target(task)} is {{ }} t ? await t : null";
    }

    /// <summary>The time and token a wait ends at, as `WaitAsync` takes them, and what that changes: it throws.</summary>
    private static (string Code, string Note) Limit(SyntaxNodeAnalysisContext context, Known known, InvocationExpressionSyntax call, IMethodSymbol wait, int skip) {
        var code = new List<string>();
        var timed = false;
        for (var i = skip; i < wait.Parameters.Length; i++) {
            if (FindArgument(call, wait, i) is not { } matched) {
                continue;
            }

            var argument = SyntaxFacts.Quote(matched.Expression);
            var type = wait.Parameters[i].Type;
            if (type.SpecialType is SpecialType.System_Int32) {
                timed = true;
                code.Add($"{Spell(context, known.TimeSpan, call)}.FromMilliseconds({argument})");
            }
            else {
                timed |= known.IsTimeSpan(type);
                code.Add(argument);
            }
        }

        var note = !timed ? "" : IsUsed(call)
            ? ", and catch the TimeoutException it throws where the wait returned false"
            : ", which throws a TimeoutException where the wait returned false";
        return (code.Count == 0 ? "" : $".WaitAsync({string.Join(", ", code)})", note);
    }

    private static ArgumentSyntax? FindArgument(InvocationExpressionSyntax call, IMethodSymbol method, int parameterIndex) {
        var paramName = method.Parameters[parameterIndex].Name;
        foreach (var argument in call.ArgumentList.Arguments) {
            if (argument.NameColon?.Name.Identifier.ValueText == paramName) {
                return argument;
            }
        }

        if (parameterIndex < call.ArgumentList.Arguments.Count && call.ArgumentList.Arguments[parameterIndex].NameColon is null) {
            return call.ArgumentList.Arguments[parameterIndex];
        }

        return null;
    }

    private static bool IsUsed(InvocationExpressionSyntax call) => call.Parent is not ExpressionStatementSyntax;

    private static IMethodSymbol? Called(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax call) =>
        context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol as IMethodSymbol;

    private static string Spell(SyntaxNodeAnalysisContext context, INamedTypeSymbol? type, SyntaxNode at) =>
        type?.ToMinimalDisplayString(context.SemanticModel, at.SpanStart) ?? "?";

    // The token that is there to pass on, so the advice names no variable the code does not have.
    private static string? TokenInScope(SyntaxNodeAnalysisContext context, Known known, SyntaxNode at) {
        if (known.CancellationToken is null) {
            return null;
        }

        var crossedClosure = false;
        for (var current = at.Parent; current is not null; current = current.Parent) {
            switch (current) {
                case AnonymousFunctionExpressionSyntax lambda:
                    if (FindTokenParameter(context, known, lambda, at, crossedClosure) is { } lambdaToken) {
                        return lambdaToken;
                    }

                    if (lambda.Modifiers.Any(SyntaxKind.StaticKeyword)) {
                        return null;
                    }

                    crossedClosure = true;
                    break;
                case LocalFunctionStatementSyntax local:
                    if (FindTokenParameter(context, known, local, at, crossedClosure) is { } localToken) {
                        return localToken;
                    }

                    if (local.Modifiers.Any(SyntaxKind.StaticKeyword)) {
                        return null;
                    }

                    crossedClosure = true;
                    break;
                case BaseFieldDeclarationSyntax:
                    return null;
                case MemberDeclarationSyntax member when member is not TypeDeclarationSyntax:
                    if (FindTokenParameter(context, known, member, at, crossedClosure) is { } memberToken) {
                        return memberToken;
                    }

                    if (member.Modifiers.Any(SyntaxKind.StaticKeyword)) {
                        return null;
                    }

                    break;
                case TypeDeclarationSyntax typeDecl:
                    if ((!crossedClosure || typeDecl.Kind() is not (SyntaxKind.StructDeclaration or SyntaxKind.RecordStructDeclaration)) &&
                        typeDecl.ParameterList is { } ctorParams) {
                        foreach (var parameter in ctorParams.Parameters) {
                            if (context.SemanticModel.GetDeclaredSymbol(parameter, context.CancellationToken) is { } symbol &&
                                known.IsCancellationToken(symbol.Type) &&
                                (!crossedClosure || symbol.RefKind == RefKind.None) &&
                                ResolvesTo(context, at, symbol)) {
                                return FormatIdentifier(symbol.Name);
                            }
                        }
                    }

                    return null;
            }
        }

        return null;
    }

    private static string? FindTokenParameter(SyntaxNodeAnalysisContext context, Known known, SyntaxNode declaration, SyntaxNode at, bool crossedClosure) {
        if (context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is not IMethodSymbol method) {
            return null;
        }

        foreach (var parameter in method.Parameters) {
            if (known.IsCancellationToken(parameter.Type) &&
                (!crossedClosure || parameter.RefKind == RefKind.None) &&
                ResolvesTo(context, at, parameter)) {
                return FormatIdentifier(parameter.Name);
            }
        }

        return null;
    }

    private static bool ResolvesTo(SyntaxNodeAnalysisContext context, SyntaxNode at, IParameterSymbol parameter) {
        var found = context.SemanticModel.LookupSymbols(at.SpanStart, name: parameter.Name);
        return found.Length == 1 && SymbolEqualityComparer.Default.Equals(found[0], parameter);
    }

    private static string FormatIdentifier(string name) =>
        Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    // `Task.Run(() => LoadAsync().Result)` holds the pool thread it was given until the pool has another one to
    // finish the load on. `Task.Run(async () => await LoadAsync())` has the same type and holds none.
    private static bool IsInTaskRun(SyntaxNodeAnalysisContext context, Known known, SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            switch (current) {
                case AnonymousFunctionExpressionSyntax lambda:
                    SyntaxNode argExpr = lambda;
                    while (argExpr.Parent is ParenthesizedExpressionSyntax parenthesized) {
                        argExpr = parenthesized;
                    }

                    return argExpr.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax run } &&
                           run.Expression is (MemberAccessExpressionSyntax { Name.Identifier.Text: "Run" } or SimpleNameSyntax { Identifier.Text: "Run" }) &&
                           Called(context, run) is { } method && known.IsTask(method.ContainingType);
                case MemberDeclarationSyntax or LocalFunctionStatementSyntax:
                    return false;
            }
        }

        return false;
    }

    private sealed class Known(
        INamedTypeSymbol task,
        INamedTypeSymbol? thread,
        INamedTypeSymbol? timeSpan,
        INamedTypeSymbol? cancellationToken,
        ImmutableArray<INamedTypeSymbol> awaitables) {
        public INamedTypeSymbol Task { get; } = task;
        public INamedTypeSymbol? Thread { get; } = thread;
        public INamedTypeSymbol? TimeSpan { get; } = timeSpan;
        public INamedTypeSymbol? CancellationToken { get; } = cancellationToken;

        public static Known? In(Compilation compilation) =>
            compilation.GetTypeByMetadataName(s_awaitables[0]) is { } task
                ? new Known(
                    task,
                    compilation.GetTypeByMetadataName("System.Threading.Thread"),
                    compilation.GetTypeByMetadataName("System.TimeSpan"),
                    compilation.GetTypeByMetadataName("System.Threading.CancellationToken"),
                    [.. s_awaitables.Select(compilation.GetTypeByMetadataName).OfType<INamedTypeSymbol>()])
                : null;

        public bool IsTask(INamedTypeSymbol? type) => SymbolEqualityComparer.Default.Equals(type, Task);

        public bool IsTimeSpan(ITypeSymbol? type) => TimeSpan is not null && SymbolEqualityComparer.Default.Equals(type, TimeSpan);

        public bool IsCancellationToken(ITypeSymbol? type) => CancellationToken is not null && SymbolEqualityComparer.Default.Equals(type, CancellationToken);

        public bool IsAwaitable(SyntaxNodeAnalysisContext context, ExpressionSyntax expression) {
            var type = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type;
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments.Length: 1 } nullable) {
                type = nullable.TypeArguments[0];
            }

            return type is INamedTypeSymbol named && SyntaxFacts.Contains(awaitables, named.OriginalDefinition);
        }
    }
}
