namespace Zaldaryon.Pharos.Server;

/// <summary>A deterministic action pattern for each player in a load scenario's crowd.</summary>
public sealed class BotBehaviour
{
    internal LoadBotAction Action { get; }
    internal LoadArea Area { get; }
    internal int Seed { get; }
    internal string? Value { get; }

    private BotBehaviour(LoadBotAction action, LoadArea area, int seed, string? value = null)
    {
        Action = action;
        Area = area;
        Seed = seed;
        Value = value;
    }

    /// <summary>Moves each bot between seeded destinations inside <paramref name="area"/>.</summary>
    public static BotBehaviour Wander(LoadArea area, int seed = 0) => Create(LoadBotAction.Wander, area, seed);

    /// <summary>Moves toward and breaks solid blocks inside <paramref name="area"/>.</summary>
    public static BotBehaviour Miners(LoadArea area, int seed = 0) => Create(LoadBotAction.Mine, area, seed);

    /// <summary>Places <paramref name="blockCode"/> at seeded positions inside <paramref name="area"/>.</summary>
    public static BotBehaviour Builders(LoadArea area, string blockCode = "game:rock-granite", int seed = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockCode);
        return new BotBehaviour(LoadBotAction.Build, CopyArea(area), seed, blockCode);
    }

    /// <summary>Sends <paramref name="message"/> at seeded intervals while the bots wander inside <paramref name="area"/>.</summary>
    public static BotBehaviour Chat(LoadArea area, string message, int seed = 0)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new BotBehaviour(LoadBotAction.Chat, CopyArea(area), seed, message);
    }

    /// <summary>Opens nearby containers at seeded intervals while the bots wander inside <paramref name="area"/>.</summary>
    public static BotBehaviour OpenContainers(LoadArea area, int seed = 0) => Create(LoadBotAction.OpenContainer, area, seed);

    /// <summary>Attacks nearby non-player entities at seeded intervals while the bots wander inside <paramref name="area"/>.</summary>
    public static BotBehaviour AttackMobs(LoadArea area, int seed = 0) => Create(LoadBotAction.AttackEntity, area, seed);

    private static BotBehaviour Create(LoadBotAction action, LoadArea area, int seed) =>
        new(action, CopyArea(area), seed);

    private static LoadArea CopyArea(LoadArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return new LoadArea(area.Min, area.Max);
    }
}

internal enum LoadBotAction
{
    Wander,
    Mine,
    Build,
    Chat,
    OpenContainer,
    AttackEntity,
}
