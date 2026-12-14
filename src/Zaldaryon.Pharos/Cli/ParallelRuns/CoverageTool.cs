using System.Collections.Concurrent;
using System.Diagnostics;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

internal static class CoverageTool
{
    public static string? Find(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath)) return File.Exists(overridePath) ? Path.GetFullPath(overridePath) : null;

        string[] names = OperatingSystem.IsWindows()
            ? ["dotnet-coverage.exe", "dotnet-coverage"]
            : ["dotnet-coverage"];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string name in names)
            {
                string candidate = Path.Combine(directory, name);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }
        return null;
    }

    public static void ConfigureEnvironment(ProcessStartInfo start)
    {
        start.Environment["DOTNET_COVERAGE_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_COVERAGE_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
    }

    public static async Task<ToolResult> RunAsync(string toolPath, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        ProcessStartInfo start = new(toolPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        ConfigureEnvironment(start);

        using Process process = new() { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new ToolResult(-1, exception.Message);
        }

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(ct);
        Task<string> stderr = process.StandardError.ReadToEndAsync(ct);
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            string output = await ReadOutputAsync(stdout, stderr).ConfigureAwait(false);
            return new ToolResult(-1, ct.IsCancellationRequested ? output + "\nThe run was cancelled." : output + "\nThe dotnet-coverage command timed out.");
        }

        return new ToolResult(process.ExitCode, await ReadOutputAsync(stdout, stderr).ConfigureAwait(false));
    }

    private static async Task<string> ReadOutputAsync(Task<string> stdout, Task<string> stderr)
    {
        try
        {
            string[] output = await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return string.Join(Environment.NewLine, output.Where(text => !string.IsNullOrWhiteSpace(text)));
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
            return exception.Message;
        }
    }

    private static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }

    internal sealed record ToolResult(int ExitCode, string Output)
    {
        public bool Succeeded => ExitCode == 0;
    }
}

internal sealed class CoverageCollector : IAsyncDisposable
{
    private static readonly TimeSpan s_startTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_commandTimeout = TimeSpan.FromSeconds(30);
    private readonly Process _process;
    private readonly Task _stdout;
    private readonly Task _stderr;
    private readonly TaskCompletionSource _ready;
    private readonly ConcurrentQueue<string> _output;
    private bool _stopped;

    public string ToolPath { get; }
    public string SessionId { get; }
    public string OutputPath { get; }

    private CoverageCollector(string toolPath, string sessionId, string outputPath, Process process, Task stdout, Task stderr,
        TaskCompletionSource ready, ConcurrentQueue<string> output)
    {
        ToolPath = toolPath;
        SessionId = sessionId;
        OutputPath = outputPath;
        _process = process;
        _stdout = stdout;
        _stderr = stderr;
        _ready = ready;
        _output = output;
    }

    public static async Task<CoverageCollector> StartAsync(string toolPath, CoverageSettings settings, string settingsPath,
        string outputPath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        settings.Write(settingsPath);
        string sessionId = Guid.NewGuid().ToString("N");
        ProcessStartInfo start = new(toolPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
        };
        foreach (string argument in new[]
        {
            "collect", "--session-id", sessionId, "--server-mode", "--settings", settingsPath,
            "--output", outputPath, "--output-format", "cobertura", "--nologo",
        }) start.ArgumentList.Add(argument);
        CoverageTool.ConfigureEnvironment(start);

        Process process = new() { StartInfo = start, EnableRaisingEvents = true };
        CoverageCollector? collector = null;
        try
        {
            if (!process.Start()) throw new InvalidOperationException("dotnet-coverage did not start its collection server.");
            process.StandardInput.Close();
            TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ConcurrentQueue<string> output = new();
            Task stdout = DrainAsync(process.StandardOutput, line =>
            {
                output.Enqueue(line);
                if (line.Contains(sessionId, StringComparison.Ordinal)) ready.TrySetResult();
            });
            Task stderr = DrainAsync(process.StandardError, output.Enqueue);
            collector = new CoverageCollector(toolPath, sessionId, outputPath, process, stdout, stderr, ready, output);
            await collector.WaitUntilReadyAsync(ct).ConfigureAwait(false);
            await collector.VerifyReadyAsync(ct).ConfigureAwait(false);
            return collector;
        }
        catch (Exception exception)
        {
            if (collector != null) await collector.DisposeAsync().ConfigureAwait(false);
            else
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception killError) when (killError is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                process.Dispose();
            }

            if (exception is RunCommand.RunSetupException) throw;
            throw new RunCommand.RunSetupException($"Could not start dotnet-coverage collection: {exception.Message}");
        }
    }

    private async Task WaitUntilReadyAsync(CancellationToken ct)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(s_startTimeout);
        Task exited = _process.WaitForExitAsync(CancellationToken.None);
        Task timeout = Task.Delay(Timeout.InfiniteTimeSpan, limit.Token);
        Task completed = await Task.WhenAny(_ready.Task, exited, timeout).ConfigureAwait(false);
        if (completed == _ready.Task) return;
        if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
        string details = OutputTail();
        throw new RunCommand.RunSetupException(completed == exited
            ? $"dotnet-coverage exited before its collector was ready. {details}"
            : $"dotnet-coverage did not become ready within {s_startTimeout.TotalSeconds:0} seconds. {details}");
    }

    private async Task VerifyReadyAsync(CancellationToken ct)
    {
        string probePath = OutputPath + ".ready-" + Guid.NewGuid().ToString("N") + ".cobertura.xml";
        CoverageTool.ToolResult probe = await CoverageTool.RunAsync(ToolPath,
            ["snapshot", SessionId, "--output", probePath, "--reset", "--nologo"], s_commandTimeout, ct).ConfigureAwait(false);
        try
        {
            if (!probe.Succeeded || !File.Exists(probePath))
                throw new RunCommand.RunSetupException($"dotnet-coverage reported a session id but did not accept a snapshot request. {probe.Output} {OutputTail()}");
        }
        finally
        {
            if (File.Exists(probePath)) File.Delete(probePath);
        }
    }

    public async Task ShutdownAsync(CancellationToken ct)
    {
        if (_stopped) return;
        CoverageTool.ToolResult shutdown = await CoverageTool.RunAsync(ToolPath,
            ["shutdown", SessionId, "--nologo"], s_commandTimeout, ct).ConfigureAwait(false);
        if (!shutdown.Succeeded)
        {
            Kill(_process);
            _stopped = true;
            throw new RunCommand.RunSetupException($"Could not shut down dotnet-coverage session {SessionId}: {shutdown.Output} {OutputTail()}");
        }

        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(s_commandTimeout);
        try
        {
            await _process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(_process);
            _stopped = true;
            throw new RunCommand.RunSetupException($"dotnet-coverage session {SessionId} did not exit after shutdown. {OutputTail()}");
        }

        _stopped = true;
        await Task.WhenAll(_stdout, _stderr).ConfigureAwait(false);
        if (_process.ExitCode != 0 || !File.Exists(OutputPath))
            throw new RunCommand.RunSetupException($"dotnet-coverage session {SessionId} did not produce its Cobertura report. {OutputTail()}");
    }

    public async ValueTask DisposeAsync()
    {
        if (!_stopped) Kill(_process);
        try { await Task.WhenAll(_stdout, _stderr).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException) { }
        _process.Dispose();
    }

    private string OutputTail() => string.Join(Environment.NewLine, _output.TakeLast(20));

    private static async Task DrainAsync(StreamReader reader, Action<string> receive)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line) receive(line);
    }

    private static void Kill(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }
}
