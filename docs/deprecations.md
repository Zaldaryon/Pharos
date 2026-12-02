# Scheduled API removals

Each entry reports the API and its planned Pharos 1.0 removal. The C# compiler diagnostic ID links here from the obsolete API warning. These APIs stay available in 0.x; do not remove them until the 0.x migration guide and tool can rewrite supported uses.

## PHAROSOBS001

- **API:** `public Task Frame(float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** FrameAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS002

- **API:** `public Task Frames(int count, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** FramesAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS003

- **API:** `public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForAsync or TryWaitForAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS004

- **API:** `public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS005

- **API:** `public async Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS006

- **API:** `public async Task<bool> WaitForChunkMeshed(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS007

- **API:** `public async Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS008

- **API:** `public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS009

- **API:** `public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS010

- **API:** `public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS011

- **API:** `public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForAllMeshesReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS012

- **API:** `public ClientServerLoopbackSession ConnectLoopback(AtlasServerHost server, string playerName = "PharosTest")`
- **Replacement:** ConnectLoopback(EmbeddedServerHost, string)
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Core/HeadlessClient.cs`
## PHAROSOBS013

- **API:** `public int ReconnectAttempts`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Network/DisconnectSimulator.cs`
## PHAROSOBS014

- **API:** `public int MaxReconnectAttempts`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Network/DisconnectSimulator.cs`
## PHAROSOBS015

- **API:** `public bool ReconnectAttemptsExhausted`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Network/DisconnectSimulator.cs`
## PHAROSOBS016

- **API:** `public bool AttemptReconnect()`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Network/DisconnectSimulator.cs`
## PHAROSOBS017

- **API:** `public void SimulateReconnectSuccess() => MarkReconnected();`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Network/DisconnectSimulator.cs`
## PHAROSOBS018

- **API:** `public ReplayResult Replay(HeadlessClient client, IReadOnlyList<RecordedPacket> packets, float tickDt = 1f / 60f)`
- **Replacement:** the client's Replay.ServerTrafficAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Network/PacketReplayHarness.cs`
## PHAROSOBS019

- **API:** `public InventoryAutomation()`
- **Replacement:** InventoryAutomation(IPlayerInventoryAccessor) or Client.Ui.Crafting
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS020

- **API:** `public void EnableMockMode()`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS021

- **API:** `public void DisableMockMode()`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS022

- **API:** `public bool IsMockMode`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS023

- **API:** `public void ClearCraftingGrid()`
- **Replacement:** Client.Ui.Crafting or server crafting APIs
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS024

- **API:** `public bool SetCraftingSlot(int x, int y, string? itemCode)`
- **Replacement:** Client.Ui.Crafting or server crafting APIs
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS025

- **API:** `public string? GetCraftingSlot(int x, int y)`
- **Replacement:** Client.Ui.Crafting or server crafting APIs
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS026

- **API:** `public int MockSlotCount`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS027

- **API:** `public int MockCraftingGridCount`
- **Replacement:** Client.Ui.Crafting or server crafting APIs
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS028

- **API:** `public void ResetMockState()`
- **Replacement:** No direct replacement; consult the migration guide for the supported alternative.
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Player/InventoryAutomation.cs`
## PHAROSOBS029

- **API:** `public sealed class AtlasServerHost : IDisposable`
- **Replacement:** EmbeddedServerHost
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/AtlasServerHost.cs`
## PHAROSOBS030

- **API:** `public AtlasServerHost? Server { get; }`
- **Replacement:** NativeServer
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS032

- **API:** `public Task<bool> StepUntilAsync(Func<bool> condition, int maxFrames = 600, float dt = 1f / 60f, int serverTicksPerFrame = 1, CancellationToken ct = default)`
- **Replacement:** TryStepUntilAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS033

- **API:** `public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS034

- **API:** `public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS035

- **API:** `public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS036

- **API:** `public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS037

- **API:** `public Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS038

- **API:** `public Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS039

- **API:** `public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForAllMeshesReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/ClientServerLoopbackSession.cs`
## PHAROSOBS040

- **API:** `public Task<bool> TickUntilAsync(Func<bool> predicate, int maxTicks = 600, CancellationToken ct = default)`
- **Replacement:** TryTickUntilAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/EmbeddedServerHost.cs`
## PHAROSOBS041

- **API:** `public Task<bool> TickUntilAsync(Func<Task<bool>> asyncPredicate, int maxTicks = 600, CancellationToken ct = default)`
- **Replacement:** TryTickUntilAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Server/EmbeddedServerHost.cs`
## PHAROSOBS042

- **API:** `public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** TryWaitForAsync or WaitForAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS043

- **API:** `public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS044

- **API:** `public Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS045

- **API:** `public Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForChunkMeshedAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS046

- **API:** `public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS047

- **API:** `public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS048

- **API:** `public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForWorldReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS049

- **API:** `public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)`
- **Replacement:** WaitForAllMeshesReadyAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/Timing/DeterministicFrameController.cs`
## PHAROSOBS050

- **API:** `public sealed class BlockInteractionSimulator`
- **Replacement:** LiveBlockInteraction or Session.BlockInteraction
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/World/BlockInteractionSimulator.cs`
## PHAROSOBS051

- **API:** `public ClientIsolationManager(IsolationMode mode)`
- **Replacement:** ClientIsolationManager(Isolation)
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientIsolationManager.cs`
## PHAROSOBS052

- **API:** `public IsolationMode IsolationMode => Mode.ToIsolationMode();`
- **Replacement:** Mode
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientIsolationManager.cs`
## PHAROSOBS053

- **API:** `protected virtual IsolationMode IsolationMode => Isolation.ToIsolationMode();`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientScenarioBase.cs`
## PHAROSOBS054

- **API:** `protected EmbeddedServerHost ServerHost => Server;`
- **Replacement:** Server
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS055

- **API:** `public Task<CommandResult> ExecuteCommand(string command) => ExecuteCommandAsync(command);`
- **Replacement:** ExecuteCommandAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS056

- **API:** `public Task<CommandResult> ExecuteCommandAsPlayer(IServerTestPlayer player, string command) => ExecuteCommandAsPlayerAsync(player, command);`
- **Replacement:** ExecuteCommandAsPlayerAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS057

- **API:** `public Task ExecuteSuccess(string command) => ExecuteSuccessAsync(command);`
- **Replacement:** ExecuteSuccessAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS058

- **API:** `public Task ExecuteSuccessAsPlayer(IServerTestPlayer player, string command) => ExecuteSuccessAsPlayerAsync(player, command);`
- **Replacement:** ExecuteSuccessAsPlayerAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS059

- **API:** `protected virtual WorldIsolation WorldIsolation => (WorldIsolation)(int)Isolation;`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS060

- **API:** `protected Task<bool> StepUntilAsync(`
- **Replacement:** TryStepUntilAsync or WaitStepUntilAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ClientServerScenarioBase.cs`
## PHAROSOBS061

- **API:** `Task TeleportTo(double x, double y, double z);`
- **Replacement:** TeleportToAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/IServerTestPlayer.cs`
## PHAROSOBS062

- **API:** `public enum IsolationMode`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/IsolationMode.cs`
## PHAROSOBS063

- **API:** `public IsolationMode IsolationMode => Mode.ToIsolationMode();`
- **Replacement:** Mode
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/IsolationOverhead.cs`
## PHAROSOBS064

- **API:** `protected EmbeddedServerHost Host => Server;`
- **Replacement:** Server
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerScenarioBase.cs`
## PHAROSOBS065

- **API:** `protected virtual WorldIsolation WorldIsolation => (WorldIsolation)(int)Isolation;`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerScenarioBase.cs`
## PHAROSOBS066

- **API:** `public Task<CommandResult> ExecuteCommand(string command) => ExecuteCommandAsync(command);`
- **Replacement:** ExecuteCommandAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerScenarioBase.cs`
## PHAROSOBS067

- **API:** `public Task<CommandResult> ExecuteCommandAsPlayer(IServerTestPlayer player, string command) => ExecuteCommandAsPlayerAsync(player, command);`
- **Replacement:** ExecuteCommandAsPlayerAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerScenarioBase.cs`
## PHAROSOBS068

- **API:** `public Task ExecuteSuccess(string command) => ExecuteSuccessAsync(command);`
- **Replacement:** ExecuteSuccessAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerScenarioBase.cs`
## PHAROSOBS069

- **API:** `public Task ExecuteSuccessAsPlayer(IServerTestPlayer player, string command) => ExecuteSuccessAsPlayerAsync(player, command);`
- **Replacement:** ExecuteSuccessAsPlayerAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerScenarioBase.cs`
## PHAROSOBS070

- **API:** `public Task TeleportTo(double x, double y, double z) => TeleportToAsync(x, y, z);`
- **Replacement:** TeleportToAsync
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerTestPlayer.cs`
## PHAROSOBS071

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/ServerWorldAttribute.cs`
## PHAROSOBS072

- **API:** `public enum WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos/XUnit/WorldIsolation.cs`
## PHAROSOBS073

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit/ClientServerScenarioAttribute.cs`
## PHAROSOBS074

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit/ClientServerTheoryAttribute.cs`
## PHAROSOBS075

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit/ServerScenarioAttribute.cs`
## PHAROSOBS076

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit/ServerTheoryAttribute.cs`
## PHAROSOBS077

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit.V3/ClientServerScenarioAttribute.cs`
## PHAROSOBS078

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit.V3/ClientServerTheoryAttribute.cs`
## PHAROSOBS079

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit.V3/ServerScenarioAttribute.cs`
## PHAROSOBS080

- **API:** `public WorldIsolation WorldIsolation`
- **Replacement:** Isolation
- **Warning release:** 0.9.0
- **Removal release:** 1.0
- **Source:** `src/Zaldaryon.Pharos.XUnit.V3/ServerTheoryAttribute.cs`