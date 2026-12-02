// API calls are copied from v0.6.0 tests/Zaldaryon.Pharos.Tests/FrameControllerTests.cs.
using System.Threading.Tasks;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Tests.MigrationCorpus;

public static class FrameControllerMigrationFixture
{
    public static async Task AdvanceFramesAsync(HeadlessClient client)
    {
        await client.Frame(0.02f);
        await client.Frames(5, 0.02f);
    }

    public static async Task WaitForChunkAsync(HeadlessClient client)
    {
        await client.WaitFor(() => true, maxFrames: 10, dt: 1f / 60f);
        await client.WaitForChunkMeshed(1, 2, 3, maxFrames: 10, dt: 1f / 60f);
        await client.WaitForWorldReady(radius: 1, maxFrames: 10, dt: 1f / 60f);
    }
}
