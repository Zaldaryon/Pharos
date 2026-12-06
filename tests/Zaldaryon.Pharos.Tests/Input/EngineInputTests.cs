using System.Text.Json;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Xunit;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Input;
using Zaldaryon.Pharos.Reporting;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Input;

[Collection("Sequential")]
public class EngineInputTests : ClientServerScenarioBase
{
    protected override HeadlessClientOptions ClientOptions => new()
    {
        BootMode = ClientBootMode.Engine,
        Width = 640,
        Height = 360,
    };

    [ClientServerScenario]
    public async Task HotkeyPress_OpensTheBoundDialog()
    {
        await StepUntilAsync(() => false, maxFrames: 10);

        Client!.Input.PressKey(GlKeys.C);
        bool opened = await StepUntilAsync(() => OpenDialogs().Contains("GuiDialogCharacter"), maxFrames: 120);

        Assert.True(opened, $"Character dialog did not open. Open dialogs: {string.Join(", ", OpenDialogs())}");
    }

    [ClientServerScenario]
    public async Task HoldingW_WalksThePlayerForwardOnBothSides()
    {
        // Let the player settle on the ground first.
        await StepUntilAsync(() => false, maxFrames: 60);
        Vec3d start = Client!.Client.EntityPlayer.Pos.XYZ.Clone();

        Client.Input.InjectKey(VirtualKey.W, pressed: true);
        await StepUntilAsync(() => false, maxFrames: 90);
        Client.Input.InjectKey(VirtualKey.W, pressed: false);
        await StepUntilAsync(() => false, maxFrames: 30);

        double clientMoved = Client.Client.EntityPlayer.Pos.XYZ.HorizontalSquareDistanceTo(start);
        Assert.True(clientMoved > 1, $"Player moved only {Math.Sqrt(clientMoved):F2} blocks on the client");

        // The client reports its movement to the server.
        var serverEntity = Server!.GetClientByPlayername(PlayerName).Entityplayer;
        double serverMoved = serverEntity.Pos.XYZ.HorizontalSquareDistanceTo(start);
        Assert.True(serverMoved > 1, $"Player moved only {Math.Sqrt(serverMoved):F2} blocks on the server");
    }

    [ClientServerScenario]
    public async Task MouseDelta_TurnsTheCamera()
    {
        await StepUntilAsync(() => Client!.Client.MouseGrabbed, maxFrames: 120);
        float yawBefore = Client!.Client.EntityPlayer.Pos.Yaw;

        for (int i = 0; i < 10; i++)
        {
            Client.Input.InjectMouseDelta(40, 0);
            await StepUntilAsync(() => false, maxFrames: 1);
        }

        await StepUntilAsync(() => false, maxFrames: 10);
        float yawAfter = Client.Client.EntityPlayer.Pos.Yaw;

        Assert.True(Client.Client.MouseGrabbed, "The mouse was never grabbed, so mouse look is off");
        Assert.NotEqual(yawBefore, yawAfter, 3);
    }

