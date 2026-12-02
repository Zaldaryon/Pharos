# Migrating Pharos 0.x projects to 1.0

Use this guide with the Roslyn-based `pharos migrate --to 1.0 <project>` command. Run a dry run first, review its diff, then apply the changes and build your project against Pharos 1.0. The tool updates mechanical API and package changes; it reports cases whose behavior cannot be preserved automatically.

## API removals and replacements

Every public 0.x deprecation diagnostic and its removal target is listed in the [deprecation catalog](deprecations.md). The table below records the source declaration and replacement for each 0.x scheduled removal.

| Diagnostic | 0.x API | Warning release | 1.0 replacement |
| --- | --- | --- | --- |
| [`PHAROSOBS001`](deprecations.md#pharosobs001) | `public Task Frame(float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | FrameAsync |
| [`PHAROSOBS002`](deprecations.md#pharosobs002) | `public Task Frames(int count, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | FramesAsync |
| [`PHAROSOBS003`](deprecations.md#pharosobs003) | `public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForAsync or TryWaitForAsync |
| [`PHAROSOBS004`](deprecations.md#pharosobs004) | `public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS005`](deprecations.md#pharosobs005) | `public async Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS006`](deprecations.md#pharosobs006) | `public async Task<bool> WaitForChunkMeshed(Vec3i chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS007`](deprecations.md#pharosobs007) | `public async Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS008`](deprecations.md#pharosobs008) | `public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS009`](deprecations.md#pharosobs009) | `public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS010`](deprecations.md#pharosobs010) | `public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS011`](deprecations.md#pharosobs011) | `public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForAllMeshesReadyAsync |
| [`PHAROSOBS012`](deprecations.md#pharosobs012) | `public ClientServerLoopbackSession ConnectLoopback(AtlasServerHost server, string playerName = "PharosTest")` | 0.9.0 | ConnectLoopback(EmbeddedServerHost, string) |
| [`PHAROSOBS013`](deprecations.md#pharosobs013) | `public int ReconnectAttempts` | 0.9.0 | ClientServerLoopbackSession.Reconnects (observe reconnects started by the session) |
| [`PHAROSOBS014`](deprecations.md#pharosobs014) | `public int MaxReconnectAttempts` | 0.9.0 | Caller-managed retry limit around ReconnectAsync or RestartServerAsync |
| [`PHAROSOBS015`](deprecations.md#pharosobs015) | `public bool ReconnectAttemptsExhausted` | 0.9.0 | Caller-managed attempt counter compared with its retry limit |
| [`PHAROSOBS016`](deprecations.md#pharosobs016) | `public bool AttemptReconnect()` | 0.9.0 | await ClientServerLoopbackSession.ReconnectAsync() or RestartServerAsync() |
| [`PHAROSOBS017`](deprecations.md#pharosobs017) | `public void SimulateReconnectSuccess() => MarkReconnected();` | 0.9.0 | ReconnectAsync() or RestartServerAsync() for a real reconnect |
| [`PHAROSOBS018`](deprecations.md#pharosobs018) | `public ReplayResult Replay(HeadlessClient client, IReadOnlyList<RecordedPacket> packets, float tickDt = 1f / 60f)` | 0.9.0 | the client's Replay.ServerTrafficAsync |
| [`PHAROSOBS019`](deprecations.md#pharosobs019) | `public InventoryAutomation()` | 0.9.0 | InventoryAutomation(IPlayerInventoryAccessor) or Client.Ui.Crafting |
| [`PHAROSOBS020`](deprecations.md#pharosobs020) | `public void EnableMockMode()` | 0.9.0 | Construct InventoryAutomation with an IPlayerInventoryAccessor; inject a fake accessor in unit tests |
| [`PHAROSOBS021`](deprecations.md#pharosobs021) | `public void DisableMockMode()` | 0.9.0 | Choose the real or fake IPlayerInventoryAccessor when constructing InventoryAutomation |
| [`PHAROSOBS022`](deprecations.md#pharosobs022) | `public bool IsMockMode` | 0.9.0 | Use HeadlessClient.IsEngineMode for boot mode; choose the inventory accessor explicitly |
| [`PHAROSOBS023`](deprecations.md#pharosobs023) | `public void ClearCraftingGrid()` | 0.9.0 | Client.Ui.Crafting or server crafting APIs |
| [`PHAROSOBS024`](deprecations.md#pharosobs024) | `public bool SetCraftingSlot(int x, int y, string? itemCode)` | 0.9.0 | Client.Ui.Crafting or server crafting APIs |
| [`PHAROSOBS025`](deprecations.md#pharosobs025) | `public string? GetCraftingSlot(int x, int y)` | 0.9.0 | Client.Ui.Crafting or server crafting APIs |
| [`PHAROSOBS026`](deprecations.md#pharosobs026) | `public int MockSlotCount` | 0.9.0 | Inspect IPlayerInventoryAccessor inventories and count the actual occupied slots |
| [`PHAROSOBS027`](deprecations.md#pharosobs027) | `public int MockCraftingGridCount` | 0.9.0 | Client.Ui.Crafting or server crafting APIs |
| [`PHAROSOBS028`](deprecations.md#pharosobs028) | `public void ResetMockState()` | 0.9.0 | IPlayerInventoryAccessor.ClearAll(); set ActiveHotbarSlotIndex = 0 when needed |
| [`PHAROSOBS029`](deprecations.md#pharosobs029) | `public sealed class AtlasServerHost : IDisposable` | 0.9.0 | EmbeddedServerHost |
| [`PHAROSOBS030`](deprecations.md#pharosobs030) | `public AtlasServerHost? Server { get; }` | 0.9.0 | NativeServer |
| [`PHAROSOBS032`](deprecations.md#pharosobs032) | `public Task<bool> StepUntilAsync(Func<bool> condition, int maxFrames = 600, float dt = 1f / 60f, int serverTicksPerFrame = 1, CancellationToken ct = default)` | 0.9.0 | TryStepUntilAsync |
| [`PHAROSOBS033`](deprecations.md#pharosobs033) | `public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS034`](deprecations.md#pharosobs034) | `public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS035`](deprecations.md#pharosobs035) | `public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS036`](deprecations.md#pharosobs036) | `public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS037`](deprecations.md#pharosobs037) | `public Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS038`](deprecations.md#pharosobs038) | `public Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS039`](deprecations.md#pharosobs039) | `public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForAllMeshesReadyAsync |
| [`PHAROSOBS040`](deprecations.md#pharosobs040) | `public Task<bool> TickUntilAsync(Func<bool> predicate, int maxTicks = 600, CancellationToken ct = default)` | 0.9.0 | TryTickUntilAsync |
| [`PHAROSOBS041`](deprecations.md#pharosobs041) | `public Task<bool> TickUntilAsync(Func<Task<bool>> asyncPredicate, int maxTicks = 600, CancellationToken ct = default)` | 0.9.0 | TryTickUntilAsync |
| [`PHAROSOBS042`](deprecations.md#pharosobs042) | `public Task<bool> WaitFor(Func<bool> predicate, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | TryWaitForAsync or WaitForAsync |
| [`PHAROSOBS043`](deprecations.md#pharosobs043) | `public async Task<bool> WaitForChunkMeshed(ChunkPos chunkPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS044`](deprecations.md#pharosobs044) | `public Task<bool> WaitForChunkMeshed(int chunkX, int chunkY, int chunkZ, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS045`](deprecations.md#pharosobs045) | `public Task<bool> WaitForChunkMeshed(BlockPos blockPos, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForChunkMeshedAsync |
| [`PHAROSOBS046`](deprecations.md#pharosobs046) | `public async Task<bool> WaitForWorldReady(int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS047`](deprecations.md#pharosobs047) | `public async Task<bool> WaitForWorldReady(ChunkPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS048`](deprecations.md#pharosobs048) | `public async Task<bool> WaitForWorldReady(BlockPos center, int radius = 1, int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForWorldReadyAsync |
| [`PHAROSOBS049`](deprecations.md#pharosobs049) | `public async Task<bool> WaitForAllMeshesReady(int maxFrames = 600, float dt = 1f / 60f, CancellationToken ct = default)` | 0.9.0 | WaitForAllMeshesReadyAsync |
| [`PHAROSOBS050`](deprecations.md#pharosobs050) | `public sealed class BlockInteractionSimulator` | 0.9.0 | LiveBlockInteraction or Session.BlockInteraction |
| [`PHAROSOBS051`](deprecations.md#pharosobs051) | `public ClientIsolationManager(IsolationMode mode)` | 0.9.0 | ClientIsolationManager(Isolation) |
| [`PHAROSOBS052`](deprecations.md#pharosobs052) | `public IsolationMode IsolationMode => Mode.ToIsolationMode();` | 0.9.0 | Mode |
| [`PHAROSOBS053`](deprecations.md#pharosobs053) | `protected virtual IsolationMode IsolationMode => Isolation.ToIsolationMode();` | 0.9.0 | Isolation |
| [`PHAROSOBS054`](deprecations.md#pharosobs054) | `protected EmbeddedServerHost ServerHost => Server;` | 0.9.0 | Server |
| [`PHAROSOBS055`](deprecations.md#pharosobs055) | `public Task<CommandResult> ExecuteCommand(string command) => ExecuteCommandAsync(command);` | 0.9.0 | ExecuteCommandAsync |
| [`PHAROSOBS056`](deprecations.md#pharosobs056) | `public Task<CommandResult> ExecuteCommandAsPlayer(IServerTestPlayer player, string command) => ExecuteCommandAsPlayerAsync(player, command);` | 0.9.0 | ExecuteCommandAsPlayerAsync |
| [`PHAROSOBS057`](deprecations.md#pharosobs057) | `public Task ExecuteSuccess(string command) => ExecuteSuccessAsync(command);` | 0.9.0 | ExecuteSuccessAsync |
| [`PHAROSOBS058`](deprecations.md#pharosobs058) | `public Task ExecuteSuccessAsPlayer(IServerTestPlayer player, string command) => ExecuteSuccessAsPlayerAsync(player, command);` | 0.9.0 | ExecuteSuccessAsPlayerAsync |
| [`PHAROSOBS059`](deprecations.md#pharosobs059) | `protected virtual WorldIsolation WorldIsolation => (WorldIsolation)(int)Isolation;` | 0.9.0 | Isolation |
| [`PHAROSOBS060`](deprecations.md#pharosobs060) | `protected Task<bool> StepUntilAsync(` | 0.9.0 | TryStepUntilAsync or WaitStepUntilAsync |
| [`PHAROSOBS061`](deprecations.md#pharosobs061) | `Task TeleportTo(double x, double y, double z);` | 0.9.0 | TeleportToAsync |
| [`PHAROSOBS062`](deprecations.md#pharosobs062) | `public enum IsolationMode` | 0.9.0 | Isolation |
| [`PHAROSOBS063`](deprecations.md#pharosobs063) | `public IsolationMode IsolationMode => Mode.ToIsolationMode();` | 0.9.0 | Mode |
| [`PHAROSOBS064`](deprecations.md#pharosobs064) | `protected EmbeddedServerHost Host => Server;` | 0.9.0 | Server |
| [`PHAROSOBS065`](deprecations.md#pharosobs065) | `protected virtual WorldIsolation WorldIsolation => (WorldIsolation)(int)Isolation;` | 0.9.0 | Isolation |
| [`PHAROSOBS066`](deprecations.md#pharosobs066) | `public Task<CommandResult> ExecuteCommand(string command) => ExecuteCommandAsync(command);` | 0.9.0 | ExecuteCommandAsync |
| [`PHAROSOBS067`](deprecations.md#pharosobs067) | `public Task<CommandResult> ExecuteCommandAsPlayer(IServerTestPlayer player, string command) => ExecuteCommandAsPlayerAsync(player, command);` | 0.9.0 | ExecuteCommandAsPlayerAsync |
| [`PHAROSOBS068`](deprecations.md#pharosobs068) | `public Task ExecuteSuccess(string command) => ExecuteSuccessAsync(command);` | 0.9.0 | ExecuteSuccessAsync |
| [`PHAROSOBS069`](deprecations.md#pharosobs069) | `public Task ExecuteSuccessAsPlayer(IServerTestPlayer player, string command) => ExecuteSuccessAsPlayerAsync(player, command);` | 0.9.0 | ExecuteSuccessAsPlayerAsync |
| [`PHAROSOBS070`](deprecations.md#pharosobs070) | `public Task TeleportTo(double x, double y, double z) => TeleportToAsync(x, y, z);` | 0.9.0 | TeleportToAsync |
| [`PHAROSOBS071`](deprecations.md#pharosobs071) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS072`](deprecations.md#pharosobs072) | `public enum WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS073`](deprecations.md#pharosobs073) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS074`](deprecations.md#pharosobs074) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS075`](deprecations.md#pharosobs075) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS076`](deprecations.md#pharosobs076) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS077`](deprecations.md#pharosobs077) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS078`](deprecations.md#pharosobs078) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS079`](deprecations.md#pharosobs079) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
| [`PHAROSOBS080`](deprecations.md#pharosobs080) | `public WorldIsolation WorldIsolation` | 0.9.0 | Isolation |
### Behavior changes

- `Wait*Async` methods throw `PharosTimeoutException` on timeout. `Try*Async` methods return `false`. The migrator preserves the old `Task<bool>` behavior by selecting the `Try` replacement; choose `Wait` explicitly if a timeout should now fail the test.
- Scenario accessors are non-null after construction and throw a descriptive exception if read before the host boots. Remove null-forgiving operators from `Session`, `Client`, and `Server` accessors where the tool confirms a non-null type.
- Scenario watchdogs pause while a debugger is attached or `PHAROS_DEBUG=1` is set. Outside debug mode, they still enforce `TimeoutMs`; use `TimeoutMs = 0` to disable a scenario watchdog or raise the limit for a slow test.
- `Server` is the shared host accessor on server and client/server scenario bases. The old `Host` and `ServerHost` aliases are removed.
- `Isolation` is the single enum for client, server, and world isolation. Replace `IsolationMode` and `WorldIsolation` references and attribute named arguments with `Isolation`.
- The old `BlockInteractionSimulator`, mock inventory/crafting APIs, bookkeeping-only reconnect methods, and `PacketReplayHarness.Replay` do not drive the game as their names suggest. Use live block interaction, real inventory/crafting APIs, session reconnect methods, or `Client.Replay.ServerTrafficAsync` as applicable. The tool reports these cases when it cannot infer a safe replacement.
- `AtlasServerHost` is replaced by `EmbeddedServerHost`. `AtlasCompat` remains a separate, xUnit v2-only compatibility package and is not migrated automatically.
- CI defaults to the sandboxed execution path. If your project depends on host-process behavior, configure the supported sandbox option explicitly and review the [sandbox guide](sandbox.md).
- Rollback restores the player state included by the current isolation contract. Tests that relied on state leaking between scenarios should set up that state explicitly.

### Reconnection bookkeeping APIs

`DisconnectSimulator.ReconnectAttempts`, `MaxReconnectAttempts`, and `ReconnectAttemptsExhausted` only tracked values. They did not reconnect the client. Use `ClientServerLoopbackSession.Reconnects` to observe reconnects started by the session. If a test needs a per-disconnect counter or retry limit, keep that counter in the test and enforce the limit before calling `ReconnectAsync` or `RestartServerAsync`.

`AttemptReconnect()` and `SimulateReconnectSuccess()` also changed only simulator bookkeeping. Use `await session.ReconnectAsync()` to reconnect to the running embedded server, or `await session.RestartServerAsync(mode)` to restart the server and rejoin. These operations require an engine-mode client joined through a supported loopback session; they do not apply to fixture-mode clients.

### Mock inventory APIs

The old mock mode did not represent the player's game inventory. For real inventory automation, use `client.Inventory` or construct `new InventoryAutomation(client.TestPlayer.Inventory)`. For isolated unit tests, pass a fake `IPlayerInventoryAccessor` to the constructor; there is no longer a mock-mode toggle. `client.IsEngineMode` reports the client's boot mode, not whether an `InventoryAutomation` instance uses mock state.

`MockSlotCount` counted entries in the obsolete mock dictionary, not occupied player slots. Inspect the actual `Hotbar`, `Backpack`, or `Crafting` inventory through `client.TestPlayer.Inventory` and count the slots relevant to the test. To reset live inventory, call `client.TestPlayer.Inventory.ClearAll()` and set `ActiveHotbarSlotIndex = 0` if the selected slot also needs resetting. A fake accessor should expose its own reset behavior in isolated unit tests.

## xUnit v3 package move

For 1.0, `Zaldaryon.Pharos.XUnit` is the xUnit v3 package. The xUnit v2 integration moves to `Zaldaryon.Pharos.XUnit.V2` and is supported for 12 months after the 1.0 release. `AtlasCompat` remains on v2 during the same window.

```xml
<!-- Before: Pharos 0.x / xUnit v2 -->
<PackageReference Include="Zaldaryon.Pharos.XUnit" Version="0.8.0" />
<PackageReference Include="xunit" Version="2.9.3" />

<!-- After: Pharos 1.0 / xUnit v3 -->
<PackageReference Include="Zaldaryon.Pharos.XUnit" Version="1.0.0" />
<PackageReference Include="xunit.v3" Version="3.2.2" />
<PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
```

Change `using Zaldaryon.Pharos.XUnit;` to `using Zaldaryon.Pharos.XUnit.V3;` for the v3 integration. The v2 package uses the existing namespace. Implementations of xUnit v3 `IAsyncLifetime.InitializeAsync` and `DisposeAsync` return `ValueTask`; the tool changes `Task` overrides when it can identify the interface method. If a method returns a `Task` value directly, change it to `ValueTask` explicitly and preserve any result or exception behavior.

For xUnit v3, change `using Xunit.Abstractions;` to `using Xunit;` for `ITestOutputHelper`. `TestContext.Current` exposes the running test's cancellation token, attachments, and warnings. It is available only while a test is running. The migrator updates the namespace import but leaves output-helper calls and test-context choices for review.

Projects that still reference `Zaldaryon.Pharos.AtlasCompat` stay on xUnit v2. The migrator selects `Zaldaryon.Pharos.XUnit.V2`, keeps the v2 `xunit` and Visual Studio runner references, and reports Atlas types for manual migration. Move Atlas-based tests to native Pharos APIs before switching them to xUnit v3. Split v2 and v3 tests into separate projects if both need to run during the support window. Projects using `Directory.Packages.props` receive a manual package-update report so package versions can be changed in the central file without introducing invalid `Version` attributes.

## Migration command

```sh
pharos migrate --to 1.0 tests/MyMod.Tests --dry-run
pharos migrate --to 1.0 tests/MyMod.Tests
dotnet test tests/MyMod.Tests
```

`<project>` can be a `.csproj` file. The command loads the project with a Roslyn MSBuild workspace, applies safe analyzer and deprecation fixes, updates package references, and prints a diff in dry-run mode. It leaves files unchanged when loading the project fails. Review every reported manual item and build/test the result before removing your old Pharos package reference. Projects using central package management must update package IDs and versions in `Directory.Packages.props` manually.

## Checklist

- [ ] Update the Pharos and xUnit package references.
- [ ] Run the migration command with `--dry-run` and review all changes.
- [ ] Resolve manual migration reports using the linked catalog entry.
- [ ] Verify timeout behavior and isolation assumptions in migrated tests.
- [ ] Build and run the project with the Pharos 1.0 package and xUnit v3 runner.
- [ ] Remove AtlasCompat only after replacing its Atlas namespace types with native Pharos APIs.
- [ ] Remove old package references and CI jobs after the v3 suite passes.
