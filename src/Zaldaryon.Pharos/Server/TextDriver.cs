using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>The text and author state stored on a book item.</summary>
/// <param name="Title">The title stored by the server.</param>
/// <param name="Text">The full text stored by the server, with page separators.</param>
/// <param name="Pages">The stored pages split at the game's page separator.</param>
/// <param name="SignedBy">The player's name if the book is signed.</param>
public sealed record BookTextSnapshot(string Title, string Text, IReadOnlyList<string> Pages, string? SignedBy);

/// <summary>The text stored on a sign block entity.</summary>
/// <param name="Text">The sign text.</param>
/// <param name="FontSize">The font size stored on the sign.</param>
public sealed record SignTextSnapshot(string Text, float FontSize);

/// <summary>Reads and writes books and signs through Vintage Story's server-side handlers.</summary>
public sealed class TextDriver
{
    private const string PageSeparator = "___NEWPAGE___";
    private readonly EmbeddedServerHost _host;

    internal TextDriver(EmbeddedServerHost host) => _host = host;

    /// <summary>Reads text from a book item slot.</summary>
    /// <param name="slot">The slot containing a book.</param>
    /// <exception cref="InvalidOperationException">The slot is empty or does not contain a book.</exception>
    [TimeDomain(TimeDomain.None)]
    public BookTextSnapshot ReadBook(ItemSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return _host.RunOnGameThread(() => ReadBookCore(slot));
    }

    /// <summary>
    /// Starts an edit session for a player's editable book and sends the same save message as the
    /// editable book dialog. The returned snapshot contains the title and pages after the server
    /// applies its length limits.
    /// </summary>
    /// <param name="player">The connected player saving the book.</param>
    /// <param name="slot">A book in that player's hotbar inventory.</param>
    /// <param name="title">The title to save.</param>
    /// <param name="pages">The page text, in order.</param>
    /// <param name="sign">Whether the server should mark the book as signed by this player.</param>
    /// <param name="ct">Cancels before the save message is sent.</param>
    /// <exception cref="InvalidOperationException">The player is disconnected, the slot is not in their hotbar, or the item is not an unsigned editable book.</exception>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Background)]
    public async Task<BookTextSnapshot> WriteBookAsync(
        ServerTestPlayer player,
        ItemSlot slot,
        string title,
        IReadOnlyList<string> pages,
        bool sign = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(pages);
        if (pages.Any(page => page is null)) throw new ArgumentException("Book pages cannot contain null.", nameof(pages));
        ct.ThrowIfCancellationRequested();

        object editSystem = _host.RunOnGameThread(() =>
        {
            IServerPlayer serverPlayer = RequirePlayer(player);
            if (!ReferenceEquals(slot.Inventory, serverPlayer.InventoryManager.GetHotbarInventory()))
            {
                throw new InvalidOperationException("The book slot must belong to this player's hotbar inventory.");
            }

            if (slot.Itemstack?.Collectible is not { } book
                || !IsSurvivalType(book, "ItemBook")
                || !book.Attributes["editable"].AsBool(false)
                || slot.Itemstack.Attributes.GetString("signedby") is not null)
            {
                throw new InvalidOperationException("The slot must contain an unsigned, editable book.");
            }

            object system = _host.Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModSystemEditableBook")
                ?? throw new InvalidOperationException("The Survival mod's editable book system is not loaded.");
            GameMembers.Call(system, "BeginEdit", serverPlayer, slot);
            return system;
        });

        try
        {
            Type packetType = SurvivalType("EditbookPacket");
            object packet = Activator.CreateInstance(packetType)
                ?? throw new InvalidOperationException("The Survival mod's editable book packet could not be created.");
            GameMembers.RequireField(packetType, "DidSave").SetValue(packet, true);
            GameMembers.RequireField(packetType, "DidSign").SetValue(packet, sign);
            GameMembers.RequireField(packetType, "Text").SetValue(packet, string.Join(PageSeparator, pages));
            GameMembers.RequireField(packetType, "Title").SetValue(packet, title);
            ct.ThrowIfCancellationRequested();
            await player.ModNetwork.SendRuntimeAsync("editablebook", packet, ct: ct).ConfigureAwait(false);
        }
        catch
        {
            _host.RunOnGameThread(() =>
            {
                if (player.Player is { } currentPlayer) GameMembers.Call(editSystem, "CancelEdit", currentPlayer);
            });
            throw;
        }

        return _host.RunOnGameThread(() =>
        {
            RequirePlayer(player);
            return ReadBookCore(slot);
        });
    }

    /// <summary>Gets a sign reader and writer for a block position.</summary>
    /// <param name="position">The sign's position.</param>
    [TimeDomain(TimeDomain.None)]
    public SignTextDriver Sign(BlockPos position)
    {
        ArgumentNullException.ThrowIfNull(position);
        return new SignTextDriver(_host, position.Copy());
    }

