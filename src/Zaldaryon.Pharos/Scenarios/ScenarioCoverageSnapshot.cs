using System.Diagnostics;
using System.Text.Json;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>Writes an isolated coverage snapshot for one Pharos scenario when requested by pharos run.</summary>
internal static class ScenarioCoverageSnapshot
{
    private static readonly SemaphoreSlim s_gate = new(1, 1);
    private static int s_index;

    public static async ValueTask CaptureAsync(string fullyQualifiedName, string displayName)
    {
        string? toolPath = Environment.GetEnvironmentVariable("PHAROS_COVERAGE_TOOL_PATH");
        string? sessionId = Environment.GetEnvironmentVariable("PHAROS_COVERAGE_SESSION_ID");
        string? directory = Environment.GetEnvironmentVariable("PHAROS_COVERAGE_SNAPSHOT_DIRECTORY");
        if (Environment.GetEnvironmentVariable("PHAROS_COVERAGE_PER_TEST") != "1"
            || string.IsNullOrWhiteSpace(toolPath) || string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(directory)) return;

        await s_gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(directory);
            int index = Interlocked.Increment(ref s_index);
            string fileName = $"scenario-{index:D5}.cobertura.xml";
            string snapshotPath = Path.Combine(directory, fileName);
            CoverageToolResult result = await RunSnapshotAsync(toolPath, sessionId, snapshotPath).ConfigureAwait(false);
            if (result.ExitCode != 0 || !File.Exists(snapshotPath))
            {
                await RecordErrorAsync(directory, $"Snapshot {index} for {fullyQualifiedName} failed: {result.Output}").ConfigureAwait(false);
                return;
            }

            string metadata = JsonSerializer.Serialize(new ScenarioCoverageSnapshotMetadata(
                fileName, fullyQualifiedName, displayName));
            await File.AppendAllTextAsync(Path.Combine(directory, "scenarios.jsonl"), metadata + Environment.NewLine).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await RecordErrorAsync(directory, exception.Message).ConfigureAwait(false);
        }
        finally
        {
            s_gate.Release();
        }
    }

    private static async Task<CoverageToolResult> RunSnapshotAsync(string toolPath, string sessionId, string snapshotPath)
    {
        ProcessStartInfo start = new(toolPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in new[] { "snapshot", sessionId, "--output", snapshotPath, "--reset", "--nologo" })
            start.ArgumentList.Add(argument);
        start.Environment["DOTNET_COVERAGE_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_COVERAGE_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        using Process process = new() { StartInfo = start };
        process.Start();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            return new CoverageToolResult(-1, "Snapshot request timed out.");
        }

        string[] output = await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        return new CoverageToolResult(process.ExitCode, string.Join(Environment.NewLine, output.Where(line => !string.IsNullOrWhiteSpace(line))));
    }

    private static async Task RecordErrorAsync(string directory, string message)
    {
        try { await File.AppendAllTextAsync(Path.Combine(directory, "coverage-errors.txt"), message + Environment.NewLine).ConfigureAwait(false); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private sealed record CoverageToolResult(int ExitCode, string Output);
}

internal sealed record ScenarioCoverageSnapshotMetadata(string File, string FullyQualifiedName, string DisplayName);
