namespace PharosHookMod;

/// <summary>A mod method the random diagnostics test must report as unseeded.</summary>
public static class UnseededRandomFixture
{
    public static int Draw() => new Random().Next();
}

/// <summary>A mod object whose random field is seeded on its first draw after the scenario seed activates.</summary>
public sealed class UnseededRandomFieldFixture
{
    internal Random _random = null!;

    public int Draw() => _random.Next();

    public static int DrawFrom(UnseededRandomFieldFixture target) => target._random.Next();
}

/// <summary>A mod object that draws from its random field inside the constructor that assigns it.</summary>
public sealed class UnseededRandomConstructorDrawFixture
{
    private Random _random;

    public UnseededRandomConstructorDrawFixture()
    {
        _random = new Random();
        FirstDraw = _random.Next();
    }

    public int FirstDraw { get; }
}

/// <summary>A constructor-local Random used to verify constructor rewriting does not pass uninitialized this.</summary>
public sealed class LocalRandomConstructorFixture
{
    public LocalRandomConstructorFixture() => FirstDraw = new Random().Next();

    public int FirstDraw { get; }
}
