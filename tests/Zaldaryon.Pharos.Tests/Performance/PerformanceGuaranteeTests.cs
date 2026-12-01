using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Timing;

namespace Zaldaryon.Pharos.Tests.Performance;

/// <summary>End-to-end performance gates on the Linux Mesa llvmpipe testbed.</summary>
[Collection("Sequential")]
[Trait("Category", "PerformanceGate")]
public sealed class PerformanceGuaranteeTests
{
    private const int ChunkSize = 32;
    private const int RollbackWindows = 200;
    private const double Megabyte = 1024 * 1024;
    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    [Fact]
    public async Task LinuxLlvmPipeWorkloads_MeetPublishedBudgets_AndWriteReport()
    {
        Assert.True(OperatingSystem.IsLinux(), "The performance contract is measured on Linux.");

        string gameVersion = RequiredEnvironment("PHAROS_PERFORMANCE_GAME_VERSION");
        string reportPath = RequiredEnvironment("PHAROS_PERFORMANCE_RESULTS");
        DateTimeOffset startedAtUtc = DateTimeOffset.UtcNow;
        string baselinePath = FindRepositoryFile("pharos-baselines.json");
        using JsonDocument baselineDocument = JsonDocument.Parse(File.ReadAllText(baselinePath));
        JsonElement guarantees = baselineDocument.RootElement.GetProperty("guarantees");
        Assert.Equal(gameVersion, guarantees.GetProperty("gameVersion").GetString());

        string calibrationStatus = guarantees.GetProperty("calibration").GetProperty("status").GetString() ?? "";
        Assert.Contains(calibrationStatus, new[] { "pending", "verified" });
        bool enforceLimits = calibrationStatus == "verified";

        int sampleCount = guarantees.GetProperty("sampleCount").GetInt32();
        int warmupSamples = guarantees.GetProperty("warmupSamples").GetInt32();
        Assert.True(sampleCount >= 20, "The p95 gate requires at least 20 measured samples.");
        Assert.True(warmupSamples >= 1, "At least one warm-up sample is required.");

        List<double> serverBootSeconds = await MeasureServerBootAsync(sampleCount, warmupSamples);

        using EmbeddedServerHost server = EmbeddedServerHost.Boot(WorldOptions("PharosPerformanceJoin", listenPort: 0));
        using Process process = Process.GetCurrentProcess();
        using CancellationTokenSource stopServerTicks = new();
        Task serverTicks = TickServerAsync(server, stopServerTicks.Token);
        List<ClientSample> clientSamples;
        try
        {
            clientSamples = await MeasureClientJoinSamplesAsync(server, sampleCount, warmupSamples, serverTicks);
        }
        finally
        {
            stopServerTicks.Cancel();
            await serverTicks;
        }

        RendererSample renderer = clientSamples[0].Renderer;
        List<double> clientJoinSeconds = clientSamples.Select(sample => sample.JoinSeconds).ToList();
        List<double> workingSetAfterJoinMb = clientSamples.Select(sample => sample.WorkingSetMb).ToList();
        Assert.Equal(sampleCount, clientJoinSeconds.Count);
        Assert.Equal(sampleCount, workingSetAfterJoinMb.Count);

        List<double> rollbackSeconds = [];
        double workingSetGrowthMb = await MeasureRollbackAsync(server, process, sampleCount, warmupSamples, rollbackSeconds);

        List<GateMetric> metrics =
        [
            TimingMetric("server.boot.superflat.noMods", "seconds", serverBootSeconds, ReadLimit(guarantees, "server.boot.superflat.noMods", "p95Seconds"), enforceLimits),
            TimingMetric("client.engine.join", "seconds", clientJoinSeconds, ReadLimit(guarantees, "client.engine.join", "p95Seconds"), enforceLimits),
            TimingMetric("rollback.3x3", "seconds", rollbackSeconds, ReadLimit(guarantees, "rollback.3x3", "p95Seconds"), enforceLimits),
            MaximumMetric("process.workingSetMb", "MiB", workingSetAfterJoinMb, ReadLimit(guarantees, "process.workingSetMb", "max"), enforceLimits),
            MaximumMetric("process.workingSetGrowthAfter200RollbacksMb", "MiB", [workingSetGrowthMb], ReadLimit(guarantees, "process.workingSetGrowthAfter200RollbacksMb", "max"), enforceLimits)
        ];

        PerformanceReport report = new(
            SchemaVersion: 1,
            StartedAtUtc: startedAtUtc,
            SourceCommit: Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "working-tree",
            PharosVersion: typeof(EmbeddedServerHost).Assembly.GetName().Version?.ToString() ?? "unknown",
            GameVersion: gameVersion,
            Runtime: RuntimeInformation.FrameworkDescription,
            OperatingSystem: RuntimeInformation.OSDescription,
            Architecture: RuntimeInformation.ProcessArchitecture.ToString(),
            RunnerImage: Environment.GetEnvironmentVariable("ImageOS") ?? "local",
            RunnerImageVersion: Environment.GetEnvironmentVariable("ImageVersion") ?? "unknown",
            Renderer: renderer,
            SampleCount: sampleCount,
            WarmupSamples: warmupSamples,
            RollbacksInMemoryWindow: RollbackWindows,
            Resolution: "640x360",
            BudgetEnforcement: enforceLimits ? "enforced" : "calibration-pending",
            Metrics: metrics);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, s_jsonOptions));

        foreach (GateMetric metric in metrics)
        {
            if (metric.Enforced)
            {
                Assert.True(metric.Passed == true, metric.FormatFailure());
            }
        }
    }

    private static async Task<List<double>> MeasureServerBootAsync(int sampleCount, int warmupSamples)
    {
        List<double> timings = [];
        for (int sample = 0; sample < warmupSamples + sampleCount; sample++)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            using (EmbeddedServerHost.Boot(WorldOptions($"PharosPerformanceBoot{sample:D2}")))
            {
                elapsed.Stop();
                if (sample >= warmupSamples)
                {
                    timings.Add(elapsed.Elapsed.TotalSeconds);
                }
            }

            await Task.Yield();
        }

        return timings;
    }

    private static async Task<double> MeasureRollbackAsync(
        EmbeddedServerHost server,
        Process process,
        int sampleCount,
        int warmupSamples,
        List<double> timings)
    {
        Vec3d spawn = server.DefaultSpawnPosition.XYZ;
        int minX = ((((int)Math.Floor(spawn.X)) >> 5) + 8) << 5;
        int minZ = ((((int)Math.Floor(spawn.Z)) >> 5) + 8) << 5;
        int y = (int)Math.Floor(spawn.Y);
        BlockPos min = new(minX, y, minZ);
        BlockPos max = new(minX + 3 * ChunkSize - 1, y, minZ + 3 * ChunkSize - 1);

        IReadOnlyList<ChunkPos> loaded = await server.EnsureChunksLoadedAsync(min, max);
        Assert.Equal(9, loaded.Count);

        BlockPos[] markers = Enumerable.Range(0, 3)
            .SelectMany(x => Enumerable.Range(0, 3).Select(z => new BlockPos(minX + x * ChunkSize + 16, y, minZ + z * ChunkSize + 16)))
            .ToArray();
        (int Granite, int[] OriginalBlocks, bool[] ChunksLoaded) worldState = server.RunOnGameThread(() =>
        {
            int graniteId = server.Api.World.GetBlock(new AssetLocation("game:rock-granite"))?.BlockId
                ?? throw new InvalidOperationException("Vintage Story has no game:rock-granite block.");
            int[] original = markers.Select(position => server.Api.World.BlockAccessor.GetBlock(position).BlockId).ToArray();
            bool[] chunksLoaded = markers.Select(position => server.Api.World.BlockAccessor.GetChunk(
                position.X >> 5, position.Y >> 5, position.Z >> 5) != null).ToArray();
            return (graniteId, original, chunksLoaded);
        });
        Assert.All(worldState.ChunksLoaded, isLoaded => Assert.True(isLoaded));
        int granite = worldState.Granite;
        int[] originalBlocks = worldState.OriginalBlocks;
        int[] changedBlocks = originalBlocks.Select(original => original == granite ? 0 : granite).ToArray();
        WorldSnapshot snapshot = CaptureChunkSnapshot(server, loaded);

        void DirtyArea()
        {
            server.RunOnGameThread(() =>
            {
                for (int i = 0; i < markers.Length; i++)
                {
                    server.Api.World.BlockAccessor.SetBlock(changedBlocks[i], markers[i]);
                }
            });
        }

        int RestoreArea() => server.RestoreChunkSnapshot(snapshot);

        for (int sample = 0; sample < warmupSamples + sampleCount; sample++)
        {
            DirtyArea();
            Stopwatch elapsed = Stopwatch.StartNew();
            int restored = RestoreArea();
            elapsed.Stop();
            Assert.Equal(9, restored);
            if (sample >= warmupSamples)
            {
                timings.Add(elapsed.Elapsed.TotalSeconds);
            }
        }

        ForceFullCollection();
        process.Refresh();
        long before = process.WorkingSet64;
        for (int rollback = 0; rollback < RollbackWindows; rollback++)
        {
            DirtyArea();
            Assert.Equal(9, RestoreArea());
        }

        ForceFullCollection();
        process.Refresh();
        long after = process.WorkingSet64;
        return (after - before) / Megabyte;
    }

    private static WorldSnapshot CaptureChunkSnapshot(EmbeddedServerHost server, IReadOnlyList<ChunkPos> chunks)
    {
        HashSet<(int X, int Y, int Z)> targetPositions = chunks
            .Select(chunk => (chunk.X, chunk.Y, chunk.Z))
            .ToHashSet();
        Assert.Equal(9, targetPositions.Count);

        WorldSnapshot fullSnapshot = server.TakeSnapshot();
        HashSet<long> targetIndices = fullSnapshot.ChunkData
            .Where(entry =>
            {
                Vintagestory.Common.Database.ChunkPos position = server.Server.WorldMap.ChunkPosFromChunkIndex3D(entry.Key);
                return targetPositions.Contains((position.X, position.Y, position.Z));
            })
            .Select(entry => entry.Key)
            .ToHashSet();
        Assert.Equal(9, targetIndices.Count);
        HashSet<(int X, int Y, int Z)> capturedPositions = targetIndices
            .Select(index => server.Server.WorldMap.ChunkPosFromChunkIndex3D(index))
            .Select(position => (position.X, position.Y, position.Z))
            .ToHashSet();
        Assert.True(targetPositions.SetEquals(capturedPositions), "The rollback snapshot must contain only the nine target chunks.");

        HashSet<long> targetMapChunkIndices = targetIndices
            .Select(server.Server.WorldMap.ChunkIndex3dToIndex2d)
            .ToHashSet();
        Assert.Equal(9, targetMapChunkIndices.Count);
        WorldSnapshot snapshot = fullSnapshot.CreateChunkOnly(targetIndices, targetMapChunkIndices);
        Assert.Equal(9, snapshot.ChunkData.Count);
        return snapshot;
    }

    private static void ForceFullCollection()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
    }

    private static async Task<List<ClientSample>> MeasureClientJoinSamplesAsync(
        EmbeddedServerHost server,
        int sampleCount,
        int warmupSamples,
        Task serverTicks)
    {
        Assert.NotNull(server.Port);
        string projectPath = FindRepositoryFile("Zaldaryon.Pharos.Tests.csproj");
        string tempDirectory = Path.Combine(Path.GetTempPath(), "pharos-performance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        List<ClientSample> samples = [];

        try
        {
            for (int sample = 0; sample < warmupSamples + sampleCount; sample++)
            {
                if (serverTicks.IsFaulted)
                {
                    await serverTicks;
                }

                string samplePath = Path.Combine(tempDirectory, $"client-{sample:D2}.json");
                string resultsPath = Path.Combine(tempDirectory, $"trx-{sample:D2}");
                ProcessStartInfo start = new("dotnet")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                start.ArgumentList.Add("test");
                start.ArgumentList.Add(projectPath);
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add("Release");
                start.ArgumentList.Add("--no-build");
                start.ArgumentList.Add("--filter");
                start.ArgumentList.Add("FullyQualifiedName~IsolatedClientJoinSampleTests.EngineClientBootAndJoin_WritesOneSample");
                start.ArgumentList.Add("--logger");
                start.ArgumentList.Add("console;verbosity=quiet");
                start.ArgumentList.Add("--results-directory");
                start.ArgumentList.Add(resultsPath);
                start.Environment["PHAROS_PERFORMANCE_CLIENT_SAMPLE_OUTPUT"] = samplePath;
                start.Environment["PHAROS_PERFORMANCE_CLIENT_SAMPLE_INDEX"] = sample.ToString(System.Globalization.CultureInfo.InvariantCulture);
                start.Environment["PHAROS_PERFORMANCE_SERVER_PORT"] = server.Port.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

                using Process child = Process.Start(start) ?? throw new InvalidOperationException("Could not start an isolated client performance sample.");
                Task<string> stdout = child.StandardOutput.ReadToEndAsync();
                Task<string> stderr = child.StandardError.ReadToEndAsync();
                using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(4));
                try
                {
                    await child.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    if (!child.HasExited)
                    {
                        try
                        {
                            child.Kill(entireProcessTree: true);
                        }
                        catch (InvalidOperationException) when (child.HasExited)
                        {
                        }

                        await child.WaitForExitAsync();
                        throw new TimeoutException($"Isolated engine-client sample {sample + 1} exceeded four minutes.");
                    }
                }

                string output = await stdout;
                string error = await stderr;
                Assert.True(child.ExitCode == 0, $"Isolated engine-client sample {sample + 1} failed (exit {child.ExitCode}).\n{output}\n{error}");
                Assert.True(File.Exists(samplePath), $"Isolated engine-client sample {sample + 1} did not write its measurement.");
                ClientSample measurement = ReadClientSample(samplePath);
                Assert.Contains("llvmpipe", measurement.Renderer.Renderer, StringComparison.OrdinalIgnoreCase);
                Assert.True(double.IsFinite(measurement.JoinSeconds) && measurement.JoinSeconds > 0);
                Assert.True(double.IsFinite(measurement.WorkingSetMb) && measurement.WorkingSetMb > 0);

                if (sample >= warmupSamples)
                {
                    samples.Add(measurement);
                }

                string playerName = $"PerfClient{sample:D2}";
                await WaitForClientDisconnectAsync(server, playerName);
            }
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }

        Assert.Equal(sampleCount, samples.Count);
        return samples;
    }

    private static async Task WaitForClientDisconnectAsync(EmbeddedServerHost server, string playerName)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (server.RunOnGameThread(() => server.Server.GetClientByPlayername(playerName)) == null)
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Null(server.RunOnGameThread(() => server.Server.GetClientByPlayername(playerName)));
    }

    private static ClientSample ReadClientSample(string samplePath)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(samplePath));
        JsonElement root = document.RootElement;
        JsonElement renderer = root.GetProperty("renderer");
        return new ClientSample(
            root.GetProperty("joinSeconds").GetDouble(),
            root.GetProperty("workingSetMb").GetDouble(),
            new RendererSample(
                renderer.GetProperty("vendor").GetString() ?? "",
                renderer.GetProperty("renderer").GetString() ?? "",
                renderer.GetProperty("version").GetString() ?? "",
                renderer.GetProperty("shadingLanguageVersion").GetString() ?? "",
                renderer.GetProperty("isSoftwareRenderer").GetBoolean()));
    }

    private static async Task TickServerAsync(EmbeddedServerHost server, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                server.Tick();
                await Task.Delay(15, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static ServerWorldOptions WorldOptions(string name, int? listenPort = null) => new()
    {
        WorldName = name,
        Seed = "289",
        PlayStyle = "creativebuilding",
        WorldType = "superflat",
        ListenPort = listenPort
    };

    private static GateMetric TimingMetric(string name, string unit, IReadOnlyList<double> samples, double limit, bool enforce)
    {
        double[] sorted = samples.Order().ToArray();
        int p95Rank = (int)Math.Ceiling(sorted.Length * 0.95);
        int p50Rank = (int)Math.Ceiling(sorted.Length * 0.50);
        double p95 = sorted[p95Rank - 1];
        double p50 = sorted[p50Rank - 1];
        return new GateMetric(name, unit, samples, "p95", p95, p50, p95, sorted[^1], limit, enforce, enforce ? p95 <= limit : null);
    }

    private static GateMetric MaximumMetric(string name, string unit, IReadOnlyList<double> samples, double limit, bool enforce)
    {
        double[] sorted = samples.Order().ToArray();
        return new GateMetric(name, unit, samples, "max", sorted[^1], sorted[(int)Math.Ceiling(sorted.Length * 0.50) - 1], sorted[^1], sorted[^1], limit, enforce, enforce ? sorted[^1] <= limit : null);
    }

    private static double ReadLimit(JsonElement guarantees, string metric, string property)
    {
        double value = guarantees.GetProperty("limits").GetProperty(metric).GetProperty(property).GetDouble();
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new InvalidDataException($"The {metric} {property} limit must be finite and positive.");
        }

        return value;
    }

    private static string RequiredEnvironment(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Set {name} before running the performance gate.");

    private static string FindRepositoryFile(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, fileName);
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException($"Could not find {fileName} above {AppContext.BaseDirectory}.");
    }

    private sealed record GateMetric(
        string Name,
        string Unit,
        IReadOnlyList<double> Samples,
        string LimitKind,
        double Value,
        double P50,
        double P95,
        double Maximum,
        double Limit,
        bool Enforced,
        bool? Passed)
    {
        public string FormatFailure() =>
            $"{Name} {LimitKind} was {Value:F2} {Unit}, above the {Limit:F2} {Unit} limit. Samples: {string.Join(", ", Samples.Select(sample => sample.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))}";
    }

    private sealed record PerformanceReport(
        int SchemaVersion,
        DateTimeOffset StartedAtUtc,
        string SourceCommit,
        string PharosVersion,
        string GameVersion,
        string Runtime,
        string OperatingSystem,
        string Architecture,
        string RunnerImage,
        string RunnerImageVersion,
        RendererSample? Renderer,
        int SampleCount,
        int WarmupSamples,
        int RollbacksInMemoryWindow,
        string Resolution,
        string BudgetEnforcement,
        IReadOnlyList<GateMetric> Metrics);

    private sealed record ClientSample(
        double JoinSeconds,
        double WorkingSetMb,
        RendererSample Renderer);

    internal sealed record RendererSample(
        string Vendor,
        string Renderer,
        string Version,
        string ShadingLanguageVersion,
        bool IsSoftwareRenderer)
    {
        public static RendererSample From(GlRendererInfo renderer) => new(
            renderer.Vendor,
            renderer.Renderer,
            renderer.Version,
            renderer.ShadingLanguageVersion,
            renderer.IsSoftwareRenderer);
    }
}

