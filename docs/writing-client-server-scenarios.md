# Writing Client-Server Scenarios

This guide explains how to write end-to-end scenarios that run a Vintage Story client and server together in the same test process, advancing them in lockstep.

## Basic Setup

### 1. Install the Package

```bash
dotnet add package Zaldaryon.Pharos.XUnit
```

### 2. Create a Client-Server Scenario Class

Inherit from `ClientServerScenarioBase` and use `[ClientServerScenario]`:

```csharp
using Zaldaryon.Pharos.XUnit;
using Xunit;

public class BlockSyncTests : ClientServerScenarioBase
{
    [ClientServerScenario]
    public async Task PlacingBlock_SyncsToClient()
    {
        var pos = new BlockPos(10, 64, 10);

        // Place a block on the server on its game thread
        Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.SetBlock(1, pos));

        // Step until client chunk reflects the change
        await Session.StepUntilAsync(() => ClientServerAssert.BlockSynced(Session, pos));

        // Assert final state
        ClientServerAssert.ClientServerBlockSynced(Session, pos);
    }
}
```

## ClientServerScenarioBase

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Client` | `HeadlessClient` | Headless client instance with OpenGL context |
| `ServerHost` | `EmbeddedServerHost` | Embedded server host |
| `Server` | `ServerMain` | Direct server access |
| `Session` | `ClientServerLoopbackSession` | Loopback bridge for synchronized stepping |
| `Player` | `IClientTestPlayer` | Client-side test player |

## Client and server mod sets

`[ServerMods(...)]` stages those mods on the embedded server. By default, Pharos also stages them
on the client, preserving the earlier behavior for universal mods. `[PharosMods(...)]` remains a
legacy way to add client mods.

Use `[ClientMods(...)]` to declare the exact scenario mod set for the client. Once the attribute
appears on the test class, a base class, or the test assembly, it takes precedence over every
`[PharosMods]` declaration and server mods are no longer copied to the client. An empty
`[ClientMods]` intentionally starts that client without scenario mods. Multiple declarations
accumulate.

```csharp
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Network;
using System;

[ServerMods("TestMods/requiredmod")]
[ClientMods()] // client intentionally has no mods
public sealed class MissingModScenario : ClientServerScenarioBase
{
    protected override bool WaitForPlayerJoinOnInit => false;

    [ClientServerScenario]
    public async Task Reports_TheModsTheServerRequires()
    {
        ClientJoinResult result = await Session.WaitForJoinResultAsync(TimeSpan.FromSeconds(90));
        Assert.Equal(ClientJoinStatus.RequiredModsMissing, result.Status);
        Assert.Contains(result.MissingMods, mod => mod.StartsWith("requiredmod@", StringComparison.OrdinalIgnoreCase));
    }
}
```

`WaitForJoinResultAsync` distinguishes a successful join, required client mods, another disconnect,
and a timeout. The missing-mod result snapshots entries the game reports before its download UI,
typically as `modid@version`. The test does not start a download. `RemoteServerSession` offers the
same result for dedicated servers outside the process.

For a loopback, `PharosAssert.ClientOnlyModClean(session, modId, channelNames)` checks that the mod
is enabled with `Side=Client`, any instantiated systems ran on the client, it is absent from the
server, the named client channels are not registered on or connected to the server, no packets were
recorded on those channels, and neither side logged errors naming the mod or channel. When channel
names are omitted, it checks channels named after the mod ID or beginning with `modId:`. Pass explicit
names when a mod uses another naming scheme. `PharosAssert.ChannelDifferences(session)` returns sorted
client/server channel differences by name, transport and message type; assigned channel IDs are
intentionally ignored. `PharosAssert.ChannelsMatch(session)` fails with those differences.
`PharosAssert.ModVersionsMatch(server, client)` compares version and network-version strings for
mod IDs present on both sides. Join results list required client mods the game reports, and
`ChannelDifferences` exposes one-sided channel registrations. A one-sided optional mod with no
network channel is not discoverable from these snapshots.

For a remote vanilla server, the same assertion overload checks the client-side mod, channel and
traffic evidence; the remote server's mod list and logs are not observable to the test. The existing
`RemoteServerTests` lane uses `HeadlessClientOptions.ModPaths` to stage a client-only mod against
the vanilla dedicated server from `docker/dedicated-server`.

## Lockstep Stepping

`ClientServerLoopbackSession.Step()` advances both the server and client in a deterministic 6-stage pipeline:

1. Flush client outbound network packets
2. Server processes received packets
3. Server advances simulation ticks
4. Flush server outbound network packets
5. Client processes received packets
6. Client advances one render frame

```csharp
// Single lockstep frame
Session.Step();

