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
                start.RegisterSyntaxNodeAction(ctx => AnalyzeInvocation(ctx, known), SyntaxKind.InvocationExpression);
            }
        });

    private static void AnalyzeResult(SyntaxNodeAnalysisContext context, Known known) {
        var access = (MemberAccessExpressionSyntax)context.Node;
        if (access.Name.Identifier.Text == "Result" && !IsInsideNameOf(context, access) && known.IsAwaitable(context, access.Expression)) {
            Report(context, known, access, access.Name.GetLocation(), ".Result", Await(access.Expression), "");
        }
    }

    private static bool IsInsideNameOf(SyntaxNodeAnalysisContext context, SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            if (current is InvocationExpressionSyntax invocation &&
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
        if (call.Expression is not MemberAccessExpressionSyntax access) {
            return;
        }

        var place = access.Name.GetLocation();
        switch (access.Name.Identifier.Text) {
            case "GetResult" when SyntaxFacts.WithoutParentheses(access.Expression) is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetAwaiter" } awaiter } &&
                                  known.IsAwaitable(context, awaiter.Expression):
                Report(context, known, call, place, ".GetAwaiter().GetResult()", Await(awaiter.Expression), "");
                break;
            case "Wait" when Called(context, call) is { } wait && known.IsTask(wait.ContainingType): {
                var limit = Limit(context, call, wait, skip: 0);
                Report(context, known, call, place, $".Wait{SyntaxFacts.Quote(call.ArgumentList)}", Await(access.Expression) + limit.Code, limit.Note);
                break;
            }
            case "WaitAll" or "WaitAny" when Called(context, call) is { } wait && known.IsTask(wait.ContainingType): {
                var limit = Limit(context, call, wait, skip: 1);
                var arguments = wait.Parameters.Length == 1
                    ? SyntaxFacts.Quote(call.ArgumentList)
                    : FindArgument(call, wait, 0) is { } tasksArg
                        ? $"({SyntaxFacts.Quote(tasksArg.Expression)})"
                        : SyntaxFacts.Quote(call.ArgumentList);
                var note = access.Name.Identifier.Text == "WaitAny" && IsUsed(call) ? ", which gives the task that came first and not its index" : "";
                Report(context, known, call, place, $"Task.{access.Name.Identifier.Text}",
                    $"await {SyntaxFacts.Quote(access.Expression)}.{access.Name.Identifier.Text.Replace("Wait", "When")}{arguments}{limit.Code}", note + limit.Note);
                break;
            }
            case "Sleep" when Called(context, call) is { } sleep && SymbolEqualityComparer.Default.Equals(sleep.ContainingType, known.Thread) && call.ArgumentList.Arguments.Count == 1:
                var token = TokenInScope(context, call) is { } name ? $", {name}" : "";
                Report(context, known, call, call.GetLocation(), "Thread.Sleep",
                    $"await {Spell(context, known.Task, call)}.Delay({SyntaxFacts.Quote(call.ArgumentList.Arguments[0].Expression)}{token})", "");
                break;
        }
    }

    private static void Report(SyntaxNodeAnalysisContext context, Known known, SyntaxNode wait, Location place, string shown, string code, string note) {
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

    private static string Await(ExpressionSyntax task) {
        var text = SyntaxFacts.Quote(task);
        return text.EndsWith("…", StringComparison.Ordinal) ? "await <the task>" : $"await {text}";
    }

    /// <summary>The time and token a wait ends at, as `WaitAsync` takes them, and what that changes: it throws.</summary>
    private static (string Code, string Note) Limit(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax call, IMethodSymbol wait, int skip) {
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
                code.Add($"{Spell(context, context.Compilation.GetTypeByMetadataName("System.TimeSpan"), call)}.FromMilliseconds({argument})");
            }
            else {
                timed |= type.Name == "TimeSpan";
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
    private static string? TokenInScope(SyntaxNodeAnalysisContext context, SyntaxNode at) {
        var staticBarrier = InnermostStaticFunction(at);
        foreach (var symbol in context.SemanticModel.LookupSymbols(at.SpanStart)) {
            if (symbol is IParameterSymbol { Type: { Name: "CancellationToken", ContainingNamespace: { Name: "Threading", ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } } } parameter &&
                (staticBarrier is null || DeclaredInside(parameter, staticBarrier))) {
                return parameter.Name;
            }
        }

        return null;
    }

    private static SyntaxNode? InnermostStaticFunction(SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            if (current is AnonymousFunctionExpressionSyntax lambda && lambda.Modifiers.Any(SyntaxKind.StaticKeyword)) {
                return lambda;
            }

            if (current is LocalFunctionStatementSyntax local && local.Modifiers.Any(SyntaxKind.StaticKeyword)) {
                return local;
            }

            if (current is MemberDeclarationSyntax) {
                return null;
            }
        }

        return null;
    }

    private static bool DeclaredInside(IParameterSymbol parameter, SyntaxNode scope) {
        foreach (var reference in parameter.DeclaringSyntaxReferences) {
            if (scope.Span.Contains(reference.Span)) {
                return true;
            }
        }

        return false;
    }

    // `Task.Run(() => LoadAsync().Result)` holds the pool thread it was given until the pool has another one to
    // finish the load on. `Task.Run(async () => await LoadAsync())` has the same type and holds none.
    private static bool IsInTaskRun(SyntaxNodeAnalysisContext context, Known known, SyntaxNode node) {
        for (var current = node.Parent; current is not null; current = current.Parent) {
            switch (current) {
                case AnonymousFunctionExpressionSyntax lambda:
                    return lambda.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "Run" } } run } &&
                           Called(context, run) is { } method && known.IsTask(method.ContainingType);
                case MemberDeclarationSyntax or LocalFunctionStatementSyntax:
                    return false;
            }
        }

        return false;
    }

    private sealed class Known(INamedTypeSymbol task, INamedTypeSymbol? thread, ImmutableArray<INamedTypeSymbol> awaitables) {
        public INamedTypeSymbol Task { get; } = task;
        public INamedTypeSymbol? Thread { get; } = thread;

        public static Known? In(Compilation compilation) =>
            compilation.GetTypeByMetadataName(s_awaitables[0]) is { } task
                ? new Known(task, compilation.GetTypeByMetadataName("System.Threading.Thread"), [.. s_awaitables.Select(compilation.GetTypeByMetadataName).OfType<INamedTypeSymbol>()])
                : null;

        public bool IsTask(INamedTypeSymbol? type) => SymbolEqualityComparer.Default.Equals(type, Task);

        public bool IsAwaitable(SyntaxNodeAnalysisContext context, ExpressionSyntax expression) =>
            context.SemanticModel.GetTypeInfo(expression, context.CancellationToken).Type is INamedTypeSymbol type &&
            awaitables.Contains(type.OriginalDefinition, SymbolEqualityComparer.Default);
    }
}
