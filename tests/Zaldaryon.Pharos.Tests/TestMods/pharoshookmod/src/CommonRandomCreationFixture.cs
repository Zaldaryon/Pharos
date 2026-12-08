namespace Vintagestory.GameContent;

/// <summary>A shared namespace fixture proving that instance context selects the side on a worker thread.</summary>
public sealed class CommonRandomCreationFixture
{
    public int Draw() => new Random().Next();
}

/// <summary>A shared static method proving side context flows into workers launched by a side-owned thread.</summary>
public static class StaticCommonRandomCreationFixture
{
    public static int Draw() => new Random().Next();
}
