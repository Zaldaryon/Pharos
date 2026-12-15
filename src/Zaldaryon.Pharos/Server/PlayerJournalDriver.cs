using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Server;

/// <summary>A chapter a player has recovered from a lore item.</summary>
/// <param name="ChapterId">The chapter's zero-based id in its lore asset.</param>
/// <param name="Text">The chapter text.</param>
public sealed record PlayerJournalChapter(int ChapterId, string Text);

/// <summary>An immutable snapshot of one entry in a player's journal.</summary>
/// <param name="EntryId">The entry's id in the journal.</param>
/// <param name="Code">The code of the lore asset.</param>
/// <param name="Title">The title shown in the journal.</param>
/// <param name="Editable">Whether the entry can be edited in game.</param>
/// <param name="Chapters">The chapters the player has discovered.</param>
public sealed record PlayerJournalEntry(
    int EntryId,
    string Code,
    string Title,
    bool Editable,
    IReadOnlyList<PlayerJournalChapter> Chapters);

/// <summary>The lore chapters discovered during one use of a lore item.</summary>
/// <param name="Code">The lore asset code.</param>
/// <param name="Chapters">The newly unlocked chapters.</param>
public sealed record LoreDiscoveryResult(string Code, IReadOnlyList<PlayerJournalChapter> Chapters);

/// <summary>The journal and discovered lore for one joined server test player.</summary>
public sealed class PlayerJournalDriver
{
    private readonly ServerTestPlayer _player;

    internal PlayerJournalDriver(ServerTestPlayer player) => _player = player;

    /// <summary>A copy of the player's current journal entries.</summary>
    public IReadOnlyList<PlayerJournalEntry> Entries => _player.RunBotOnGameThread(() => ReadEntries(RequirePlayer()));

    /// <summary>The codes of lore assets this player has discovered.</summary>
    public IReadOnlyList<string> DiscoveredLoreCodes => _player.RunBotOnGameThread(() =>
    {
        IServerPlayer player = RequirePlayer();
        IDictionary discoveriesByPlayer = GameMembers.RequireField(SurvivalType("ModJournal"), "loreDiscoveryiesByPlayerUid").GetValue(JournalSystem()) as IDictionary
            ?? throw new InvalidOperationException("The installed Survival mod has no lore discovery state map.");
        if (discoveriesByPlayer[player.PlayerUID] is not IDictionary discoveries) return [];
        return discoveries.Keys.Cast<string>().Order(StringComparer.Ordinal).ToArray();
    });