    internal IServerPlayer RequirePlayer(ServerTestPlayer player)
    {
        if (!ReferenceEquals(player.RequireBotHost(), _host))
        {
            throw new InvalidOperationException("The player must be joined to this embedded server.");
        }

        return player.Player is { } serverPlayer && player.IsConnected
            ? serverPlayer
            : throw new InvalidOperationException("Text operations require a player joined to the embedded server.");
    }

    private static BookTextSnapshot ReadBookCore(ItemSlot slot)
    {
        ItemStack stack = slot.Itemstack
            ?? throw new InvalidOperationException("The slot is empty.");
        if (!IsSurvivalType(stack.Collectible, "ItemBook"))
        {
            throw new InvalidOperationException($"The item '{stack.Collectible.Code}' is not a book.");
        }

        string text = stack.Attributes.GetString("text", "");
        return new BookTextSnapshot(
            stack.Attributes.GetString("title", ""),
            text,
            text.Split(PageSeparator, StringSplitOptions.None),
            stack.Attributes.GetString("signedby"));
    }

    private static bool IsSurvivalType(object instance, string name)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == $"Vintagestory.GameContent.{name}" && type.Assembly.GetName().Name == "VSSurvivalMod") return true;
        }

        return false;
    }

    private static Type SurvivalType(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(assembly => assembly.GetName().Name == "VSSurvivalMod")?
        .GetType($"Vintagestory.GameContent.{name}", throwOnError: false)
        ?? throw new InvalidOperationException($"The Survival mod type '{name}' is not loaded.");
}

/// <summary>Reads and writes one sign through its block entity packet handler.</summary>
public sealed class SignTextDriver
{
    private readonly EmbeddedServerHost _host;
    private readonly BlockPos _position;

    internal SignTextDriver(EmbeddedServerHost host, BlockPos position)
    {
        _host = host;
        _position = position;
    }

    /// <summary>The sign's world position.</summary>
    public BlockPos Position => _position.Copy();

    /// <summary>The text and font size currently stored on the server.</summary>
    [TimeDomain(TimeDomain.None)]
    public SignTextSnapshot Read() => _host.RunOnGameThread(() => ReadCore(_host.Api.World.BlockAccessor));

    /// <summary>
    /// Sends the sign edit packet through the player's connection and returns the text stored by
    /// the server after the packet is handled. A player without sign access receives the existing
    /// server text.
    /// </summary>
    /// <param name="player">The connected player sending the edit.</param>
    /// <param name="text">The text to send to the server.</param>
    /// <param name="ct">Cancels before the sign edit packet is sent.</param>
    [TimeDomain(TimeDomain.Ticks | TimeDomain.Background)]
    public async Task<string> WriteAsync(ServerTestPlayer player, string text, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(text);
        ct.ThrowIfCancellationRequested();
        TextDriver textDriver = new(_host);
        _host.RunOnGameThread(() => textDriver.RequirePlayer(player));
        SignTextSnapshot before = Read();
        if (before.Text == text) return before.Text;

        Type packetType = SurvivalType("EditSignPacket");
        object packet = Activator.CreateInstance(packetType)
            ?? throw new InvalidOperationException("The Survival mod's sign edit packet could not be created.");
        GameMembers.RequireField(packetType, "Text").SetValue(packet, text);
        GameMembers.RequireField(packetType, "FontSize").SetValue(packet, before.FontSize);
        using MemoryStream stream = new();
        Serializer.NonGeneric.Serialize(stream, packet);
        byte[] payload = stream.ToArray();
        ct.ThrowIfCancellationRequested();
        player.Bot.SendBlockEntityPacket(_position, 1002, payload);

        // The sign handler does not acknowledge accepted edits. Observe its stored state across
        // server ticks; an access denial leaves the sign unchanged and returns its current text.
        for (int tick = 0; tick < 20; tick++)
        {
            if (_host.RunOnGameThread(() => ReadCore(_host.Api.World.BlockAccessor).Text == text)) return text;
            _host.Tick();
            await Task.Delay(1).ConfigureAwait(false);
        }

        return Read().Text;
    }

    private SignTextSnapshot ReadCore(IBlockAccessor blockAccessor)
    {
        BlockEntity sign = blockAccessor.GetBlockEntity(_position)
            ?? throw new InvalidOperationException($"There is no sign block entity at {_position}.");
        if (!IsSurvivalType(sign, "BlockEntitySign")) throw new InvalidOperationException($"The block entity at {_position} is not a sign.");
        TreeAttribute tree = new();
        sign.ToTreeAttributes(tree);
        string text = (string?)GameMembers.RequireField(SurvivalType("BlockEntitySign"), "text").GetValue(sign) ?? "";
        return new SignTextSnapshot(text, tree.GetFloat("fontSize", 20f));
    }

    private static bool IsSurvivalType(object instance, string name)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == $"Vintagestory.GameContent.{name}" && type.Assembly.GetName().Name == "VSSurvivalMod") return true;
        }

        return false;
    }

    private static Type SurvivalType(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(assembly => assembly.GetName().Name == "VSSurvivalMod")?
        .GetType($"Vintagestory.GameContent.{name}", throwOnError: false)
        ?? throw new InvalidOperationException($"The Survival mod type '{name}' is not loaded.");
}
