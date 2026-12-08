namespace Vintagestory.Client;

/// <summary>A client-side vanilla-shaped method used to verify it receives the client seed when both sides are active.</summary>
public static class ClientRandomCreationFixture
{
    public static int Draw() => new Random().Next();
}
