namespace Vintagestory.GameContent;

/// <summary>A value-type instance method used to verify Harmony's Random replacement preserves valid IL.</summary>
public struct ValueTypeRandomCreationFixture
{
    public int Draw() => new Random().Next();
}