    [ClientServerTheory]
    [ClientSettingsMatrix(
        "directMouseMode:true",
        "immersiveMouseMode:true",
        "invertMouseYAxis:true",
        "mouseSensivity:100",
        "mouseSmoothing:100")]
    public async Task RelativeMouseMovement_UsesTheSelectedVanillaSettings(ClientSettingsProfile profile)
    {
        // DirectMouseMode is exposed by the game but is not part of its default settings table,
        // so the matrix's key:value shorthand cannot infer its bool type.
        ClientSettingsProfile selectedProfile = profile.Name == "directMouseMode:true"
            ? ClientSettingsProfile.Of(profile.Name, ("directMouseMode", true))
            : profile;
        bool rawMouseMotionBefore = RawMouseMotionEnabled();
        using IDisposable settings = Client!.Settings.Apply(selectedProfile);
        await StepUntilAsync(() => Client!.Client.MouseGrabbed, maxFrames: 120);

        if (profile.Name == "immersiveMouseMode:true")
        {
            Client.Input.PressKey(GlKeys.C);
            await StepUntilAsync(() => OpenDialogs().Contains("GuiDialogCharacter"), maxFrames: 120);
        }

        Client.RunOnClientThread(() => Client.Client.EntityPlayer.Pos.Pitch = 3f);
        float yawBefore = Client.Client.EntityPlayer.Pos.Yaw;
        float pitchBefore = Client.Client.EntityPlayer.Pos.Pitch;
        (double mouseDeltaBefore, double delayedMouseDeltaBefore) = Client.RunOnClientThread(
            () => (Client.Client.MouseDeltaX, Client.Client.DelayedMouseDeltaX));

        await Client.Input.MoveMouseAsync(24, 24);

        float yawAfter = Client.Client.EntityPlayer.Pos.Yaw;
        float pitchAfter = Client.Client.EntityPlayer.Pos.Pitch;
        (double mouseDeltaAfter, double delayedMouseDeltaAfter, int sensitivity, int smoothing, bool directMouseMode) =
            Client.RunOnClientThread(() =>
                (Client.Client.MouseDeltaX,
                    Client.Client.DelayedMouseDeltaX,
                    Vintagestory.Client.NoObf.ClientSettings.MouseSensivity,
                    Vintagestory.Client.NoObf.ClientSettings.MouseSmoothing,
                    Vintagestory.Client.NoObf.ClientSettings.DirectMouseMode));
        double rawMouseDelta = mouseDeltaAfter - mouseDeltaBefore;
        double smoothedMouseDelta = delayedMouseDeltaAfter - delayedMouseDeltaBefore;
        double expectedMouseDelta = 24 * sensitivity / 100.0;
        double smoothingFactor = Math.Clamp((smoothing / 100.0) * 1.25, 0.01, 1.0);

        Assert.NotEqual(yawBefore, yawAfter, 4);
        Assert.Equal(expectedMouseDelta, rawMouseDelta, 5);
        double expectedSmoothedDelta = expectedMouseDelta * smoothingFactor;
        Assert.InRange(smoothedMouseDelta, expectedSmoothedDelta * 0.98, expectedSmoothedDelta * 1.02);
        if (profile.Name == "directMouseMode:true")
        {
            Assert.True(directMouseMode);
            bool rawMouseMotionSupported = Client.RunOnClientThread(() => GLFW.RawMouseMotionSupported());
            Assert.Equal(rawMouseMotionSupported, RawMouseMotionEnabled());
            settings.Dispose();
            Assert.Equal(rawMouseMotionBefore, RawMouseMotionEnabled());
        }

        if (profile.Name == "mouseSensivity:100") Assert.Equal(100, sensitivity);
        if (profile.Name == "mouseSmoothing:100") Assert.Equal(100, smoothing);
        if (profile.Name == "invertMouseYAxis:true")
        {
            Assert.True(pitchAfter < pitchBefore, $"Inverted mouse moved pitch from {pitchBefore} to {pitchAfter}");
        }

        if (profile.Name == "immersiveMouseMode:true")
        {
            Assert.True(Client.Client.MouseGrabbed, "Immersive mouse mode should keep camera control while the character dialog is open");
        }
    }