    /// <summary>Whether the player has discovered a lore chapter.</summary>
    /// <param name="loreCode">The code of the lore asset.</param>
    /// <param name="chapterId">The zero-based chapter id.</param>
    [TimeDomain(TimeDomain.None)]
    public bool DidDiscoverLore(string loreCode, int chapterId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loreCode);
        ArgumentOutOfRangeException.ThrowIfNegative(chapterId);
        return _player.RunBotOnGameThread(() => (bool)(GameMembers.Call(JournalSystem(), "DidDiscoverLore", RequirePlayer().PlayerUID, loreCode, chapterId) ?? false));
    }

    /// <summary>
    /// Uses a lore item in the player's active hotbar slot through its normal held-use hook, then
    /// returns the chapter or chapters the server added. Returns null when the item contained no
    /// undiscovered lore.
    /// </summary>
    /// <param name="itemSlot">The player's active hotbar slot containing an <c>ItemRandomLore</c>.</param>
    /// <param name="ct">Cancels before the lore item is used.</param>
    /// <exception cref="ArgumentNullException"><paramref name="itemSlot"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The player is disconnected, the slot is not active, or it does not hold a lore item.</exception>
    [TimeDomain(TimeDomain.Ticks)]
    public Task<LoreDiscoveryResult?> DiscoverAsync(ItemSlot itemSlot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(itemSlot);
        ct.ThrowIfCancellationRequested();

        IServerPlayer player = _player.RunBotOnGameThread(RequirePlayer);
        Dictionary<string, HashSet<int>> before = Entries.ToDictionary(
            entry => entry.Code,
            entry => entry.Chapters.Select(chapter => chapter.ChapterId).ToHashSet(),
            StringComparer.Ordinal);

        _player.RunBotOnGameThread(() =>
        {
            ct.ThrowIfCancellationRequested();
            if (!ReferenceEquals(player.InventoryManager.ActiveHotbarSlot, itemSlot))
            {
                throw new InvalidOperationException("Lore discovery uses the player's active hotbar slot. Select the item before calling DiscoverAsync.");
            }

            if (itemSlot.Itemstack?.Collectible is not { } loreItem || !IsSurvivalType(loreItem, "ItemRandomLore"))
            {
                throw new InvalidOperationException("The active hotbar slot does not contain a lore item.");
            }

            EnumHandHandling handling = EnumHandHandling.NotHandled;
            GameMembers.Call(loreItem, "OnHeldInteractStart", itemSlot, player.Entity, null, null, true, handling);
        });

        _player.RequireBotHost().Tick();

        PlayerJournalEntry? changed = Entries.FirstOrDefault(entry =>
            !before.TryGetValue(entry.Code, out HashSet<int>? previous)
            || entry.Chapters.Any(chapter => !previous.Contains(chapter.ChapterId)));
        if (changed is null) return Task.FromResult<LoreDiscoveryResult?>(null);

        HashSet<int> oldChapters = before.GetValueOrDefault(changed.Code) ?? [];
        PlayerJournalChapter[] newChapters = changed.Chapters
            .Where(chapter => !oldChapters.Contains(chapter.ChapterId))
            .ToArray();
        return Task.FromResult<LoreDiscoveryResult?>(new(changed.Code, newChapters));
    }

    private IServerPlayer RequirePlayer()
    {
        IServerPlayer player = _player.Player
            ?? throw new InvalidOperationException("A player journal requires a player joined to an embedded server.");
        if (!_player.IsConnected) throw new InvalidOperationException("The player journal is unavailable after the player disconnects.");
        return player;
    }

    private IReadOnlyList<PlayerJournalEntry> ReadEntries(IServerPlayer player)
    {
        IDictionary journals = GameMembers.RequireField(SurvivalType("ModJournal"), "journalsByPlayerUid").GetValue(JournalSystem()) as IDictionary
            ?? throw new InvalidOperationException("The installed Survival mod has no journal state map.");
        if (journals[player.PlayerUID] is not { } journal
            || GameMembers.RequireField(SurvivalType("Journal"), "Entries").GetValue(journal) is not IEnumerable entries) return [];

        List<PlayerJournalEntry> result = [];
        foreach (object? entry in entries)
        {
            if (entry is null || GameMembers.RequireField(SurvivalType("JournalEntry"), "Chapters").GetValue(entry) is not IEnumerable chapters) continue;
            List<PlayerJournalChapter> chapterCopies = [];
            foreach (object? chapter in chapters)
            {
                if (chapter is null) continue;
                chapterCopies.Add(new PlayerJournalChapter(
                    (int)(GameMembers.RequireField(SurvivalType("JournalChapter"), "ChapterId").GetValue(chapter) ?? -1),
                    (string?)GameMembers.RequireField(SurvivalType("JournalChapter"), "Text").GetValue(chapter) ?? ""));
            }

            result.Add(new PlayerJournalEntry(
                (int)(GameMembers.RequireField(SurvivalType("JournalEntry"), "EntryId").GetValue(entry) ?? -1),
                (string?)GameMembers.RequireField(SurvivalType("JournalEntry"), "LoreCode").GetValue(entry) ?? "",
                (string?)GameMembers.RequireField(SurvivalType("JournalEntry"), "Title").GetValue(entry) ?? "",
                (bool)(GameMembers.RequireField(SurvivalType("JournalEntry"), "Editable").GetValue(entry) ?? false),
                chapterCopies.ToArray()));
        }

        return result.ToArray();
    }

    private object JournalSystem() => _player.RequireBotHost().Api.ModLoader.GetModSystem("Vintagestory.GameContent.ModJournal")
        ?? throw new InvalidOperationException("The Survival mod's journal system is not loaded.");

    private static Type SurvivalType(string name) => AppDomain.CurrentDomain.GetAssemblies()
        .FirstOrDefault(assembly => assembly.GetName().Name == "VSSurvivalMod")?
        .GetType($"Vintagestory.GameContent.{name}", throwOnError: false)
        ?? throw new InvalidOperationException($"The Survival mod type '{name}' is not loaded.");

    private static bool IsSurvivalType(object instance, string name)
    {
        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName == $"Vintagestory.GameContent.{name}" && type.Assembly.GetName().Name == "VSSurvivalMod") return true;
        }

        return false;
    }
}