// Multiple frames
Session.StepFrames(60);

// Advance until condition holds
bool settled = await Session.StepUntilAsync(
    () => Client.Culling.Snapshot().TotalChunks > 0,
    maxFrames: 600
);
Assert.True(settled);
```

## State Assertions

`ClientServerAssert` provides assertions across both sides of the loopback:

```csharp
// Block at pos is the same on client and server
ClientServerAssert.ClientServerBlockSynced(Session, pos);

// Client player position matches server entity
ClientServerAssert.PlayerPositionSynced(Session, maxDistance: 0.1);

// Client inventory slot matches server store
ClientServerAssert.InventorySynced(Session, "hotbar");

// The client's copy of the player's survival state matches the server's
ClientServerAssert.VitalsSynced(Session, PlayerName);

// A tracked entity and one of its watched attributes match the server
ClientServerAssert.EntitySynced(Session, entity.EntityId, tolerance: 0.1);
ClientServerAssert.WatchedAttributeSynced(Session, entity.EntityId, "health");
```

`EntitySynced` compares entity code, alive state, and position. `WatchedAttributeSynced` compares
one existing attribute, including a nested path such as `health.currenthealth`, by its serialized
value. Step the session until the server has sent the entity and its changed watched attributes.

### Survival state on both sides

`Player.Vitals` is what the client holds of its own player's survival state, and `ServerPlayer` is the same player as the server sees it. Change one and assert the client caught up:

```csharp
[ClientServerScenario]
public async Task Wetting_ThePlayer_ReachesTheClient()
{
    ServerPlayer.Vitals.Set(wetness: 0.6f);

    await StepUntilAsync(() => WetnessReachedTheClient(), maxFrames: 600);
    Assert.Equal(0.6f, Player!.Vitals.Wetness!.Value, 2);

    bool WetnessReachedTheClient()
    {
        try
        {
            ClientServerAssert.VitalsSynced(Session!, PlayerName, values: VitalsValues.Wetness);
            return true;
        }
        catch (PharosAssertException ex)
        {
            _lastFailure = ex.Message;
            return false;
        }
    }
}
```

Only health and wetness are compared by default. Oxygen, air and body temperature are worked out on each side for itself, from the calendar and the climate, so the two drift and a client can hold its own value for a while; ask for them by name with `values: VitalsValues.Oxygen` or `VitalsValues.BodyTemperature` when a test wants to see that. The failure message names what differs and what it compared.

`ServerPlayer` is bound to the player's server-side object and has no connection of its own: it is there to change what the client will be told next, not to play. Players a test joins with `CreateTestPlayerAsync` are the ones with a real connection.

### Dying and coming back

`Player.Death` is the client's side: whether the death screen is up, and the Respawn button on it. The game opens `GuiDialogDead` itself, two and a half game seconds after the player stops being alive, and closes it again once the player is alive.

```csharp
[ServerWorld(seed: 4242, playStyle: "surviveandbuild")]   // a creative player takes no damage
public class DeathScreenTests : ClientServerScenarioBase
{
    [ClientServerScenario]
    public async Task TheDeathScreen_OpensAndRespawnClosesIt()
    {
        await ServerPlayer.DamageAsync(100, DamageInfo.Blunt);

        Assert.True(await StepUntilAsync(() => Player.Death.IsDialogOpen, maxFrames: 600));

        Assert.True(Player.Death.Respawn());     // a real click on the dialog's own button
        Assert.True(await StepUntilAsync(() => ServerPlayer.Entity!.Alive, maxFrames: 600));
        Assert.True(await StepUntilAsync(() => !Player.Death.IsDialogOpen, maxFrames: 600));
    }
}
```

`Respawn()` clicks the button with a real mouse click, so the dialog, the button and the respawn packet all run. It returns `false` for a player that is not dead, and a world with a limited number of lives leaves the button out once they are spent.

A headless player has no screen, so `player.RespawnAsync()` on the server sends the same packet; see [Writing Server Scenarios](writing-server-scenarios.md).

## Packet Tracing

`PacketTracer` captures which packets cross the loopback boundary:

```csharp
public class PacketTracingTests : ClientServerScenarioBase
{
    [ClientServerScenario]
    public async Task ChatMessage_SendsCorrectPacket()
    {
        var tracer = new PacketTracer();
        tracer.StartTracing();

        await ExecuteCommandAsPlayerAsync(ServerPlayer, "/say hello");
        Session.StepFrames(10);

        tracer.StopTracing();

        // Assert packet 48 (chat) was sent client-to-server
        tracer.AssertClientSentPacket(48);
    }
}
```

## Network Degradation

Inject simulated adverse network conditions before stepping:

```csharp
[ClientServerScenario]
public async Task ClientReconnects_AfterPacketLoss()
{
    var profile = new DegradedNetworkProfile
    {
        LatencyMs = 100,
        PacketDropRate = 0.3f,
        JitterMs = 20
    };

    Client.NetworkDegradation.Configure(profile);
    Session.StepFrames(120);
    Client.NetworkDegradation.Reset();

    ClientServerAssert.PlayerPositionSynced(Session);
}
```

The profile also caps the bandwidth per direction (`BandwidthKbps`: packets queue behind each other), applies to one direction
only (`Direction`), and can take the link down (`Outage`: datagrams are dropped and TCP packets are held until the profile changes).
`NetworkScript` runs a timeline of profiles on the link's clock, so an outage and its recovery need no frame counting:

```csharp
Client.NetworkDegradation.Run(NetworkScript.Begin(DegradedNetworkProfile.None)
    .Then(1000, new DegradedNetworkProfile(Outage: true))
    .Then(3000, DegradedNetworkProfile.None));
