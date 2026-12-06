using System.Text.Json;
using Vintagestory.API.Common;
using Xunit;
using Zaldaryon.Pharos.Input;
using Zaldaryon.Pharos.Reporting;

namespace Zaldaryon.Pharos.Tests.Input;

public sealed class ClientInputMonkeyTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(601)]
    public async Task RunAsync_RejectsDialogSettleFramesOutsideTheSupportedRange(int frames)
    {
        ClientInputMonkey monkey = new(null!);

        ArgumentOutOfRangeException error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            monkey.RunAsync(new MonkeyOptions { Events = 1, DialogSettleFrames = frames }));

        Assert.Equal(nameof(MonkeyOptions.DialogSettleFrames), error.ParamName);
    }

    [Fact]
    public void SeededRandom_SameSeedProducesTheSameSequence()
    {
        ClientInputMonkey.SeededRandom first = new(42);
        ClientInputMonkey.SeededRandom second = new(42);

        Assert.Equal(Enumerable.Range(0, 100).Select(_ => first.Next(0, 10_000)),
            Enumerable.Range(0, 100).Select(_ => second.Next(0, 10_000)));
    }

    [Fact]
    public async Task InputLog_ValidEventsRoundTrip()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pharos-monkey-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "events.pharosinput");
        MonkeyInputLog expected = new(MonkeyInputLog.CurrentVersion, 42,
        [
            new MonkeyEvent { Frame = 0, Kind = MonkeyEventKind.MouseMove, X = 12, Y = 24 },
            new MonkeyEvent { Frame = 1, Kind = MonkeyEventKind.GuiClick, Dialog = "Dialog", Composer = "main", ElementKey = "button", X = 32, Y = 48 },
            new MonkeyEvent { Frame = 2, Kind = MonkeyEventKind.RecoverCloseDialogs, Dialogs = ["GuiDialogCharacter"] },
            new MonkeyEvent { Frame = 2, Kind = MonkeyEventKind.Hotkey, Code = "inventorydialog", HoldFrames = 2 },
        ]) { DialogSettleFrames = 0 };

        try
        {
            await ClientInputMonkey.WriteLogAsync(path, expected, CancellationToken.None);
            MonkeyInputLog actual = await ClientInputMonkey.ReadLogAsync(path, CancellationToken.None);

            Assert.Equal(expected.Version, actual.Version);
            Assert.Equal(expected.Seed, actual.Seed);
            Assert.Equal(expected.DialogSettleFrames, actual.DialogSettleFrames);
            Assert.Equal(JsonSerializer.Serialize(expected.Events), JsonSerializer.Serialize(actual.Events));
            Assert.Contains("\"Kind\": \"GuiClick\"", await File.ReadAllTextAsync(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void InputLog_LegacyJsonUsesTheDefaultDialogSettleFrames()
    {
        MonkeyInputLog log = JsonSerializer.Deserialize<MonkeyInputLog>("""{"Version":1,"Seed":42,"Events":[]}""")!;

        Assert.Equal(60, log.DialogSettleFrames);
    }

    [Fact]
    public async Task InputLog_RejectsChatCommands()
    {
        MonkeyInputLog log = new(MonkeyInputLog.CurrentVersion, 1,
        [new MonkeyEvent
        {
            Frame = 0,
            Kind = MonkeyEventKind.TypeText,
            Dialog = "HudDialogChat",
            Composer = "chat",
            ElementKey = "chatinput",
            Text = "/stop",
        }]);

        string path = Path.Combine(Path.GetTempPath(), "pharos-invalid-monkey-" + Guid.NewGuid().ToString("N"), "events.pharosinput");

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ClientInputMonkey.WriteLogAsync(path, log, CancellationToken.None));
    }

    [Fact]
    public void ItemsConservedInvariant_ReportsTheFirstChangedItem()
    {
        MonkeyCheckContext context = new(
            null!,
            new MonkeyEvent { Frame = 3, Kind = MonkeyEventKind.SlotClick },
            [],
            null,
            new Dictionary<string, int> { ["game:flint"] = 4 },
            new Dictionary<string, int> { ["game:flint"] = 3 });

        string? result = MonkeyInvariants.ItemsConserved.Check(context);

        Assert.Equal("game:flint changed from 4 to 3 across open inventories.", result);
    }

    [Fact]
    public void ItemsConservedInvariant_SkipsWhenTheOpenInventoryScopeChanges()
    {
        MonkeyCheckContext context = new(
            null!,
            new MonkeyEvent { Frame = 3, Kind = MonkeyEventKind.GuiClick },
            [],
            null,
            new Dictionary<string, int> { ["game:flint"] = 4 },
            new Dictionary<string, int>(),
            inventoryScopeChanged: true);

        Assert.Null(MonkeyInvariants.ItemsConserved.Check(context));
    }

    [Fact]
    public void NoLoggedErrorsInvariant_RespectsAllowedFragments()
    {
        MonkeyCheckContext context = new(
            null!,
            new MonkeyEvent { Frame = 0, Kind = MonkeyEventKind.Frame },
            [new LogEntry(EnumAppSide.Client, EnumLogType.Error, "[mymod] expected warning")],
            null,
            new Dictionary<string, int>(),
            new Dictionary<string, int>());

        Assert.Null(MonkeyInvariants.NoLoggedErrors(["expected warning"]).Check(context));
        Assert.Contains("expected warning", MonkeyInvariants.NoNewErrors.Check(context));
    }
}