    [ClientServerScenario]
    public async Task ChatTypedOnTheClient_ReachesTheServer()
    {
        List<string> chat = [];
        ServerHost!.RunOnGameThread(() => ((ICoreServerAPI)Server!.Api).Event.PlayerChat +=
            (IServerPlayer byPlayer, int channelId, ref string message, ref string data, Vintagestory.API.Datastructures.BoolRef consumed) => chat.Add(message));
        await StepUntilAsync(() => false, maxFrames: 10);

        Client!.Input.PressKey(GlKeys.T);
        await StepUntilAsync(() => false, maxFrames: 10);
        Client.Input.TypeText("typed through the client");
        await StepUntilAsync(() => false, maxFrames: 5);
        string typed = Client.RunOnClientThread(() =>
        {
            var hud = Client.Client.api.Gui.LoadedGuis.First(g => g.GetType().Name == "HudDialogChat");
            return hud.Composers["chat"]?.GetChatInput("chatinput")?.GetText() ?? "<no chat input>";
        });
        Assert.Contains("typed through the client", typed);
        Client.Input.PressKey(GlKeys.Enter);

        bool received = await StepUntilAsync(() => chat.Any(m => m.Contains("typed through the client")), maxFrames: 300);
        Assert.True(received, "The chat line typed on the client never reached the server");
    }

    [ClientServerScenario]
    public async Task ScrollWheel_ChangesTheActiveHotbarSlot()
    {
        await StepUntilAsync(() => false, maxFrames: 20);
        int before = Client!.Client.player.InventoryManager.ActiveHotbarSlotNumber;

        Client.Input.InjectScroll(-1);
        bool changed = await StepUntilAsync(() => Client.Client.player.InventoryManager.ActiveHotbarSlotNumber != before, maxFrames: 30);

        Assert.True(changed, "The active hotbar slot did not change");
    }

    [ClientServerTheory]
    [ClientSettingsMatrix("mouseWheelSensivity:0")]
    public async Task ScrollWheel_ZeroSensitivityDoesNotChangeTheHotbar(ClientSettingsProfile profile)
    {
        using IDisposable settings = Client!.Settings.Apply(profile);
        await StepUntilAsync(() => false, maxFrames: 20);
        int before = Client.Client.player.InventoryManager.ActiveHotbarSlotNumber;

        Client.Input.InjectScroll(-1);
        await StepUntilAsync(() => false, maxFrames: 30);

        Assert.Equal(before, Client.Client.player.InventoryManager.ActiveHotbarSlotNumber);
    }

    [ClientServerScenario]
    public async Task HoldingAKeyWithRepeat_TypesRepeatedCharacters()
    {
        await StepUntilAsync(() => false, maxFrames: 10);
        Client!.Input.PressKey(GlKeys.T);
        await StepUntilAsync(() => false, maxFrames: 10);

        await Client.Input.HoldKeyAsync(GlKeys.A, frames: 45, repeat: true);

        string typed = Client.RunOnClientThread(() =>
        {
            var chat = Client.Client.api.Gui.LoadedGuis.First(g => g.GetType().Name == "HudDialogChat");
            return chat.Composers["chat"]?.GetChatInput("chatinput")?.GetText() ?? string.Empty;
        });
        Assert.True(typed.Count(character => character == 'a') >= 5, $"Expected repeated 'a' input, got '{typed}'");
        Assert.False(Client.Input.IsKeyDown(GlKeys.A), "Held key was not released after the requested frames");
    }

    [ClientServerScenario]
    public async Task LosingFocus_ReleasesHeldKeysAndCanRegainFocus()
    {
        await StepUntilAsync(() => false, maxFrames: 20);
        List<bool> focusChanges = [];
        Client!.RunOnClientThread(() => Client.Platform.RegisterOnFocusChange(focusChanges.Add));
        Client!.Input.InjectKey(VirtualKey.W, pressed: true);
        Client.Input.InjectMouseButton(VirtualMouseButton.Left, pressed: true);
        Assert.True(Client.RunOnClientThread(() => Client.Client.KeyboardState[(int)GlKeys.W]));
        Assert.True(Client.RunOnClientThread(() => Client.Client.MouseStateRaw.Left));

        await Client.Window.LoseFocusAsync();

        Assert.False(Client.Window.IsFocused);
        Assert.False(Client.Input.IsKeyDown(GlKeys.W));
        Assert.False(Client.Input.IsMouseButtonDown(VirtualMouseButton.Left));
        Assert.False(Client.RunOnClientThread(() => Client.Client.KeyboardState[(int)GlKeys.W]));
        Assert.False(Client.RunOnClientThread(() => Client.Client.MouseStateRaw.Left));
        Assert.Contains(false, focusChanges);
        await Client.Window.GainFocusAsync();
        Assert.True(Client.Window.IsFocused);
        Assert.Contains(true, focusChanges);
    }