```

`Filter` drops the packets a predicate selects, whatever the profile is. The predicate sees the direction, the transport, the packet id,
and for a mod's message the channel name and the message id. The filter stays until its handle is disposed:

```csharp
using (Client.NetworkDegradation.Filter(p => p.Channel == "mymod" && p.MessageId == 2))
{
    await Session.HoldAsync(PlayerAction.Forward, 60);
}
```

A filter that drops over TCP stands in for a lost message: the link drops the whole message, which TCP itself never does.

## Data Files

`[DataFiles]` puts files, such as mod configs, into the server's data folder, the client's, or both, before they boot. `{{pharos:port:NAME}}` placeholders get the same free port on both sides, read back with `DataFilePort("NAME")`. Each side's mod API reads its own folder. See [Data files](data-files.md).

## Mod Network Messages

`Client.ModNetwork` records every message the client's mods send and receive on their network channels, TCP and UDP, from the moment the client boots. It decodes them into your types, and hands messages to the client's handlers as if the server had sent them. It works on an engine-mode client only.

```csharp
// A look-alike of the mod's message: same [ProtoMember] numbers, matched by type name.
[ProtoContract] public class SyncPacket { [ProtoMember(1)] public int Version { get; set; } }
[ProtoContract] public class SyncAck { [ProtoMember(1)] public int Version { get; set; } }