/// <summary>Runs one engine-client measurement in a fresh testhost process.</summary>
[Collection("Sequential")]
[Trait("Category", "PerformanceGateSample")]
public sealed class IsolatedClientJoinSampleTests
{
    private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    [Fact]
    public async Task EngineClientBootAndJoin_WritesOneSample()
    {
        Assert.True(OperatingSystem.IsLinux(), "The performance contract is measured on Linux.");
        string outputPath = RequiredEnvironment("PHAROS_PERFORMANCE_CLIENT_SAMPLE_OUTPUT");
        int sampleIndex = int.Parse(RequiredEnvironment("PHAROS_PERFORMANCE_CLIENT_SAMPLE_INDEX"), System.Globalization.CultureInfo.InvariantCulture);
        int serverPort = int.Parse(RequiredEnvironment("PHAROS_PERFORMANCE_SERVER_PORT"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(serverPort, 1, 65535);

        Stopwatch elapsed = Stopwatch.StartNew();
        using HeadlessClient client = HeadlessClientBootstrap.Boot(new HeadlessClientOptions
        {
            Width = 640,
            Height = 360,
            BootMode = ClientBootMode.Engine,
            ForceSoftwareRendering = true,
            ConfigureMesaEnvironment = true
        });
        using var session = client.ConnectRemote("127.0.0.1", serverPort, Zaldaryon.Pharos.Network.ClientAuth.Offline($"PerfClient{sampleIndex:D2}"));
        bool joined = await session.WaitForPlayerJoinedAsync(TimeSpan.FromSeconds(180));
        Assert.True(joined, $"Engine client sample {sampleIndex + 1} did not join. Disconnect reason: {session.DisconnectReason ?? "none"}");
        elapsed.Stop();

        GlRendererInfo glRenderer = client.RendererInfo ?? throw new InvalidOperationException("The engine client did not report its renderer.");
        Assert.Contains("llvmpipe", glRenderer.Renderer, StringComparison.OrdinalIgnoreCase);
        using Process process = Process.GetCurrentProcess();
        process.Refresh();
        ClientSampleMeasurement measurement = new(elapsed.Elapsed.TotalSeconds, process.WorkingSet64 / (1024.0 * 1024.0), PerformanceGuaranteeTests.RendererSample.From(glRenderer));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllText(outputPath, JsonSerializer.Serialize(measurement, s_jsonOptions));
    }

    private static string RequiredEnvironment(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Set {name} before running this isolated performance sample.");

    private sealed record ClientSampleMeasurement(double JoinSeconds, double WorkingSetMb, PerformanceGuaranteeTests.RendererSample Renderer);
}