    [ClientServerScenario]
    public async Task FileDrop_RaisesTheNativeHandlerForSandboxFiles()
    {
        string fixturePath = Path.Combine(Client!.DataPath!, "Fixtures", "house.json");
        Directory.CreateDirectory(Path.GetDirectoryName(fixturePath)!);
        await File.WriteAllTextAsync(fixturePath, "{}");
        string secondFixturePath = Path.Combine(Client.DataPath!, "Fixtures", "second.json");
        await File.WriteAllTextAsync(secondFixturePath, "{}");
        string? received = null;
        Client.RunOnClientThread(() => Client.Platform.SetFileDropHandler(path => received = path));

        await Client.Window.DropFilesAsync(["Fixtures/house.json", "Fixtures/second.json"]);

        Assert.Equal(Path.GetFullPath(fixturePath), received);
        await Assert.ThrowsAsync<ArgumentException>(() => Client.Window.DropFilesAsync(["../outside.json"]));
        await Assert.ThrowsAsync<ArgumentException>(() => Client.Window.DropFilesAsync([fixturePath]));
    }

    [ClientServerScenario]
    public async Task VirtualGamepad_ExposesConnectedStateAxesAndButtonsThroughGlfw()
    {
        await StepUntilAsync(() => false, maxFrames: 10);
        VirtualGamepad gamepad = Client!.Input.Gamepad(0);
        Assert.False(Client.RunOnClientThread(() => GLFW.JoystickPresent(0)));
        Assert.False(Client.RunOnClientThread(() => GLFW.JoystickPresent(1)));

        gamepad.Connect(GamepadLayout.Xbox);
        gamepad.SetAxis(GamepadAxis.LeftY, -1f);
        gamepad.Press(GamepadButton.A);

        (bool present, bool isGamepad, float[] axes, JoystickInputAction[] buttons, bool stateAvailable, float stateAxis, byte stateButton) =
            Client.RunOnClientThread(() =>
            {
                bool stateAvailable = GLFW.GetGamepadState(0, out GamepadState state);
                (float stateAxis, byte stateButton) = ReadGamepadState(state);
                return (
                    GLFW.JoystickPresent(0),
                    GLFW.JoystickIsGamepad(0),
                    GLFW.GetJoystickAxes(0).ToArray(),
                    GLFW.GetJoystickButtons(0).ToArray(),
                    stateAvailable,
                    stateAxis,
                    stateButton);
            });

        Assert.True(present);
        Assert.True(isGamepad);
        Assert.Equal(-1f, axes[(int)GamepadAxis.LeftY]);
        Assert.Equal(JoystickInputAction.Press, buttons[(int)GamepadButton.A]);
        Assert.True(stateAvailable);
        Assert.Equal(-1f, stateAxis);
        Assert.Equal((byte)JoystickInputAction.Press, stateButton);

        gamepad.Disconnect();
        Assert.False(Client.RunOnClientThread(() => GLFW.JoystickPresent(0)));
    }

    [ClientServerScenario]
    public async Task SeededMonkey_ReplaysTheSameMouseAndScrollEvents()
    {
        MonkeyOptions options = new()
        {
            Seed = 42,
            Events = 32,
            Kinds = MonkeyInput.MouseMove | MonkeyInput.Scroll,
            RecoverAfterEvents = 0,
        };

        MonkeyReport first = await Client!.Monkey.RunAsync(options);
        MonkeyReport second = await Client.Monkey.RunAsync(options);

        Assert.True(first.Passed, first.ToString());
        Assert.True(second.Passed, second.ToString());
        Assert.Equal(JsonSerializer.Serialize(first.Input.Events), JsonSerializer.Serialize(second.Input.Events));

        MonkeyReport replay = await Client.Monkey.ReplayAsync(first.Input);

        Assert.True(replay.Passed, replay.ToString());
        Assert.Equal(JsonSerializer.Serialize(first.Input.Events), JsonSerializer.Serialize(replay.Input.Events));
    }