ModMessage delivered = await Client!.ModNetwork.DeliverAsync("mymod", new SyncPacket { Version = 1 });
SyncAck ack = await Client.ModNetwork.WaitForSentAsync<SyncAck>("mymod", since: delivered.Sequence);
Assert.Equal(1, ack.Version);
```

- **Reading.**
  - `Sent<T>(channel)` and `Received<T>(channel)` decode the recorded messages of a type.
  - `Of<T>(channel, direction)` and `Messages(channel)` give their details: sequence, frame, channel, UDP or not, message id, registered type name, raw bytes, and whether a test injected it.
- **Matching types.** A test cannot reference a mod's types when the game compiles the mod from source. So `T` is matched to the channel's registered type by itself, then by full name, then by name. Pass `messageType` to name it outright. Protobuf decodes by member number, so a look-alike class with the same `[ProtoMember]` numbers works.
- **Delivering.** `DeliverAsync<T>(channel, message)` calls the channel's handler on the client thread, the way a server message reaches it, then steps a frame. A handler that throws throws out of it, and it fails when the channel, the type or the handler is missing. `DeliverAsync(channel, messageId, bytes)` sends raw data: an old protocol version, or a malformed message.
- **Waiting.** `WaitForSentAsync<T>` and `WaitForReceivedAsync<T>` step frames until a matching message comes after `since` (by default, now). A reply a handler sends during `DeliverAsync` is already recorded when it returns, so pass the delivered message's `Sequence` as `since`.
- **Channels.** `Channels()` lists each channel with its message types and ids. `Mark()` and `Clear()` help bracket a step.

A UDP message counts as sent when the client hands it to its socket: a degraded network may still drop it. The newest 10,000 messages are kept. A class whose pair is reused between tests (the default rollback isolation) starts each test with none; sequence numbers keep growing. Messages that do not decode as `T`, such as a malformed one a test delivered, are left out of `Sent<T>`, `Received<T>` and the waits.

## Game Events

`ServerHost.Events.Record(filter)` and `Client.Events.Record(filter)` record each side's game
events as typed records: blocks placed, broken and used, entities spawning and dying, players
respawning, and more. A server log's `WaitForAsync` steps the whole session. See
[Game events](inspection-api.md#game-events-record-and-assert).

## Seeded Randomness

`[Seeded]` seeds both sides' random generators before each test; see `docs/writing-server-scenarios.md`, "Seeded randomness". `SeedRandom(n)` reseeds both sides during a test. `ServerHost.Random.Seed(n)` and `Client.Random.Seed(n)` reseed one side each, together with the process-wide statics.

## Lifecycle

`ClientServerScenarioBase` handles the full lifecycle:

1. Boot embedded server in an isolated sandbox directory
2. Initialize headless client with offscreen GLFW context and null audio
3. Connect client to server over in-process loopback
4. Run the test method
5. Under `Rollback`, roll the world back and keep the pair for the next test of the class (see [Isolation](#isolation)); otherwise go on below
6. Disconnect client
7. Drain server background tasks
8. Stop and dispose server; delete sandbox directory

The default watchdog is 180 seconds. Override with `[ClientServerScenario(TimeoutMs = 60_000)]`.

## Isolation

Override `WorldIsolation`, or set `[ServerWorld(Isolation = ...)]`, to choose what the next test of the same class starts from. `[ServerWorld]` on a client-server class also sets its world: seed, play style and world type.

| Mode | Behavior |
|------|----------|
| `Rollback` (default) | The server, the client and its connection stay up. The world is put back in place as it was when the client joined. |
| `Restart` | Every test boots a new server and client. `Recycle` does the same here. |

Under `Rollback`, after each test:

- **Test players:** they leave.
- **World:** the snapshot taken after the join is restored on the server's game thread (see [Rollback](writing-server-scenarios.md#rollback)).
- **Player:** the joined player's health, satiety, stats, spawn point, role, privileges and mod data are put back, and a player that died is revived. The rollback waits until the client sees it alive, with the server's health and no death dialog. `Isolation.PlayersRestored` is 1. Override `RestorePlayerAttribute(key)` or `RestoreModData(key)` to keep a key from test to test (see [Opting keys out](writing-server-scenarios.md#opting-keys-out)).
- **Joined player:** it goes back to where it stood, with the game mode and inventories it had.
- **Client:** it is sent the restored chunks. Its held controls are released and its dialogs closed. Its packet recorder, network degradation, sound recorder and logs are reset.

- **Listeners:** tick listeners, delayed callbacks and event-bus listeners the test registered, on the server and on the client, are removed, as are block-position callbacks the test's changes scheduled (see [Listeners a test leaves](writing-server-scenarios.md#listeners-a-test-leaves)).
- **Mods:** once the client has the world back, `pharos:rollback:restored` fires on the server's event bus, then on the client's, and the class's `OnRollbackRestored()` runs. `pharos:rollback:captured` fires on both sides once, when the world is captured after the join (see [Mods and rollbacks](writing-server-scenarios.md#mods-and-rollbacks)).

The next test of the class gets the same client, already joined, with no boot. A test that disconnects the client, cuts its link, reconnects it (`Session.ReconnectAsync()`, see "Network conditions and disconnects" in [engine-mode.md](engine-mode.md)), or overrides `WaitForPlayerJoinOnInit` to false gets a freshly booted pair, as does the next test after a failed rollback.

```csharp
public class ExpensiveSetupTests : ClientServerScenarioBase
{
    // Every test boots its own pair.
    protected override WorldIsolation WorldIsolation => WorldIsolation.Restart;
}
```

A client counts the time from the server's calendar packets. `Session.WaitForCalendarSyncAsync()` steps until the client's calendar matches the server's: to the second when frozen, within 60 game seconds while time runs. It throws a `TimeoutException` naming both times when they do not meet within its frame budget:

```csharp
ServerHost!.Calendar.Freeze();               // first, or time runs on between the calls
ServerHost.Calendar.SetTime(hourOfDay: 22);
await Session!.WaitForCalendarSyncAsync();
Assert.Equal(22f, Client!.RunOnClientThread(() => Client.Client.Calendar.HourOfDay));
```

A rollback waits for the same before the next test. Of the weather, a headless client takes the precipitation override at once; cloud patterns and wind reach a client as it renders them, so assert those on the server (see [Calendar and Weather](writing-server-scenarios.md#calendar-and-weather)).

`Isolation` and `StrictIsolation` work as for server scenarios (see [Isolation report](writing-server-scenarios.md#isolation-report)). A test that disconnects the client on purpose cannot be rolled back, so under `StrictIsolation` it fails.

```csharp
[ServerWorld(Isolation = Isolation.Rollback, StrictIsolation = true)]
public class MyTests : ClientServerScenarioBase
{
    protected override void OnRollbackRestored() => MyModSystem.Instance.ReloadFromWorld();
}
```

