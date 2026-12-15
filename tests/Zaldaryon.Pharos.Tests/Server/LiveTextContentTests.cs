using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;
using Zaldaryon.Pharos.Tests.Support;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Tests.Server;

/// <summary>The books, signs, lore, clutter and bookshelves that live on a server.</summary>
[Collection("Sequential")]
[Trait(PharosTraits.Category, PharosTraits.Live)]
public sealed class LiveTextContentTests : ServerScenarioBase
{
    [ServerScenario]
    public async Task LoreDiscovery_IsStoredOnThePlayerWhoReadsIt()
    {
        ServerTestPlayer alice = await CreateTestPlayerAsync(PlayerNames.Next());
        ServerTestPlayer bob = await CreateTestPlayerAsync(PlayerNames.Next());
        Item lore = Server.RunOnGameThread(() => Server.Api.World.Items.First(item => IsGameType(item, "ItemRandomLore")));
        ItemSlot aliceSlot = PrepareLoreItem(alice, lore, "return");
        LoreDiscoveryResult? discovered = await alice.Journal.DiscoverAsync(aliceSlot);

        Assert.NotNull(discovered);
        Assert.Equal("return", discovered.Code);
        Assert.Single(discovered.Chapters);
        Assert.Equal(0, discovered.Chapters[0].ChapterId);
        Assert.Contains("return", alice.Journal.DiscoveredLoreCodes);
        Assert.True(alice.Journal.DidDiscoverLore("return", 0));
        Assert.Contains(alice.Journal.Entries, entry => entry.Code == "return" && entry.Chapters.Count == 1);
        Assert.Empty(bob.Journal.Entries);
        Assert.DoesNotContain("return", bob.Journal.DiscoveredLoreCodes);

        ItemSlot bobSlot = PrepareLoreItem(bob, lore, "return");
        LoreDiscoveryResult? bobDiscovery = await bob.Journal.DiscoverAsync(bobSlot);

        Assert.NotNull(bobDiscovery);
        Assert.True(bob.Journal.DidDiscoverLore("return", 0));
        Assert.Contains(bob.Journal.Entries, entry => entry.Code == "return" && entry.Chapters.Count == 1);
        Assert.True(alice.Journal.DidDiscoverLore("return", 0));
    }

    [ServerScenario]
    public async Task EditableBook_UsesTheServerEditChannelAndLimits()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Item book = Server.RunOnGameThread(() => Server.Api.World.Items.First(item =>
            IsGameType(item, "ItemBook") && item.Attributes["editable"].AsBool(false)));
        player.GiveItem(book.Code.ToString());
        ItemSlot slot = FindHotbarItem(player, book);
        string title = new('T', 81);

        BookTextSnapshot stored = await Server.Text.WriteBookAsync(player, slot, title, ["first page", "second page"], sign: true);

        Assert.Equal(new string('T', 80), stored.Title);
        Assert.Equal(["first page", "second page"], stored.Pages);
        Assert.Equal("first page___NEWPAGE___second page", stored.Text);
        Assert.Equal(player.PlayerName, stored.SignedBy);
        BookTextSnapshot readBack = Server.Text.ReadBook(slot);
        Assert.Equal(stored.Title, readBack.Title);
        Assert.Equal(stored.Text, readBack.Text);
        Assert.Equal(stored.Pages, readBack.Pages);
        Assert.Equal(stored.SignedBy, readBack.SignedBy);
    }

    [ServerScenario]
    public async Task SignEdit_UsesThePlayersBlockEntityPacket()
    {
        ServerTestPlayer player = await CreateTestPlayerAsync(PlayerNames.Next());
        Block sign = Server.Api.World.GetBlock(new AssetLocation("game:sign-ground-north"))!;
        BlockPos position = player.Entity!.Pos.AsBlockPos.AddCopy(2, -1, 0);
        Server.RunOnGameThread(() => Server.Api.World.BlockAccessor.SetBlock(sign.BlockId, position));
        SignTextDriver driver = Server.Text.Sign(position);
        const string expected = "Keep out";

        string stored = await driver.WriteAsync(player, expected);

        Assert.Equal(expected, stored);
        Assert.Equal(expected, driver.Read().Text);
    }

    [ServerScenario]
    public async Task PlaceAll_InitializesClutterAndBookshelfVariantsInsideThePlot()
    {
        IReadOnlyList<ClutterType> types = Server.Clutter.Types;
        Assert.NotEmpty(types);
        Assert.Contains(types, type => type.BlockCode == "game:bookshelf");
        Assert.Contains(types, type => type.LoreCode is not null);

        await using TestPlot plot = await Server.Plots.AllocateAsync(8, 8);
        IReadOnlyList<ClutterPlacement> placements = Server.Clutter.PlaceAll(plot);

        Assert.Equal(types.Count, placements.Count);
        foreach (ClutterPlacement placement in placements)
        {
            Assert.Equal(placement.Type.BlockCode, Server.GetBlock(placement.Position).Code.ToString());
            BlockEntity blockEntity = Server.GetBlockEntity(placement.Position)!;
            Assert.NotNull(blockEntity);
            Assert.Contains(blockEntity.Behaviors, behavior =>
                string.Equals(GameMembers.TryGet(behavior, "Type") as string, placement.Type.Type, StringComparison.Ordinal));
            if (placement.Type.Type2 is not null)
            {
                Assert.Contains(blockEntity.Behaviors, behavior =>
                    string.Equals(GameMembers.TryGet(behavior, "Type2") as string, placement.Type.Type2, StringComparison.Ordinal));
            }
            if (placement.Type.LoreCode is not null)
            {
                Assert.Contains(blockEntity.Behaviors, behavior =>
                    string.Equals(GameMembers.TryGet(behavior, "LoreCode") as string, placement.Type.LoreCode, StringComparison.Ordinal));
            }
        }

        ClutterPlacement standardShelf = placements.First(placement => placement.Type.BlockCode == "game:bookshelf");
        Assert.Equal("bookshelf", Server.Inventories.At(standardShelf.Position).InventoryClassName);
    }

    private ItemSlot FindHotbarItem(ServerTestPlayer player, CollectibleObject collectible) => Server.RunOnGameThread(() =>
    {
        IInventory hotbar = player.Player!.InventoryManager.GetHotbarInventory();
        foreach (int index in Enumerable.Range(0, hotbar.Count))
        {
            ItemSlot? slot = hotbar[index];
            if (slot?.Itemstack?.Collectible is { } item && ReferenceEquals(item, collectible)) return slot;
        }

        throw new InvalidOperationException($"The hotbar does not contain '{collectible.Code}'.");
    });

    private ItemSlot PrepareLoreItem(ServerTestPlayer player, Item lore, string discoveryCode)
    {
        player.GiveItem(lore.Code.ToString());
        return Server.RunOnGameThread(() =>
        {
            ItemSlot active = player.Player!.InventoryManager.ActiveHotbarSlot;
            Assert.Equal(lore.Code, active.Itemstack?.Collectible.Code);
            active.Itemstack!.Attributes.SetString("category", "tobias");
            active.Itemstack.Attributes.SetString("discoveryCode", discoveryCode);
            active.Itemstack.Attributes["chapterIds"] = new IntArrayAttribute([0]);
            return active;
        });
    }

    private static bool IsGameType(object instance, string typeName)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == $"Vintagestory.GameContent.{typeName}") return true;
        }

        return false;
    }
}
