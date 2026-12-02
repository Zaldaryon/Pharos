using System;
using System.Threading.Tasks;

namespace Zaldaryon.Pharos.Core
{
    public sealed class HeadlessClient
    {
        public Task FrameAsync(float dt = 1f / 60f) => Task.CompletedTask;

        [Obsolete("Use FrameAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS001", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task Frame(float dt = 1f / 60f) => Task.CompletedTask;

        public Task FramesAsync(int count, float dt = 1f / 60f) => Task.CompletedTask;

        [Obsolete("Use FramesAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS002", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task Frames(int count, float dt = 1f / 60f) => Task.CompletedTask;

        public Task<bool> TryWaitForAsync(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);

        [Obsolete("Use TryWaitForAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS003", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);

        public Task<bool> WaitForChunkMeshedAsync(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);

        [Obsolete("Use WaitForChunkMeshedAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS005", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);

        public Task<bool> WaitForWorldReadyAsync(int radius = 1, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);

        [Obsolete("Use WaitForWorldReadyAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS008", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f) => Task.FromResult(true);

        public Zaldaryon.Pharos.Server.ClientServerLoopbackSession ConnectLoopback(Zaldaryon.Pharos.Server.EmbeddedServerHost host, string playerName = "PharosTest") => new();

        [Obsolete("Use ConnectLoopback(EmbeddedServerHost) instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS012", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Zaldaryon.Pharos.Server.ClientServerLoopbackSession ConnectLoopback(Zaldaryon.Pharos.Server.AtlasServerHost host, string playerName = "PharosTest") => new();
    }
}

namespace Zaldaryon.Pharos.Server
{
    public sealed class AtlasServerHost
    {
    }

    public sealed class EmbeddedServerHost
    {
        public Task<bool> TryTickUntilAsync(Func<bool> predicate, int maxTicks = 600) => Task.FromResult(true);

        [Obsolete("Use TryTickUntilAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS040", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task<bool> TickUntilAsync(Func<bool> predicate, int maxTicks = 600) => Task.FromResult(true);

        public void RunOnGameThread(Action action) => action();
    }

    public sealed class ClientServerLoopbackSession
    {
        public Task<bool> TryStepUntilAsync(Func<bool> condition, int maxFrames = 600) => Task.FromResult(true);

        [Obsolete("Use TryStepUntilAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS032", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
        public Task<bool> StepUntilAsync(Func<bool> condition, int maxFrames = 600) => Task.FromResult(true);
    }
}

namespace Zaldaryon.Pharos.XUnit
{
    public enum WorldIsolation
    {
        Restart,
        Recycle,
        Rollback,
    }

    public abstract class ServerScenarioBase
    {
        protected Zaldaryon.Pharos.Server.EmbeddedServerHost? Server => null;
        protected Zaldaryon.Pharos.Server.EmbeddedServerHost? Host => Server;
        protected virtual WorldIsolation WorldIsolation => WorldIsolation.Rollback;
    }

    public abstract class ClientServerScenarioBase
    {
        protected Zaldaryon.Pharos.Server.EmbeddedServerHost? Server => null;
        protected Zaldaryon.Pharos.Server.EmbeddedServerHost? ServerHost => Server;
        protected Zaldaryon.Pharos.Server.ClientServerLoopbackSession? Session => null;
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class ServerWorldAttribute : Attribute
    {
        public WorldIsolation Isolation { get; set; }
        public WorldIsolation WorldIsolation { get; set; }
    }
}