    [ClientServerScenario]
    public async Task SeededMonkeyFailure_SavesAReplayableInputLog()
    {
        MonkeyOptions options = new()
        {
            Seed = 7,
            Events = 1,
            Kinds = MonkeyInput.MouseMove,
            Invariants = [new MonkeyInvariant("forced-regression", _ => "forced test failure")],
        };

        MonkeyReport failed = await Client!.Monkey.RunAsync(options);
        Assert.False(failed.Passed);
        Assert.Contains("seed 7", failed.ToString(), StringComparison.Ordinal);
        Assert.NotNull(failed.ArtifactPath);
        string artifactPath = Assert.IsType<string>(failed.ArtifactPath);
        Assert.True(File.Exists(artifactPath));

        try
        {
            MonkeyReport replay = await Client.Monkey.ReplayAsync(artifactPath);
            Assert.True(replay.Passed, replay.ToString());
            Assert.Equal(JsonSerializer.Serialize(failed.Input.Events), JsonSerializer.Serialize(replay.Input.Events));
        }
        finally
        {
            File.Delete(artifactPath);
        }
    }

    [ClientServerScenario]
    public async Task SeededMonkeyFailure_CanBeShrunkAfterResettingTheScenario()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pharos-monkey-shrink-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "failure.pharosinput");
        MonkeyOptions options = new()
        {
            Seed = 9,
            Events = 2,
            Kinds = MonkeyInput.MouseMove,
            Invariants = [new MonkeyInvariant("forced-regression", _ => "forced test failure")],
        };
        MonkeyInputLog log = new(MonkeyInputLog.CurrentVersion, options.Seed,
        [
            new MonkeyEvent { Frame = 0, Kind = MonkeyEventKind.MouseMove, X = 10, Y = 10 },
            new MonkeyEvent { Frame = 1, Kind = MonkeyEventKind.MouseMove, X = 20, Y = 20 },
        ]);
        int resets = 0;
        string? previousArtifactRoot = FailureArtifactWriter.RootOverride;
        FailureArtifactWriter.RootOverride = Path.Combine(directory, "artifacts");

        try
        {
            await ClientInputMonkey.WriteLogAsync(path, log, CancellationToken.None);
            MonkeyInputLog minimized = await Client!.Monkey.ShrinkAsync(path, _ =>
            {
                resets++;
                return Task.CompletedTask;
            }, options: options);

            Assert.Single(minimized.Events);
            Assert.True(resets > 1, $"Expected a reset before the original replay and each candidate; observed {resets} reset(s).");
            Assert.True(File.Exists(Path.ChangeExtension(Path.GetFullPath(path), ".minimized.pharosinput")));
        }
        finally
        {
            FailureArtifactWriter.RootOverride = previousArtifactRoot;
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static unsafe (float Axis, byte Button) ReadGamepadState(GamepadState state)
    {
        float* axes = state.Axes;
        byte* buttons = state.Buttons;
        return (axes[(int)GamepadAxis.LeftY], buttons[(int)GamepadButton.A]);
    }

    private List<string> OpenDialogs() =>
        Client!.RunOnClientThread(() => Client.Client.api.Gui.OpenedGuis.Select(g => g.GetType().Name).ToList());

    private unsafe bool RawMouseMotionEnabled() => Client!.RunOnClientThread(() =>
        GLFW.GetInputMode(Client.Window.NativeWindow.WindowPtr, RawMouseMotionAttribute.RawMouseMotion));
}
