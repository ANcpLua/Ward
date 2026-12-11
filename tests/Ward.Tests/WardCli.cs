using System.Diagnostics;

namespace Ward.Tests;

internal sealed record CliResult(int ExitCode, string Output, string Error) {
    public override string ToString() => $"exit {ExitCode}\n--- stdout\n{Output}\n--- stderr\n{Error}";
}

/// <summary>Runs the `ward` built beside the tests as its own process, the way an agent's shell runs it.</summary>
internal static class WardCli {
    private static readonly string s_dll = Path.Combine(AppContext.BaseDirectory, "ward.dll");

    /// <summary>
    /// With <paramref name="input"/> null, stdin stays an open pipe nobody writes to, as in an agent's
    /// shell tool; otherwise the input is written and stdin closed.
    /// </summary>
    public static async Task<CliResult> RunAsync(string directory, IReadOnlyList<string> args, string? input, TimeSpan timeout, CancellationToken cancellationToken) {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host) {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(s_dll);
        foreach (var arg in args) {
            start.ArgumentList.Add(arg);
        }

        // A build that `ward check` starts must not pick up the MSBuild of the run that started the tests.
        foreach (var key in start.Environment.Keys.Where(static key => key.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList()) {
            start.Environment.Remove(key);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        if (input is not null) {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try {
            await process.WaitForExitAsync(limit.Token);
        } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"`ward {string.Join(' ', args)}` did not end within {timeout.TotalSeconds:0} s.");
        }

        return new CliResult(process.ExitCode, await output, await error);
    }
}

/// <summary>A scratch directory for one test, removed after it.</summary>
internal sealed class ScratchDirectory : IDisposable {
    public string Path { get; } = Directory.CreateTempSubdirectory("ward-tests-").FullName;

    public string Write(string relative, string content) {
        var file = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
