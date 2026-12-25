using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Tests.Server;

public sealed class GameMembersTests
{
    [Fact]
    public void Call_WithNullAndSpecificOverload_PrefersTheMoreSpecificSignature()
    {
        OverloadedTarget target = new();

        object? result = GameMembers.Call(target, "Accept", new object?[] { null });

        Assert.Equal("string", result);
    }

    [Fact]
    public void Call_WithNullAndUnrelatedOverloads_ReportsAnActionableContractFailure()
    {
        UnrelatedOverloads target = new();

        GameContractException exception = Assert.Throws<GameContractException>(() => GameMembers.Call(target, "Accept", new object?[] { null }));

        Assert.Equal(typeof(UnrelatedOverloads).FullName, exception.TargetType);
        Assert.Equal("Accept", exception.MemberName);
        Assert.Contains("Vintage Story", exception.Message, StringComparison.Ordinal);
        Assert.Equal(2, exception.Candidates.Count);
    }

    [Fact]
    public void Call_WithExactArgument_PrefersExactSignatureOverObject()
    {
        OverloadedTarget target = new();

        object? result = GameMembers.Call(target, "Accept", 3);

        Assert.Equal("integer", result);
    }

    [Fact]
    public void Call_WithByRefArgument_MatchesElementTypeAndCopiesBackChanges()
    {
        ByRefTarget target = new();
        object?[] arguments = [Handling.PassThrough];

        GameMembers.Call(target, "SetHandling", arguments);

        Assert.Equal(Handling.PreventDefault, Assert.IsType<Handling>(arguments[0]));
    }

    [Fact]
    public void Call_WhenMemberIsMissing_NamesTheDriverAndMember()
    {
        OverloadedTarget target = new();

        GameContractException exception = Assert.Throws<GameContractException>(() => GameMembers.Call(target, "Missing"));

        Assert.Equal("Missing", exception.MemberName);
        Assert.Contains(nameof(Call_WhenMemberIsMissing_NamesTheDriverAndMember), exception.Driver, StringComparison.Ordinal);
        Assert.Contains("was not found", exception.Message, StringComparison.Ordinal);
        GameContractSurfaceAvailability surface = Assert.Single(GameContractAvailability.CoverageMatrix, entry => entry.Driver == exception.Driver);
        Assert.False(surface.Available);
        Assert.Equal(exception.GameVersion, surface.GameVersion);
        Assert.Contains(exception.Message, surface.Failures);
        Assert.Equal(GameContractAvailabilityStatus.Unavailable, GameContractAvailability.GetStatus(exception.Driver, exception.GameVersion));
    }

    [Fact]
    public void RequireField_WhenMemberIsMissing_ReportsAndDisablesItsDriverSurface()
    {
        GameContractException exception = Assert.Throws<GameContractException>(
            () => GameMembers.RequireField(typeof(AvailabilityTarget), "Missing"));

        Assert.Equal("Missing", exception.MemberName);
        Assert.Contains(nameof(RequireField_WhenMemberIsMissing_ReportsAndDisablesItsDriverSurface), exception.Driver, StringComparison.Ordinal);
        Assert.Equal(GameContractAvailabilityStatus.Unavailable, GameContractAvailability.GetStatus(exception.Driver, exception.GameVersion));
    }

    [Fact]
    public void Get_WhenNameMatchesHiddenProperties_ReportsAmbiguousContract()
    {
        GameContractException exception = Assert.Throws<GameContractException>(() => GameMembers.Get(new HiddenPropertyTarget(), "Value"));

        Assert.Equal("Value", exception.MemberName);
        Assert.Equal(2, exception.Candidates.Count);
    }

    [Fact]
    public void MissingMemberInsideLambda_RecordsTheEnclosingDriverSurface()
    {
        GameContractException exception = Assert.Throws<GameContractException>(InvokeMissingFromLambda);

        Assert.EndsWith(".InvokeMissingFromLambda", exception.Driver, StringComparison.Ordinal);
        Assert.Equal(GameContractAvailabilityStatus.Unavailable, GameContractAvailability.GetStatus(exception.Driver, exception.GameVersion));
        Assert.Contains(GameContractAvailability.CoverageMatrix, surface => surface.Driver == exception.Driver && surface.Available == false);
    }

    [Fact]
    public void Availability_IsIsolatedByDriverAndGameVersion()
    {
        Assert.Equal(0, new AvailabilityTarget().Value);

        string driver = $"AvailabilityFixture.{Guid.NewGuid():N}";
        string versionA = $"fixture-a-{Guid.NewGuid():N}";
        string versionB = $"fixture-b-{Guid.NewGuid():N}";
        GameContract contract = new(
            typeof(AvailabilityTarget).Assembly.GetName().Name!,
            typeof(AvailabilityTarget).FullName!,
            GameContractMemberKind.Field,
            nameof(AvailabilityTarget.Value),
            driver,
            ["public instance System.Int32 Value"]);
        GameContractInspection successfulInspection = new(
            [GameContractInspector.ValidateContract(contract, typeof(AvailabilityTarget))],
            [],
            TimeSpan.Zero);

        GameContractAvailability.RecordInspection(successfulInspection, versionA);
        Assert.Equal(GameContractAvailabilityStatus.Available, GameContractAvailability.GetStatus(driver, versionA));
        Assert.Equal(GameContractAvailabilityStatus.Unknown, GameContractAvailability.GetStatus(driver, versionB));

        GameContractAvailability.MarkUnavailable(driver, versionA, "fixture failure");
        Assert.Equal(GameContractAvailabilityStatus.Unavailable, GameContractAvailability.GetStatus(driver, versionA));
        Assert.Equal(GameContractAvailabilityStatus.Unknown, GameContractAvailability.GetStatus(driver, versionB));

        GameContractAvailability.RecordInspection(successfulInspection, versionB);
        Assert.Equal(GameContractAvailabilityStatus.Unavailable, GameContractAvailability.GetStatus(driver, versionA));
        Assert.Equal(GameContractAvailabilityStatus.Available, GameContractAvailability.GetStatus(driver, versionB));
    }

    [Fact]
    public void CoverageMatrix_CanBeReadWhileDriversAreRecorded()
    {
        string version = $"concurrent-{Guid.NewGuid():N}";

        Parallel.For(0, 128, index =>
        {
            string driver = $"ConcurrentFixture.{index}";
            GameContractAvailability.MarkUnavailable(driver, version, "fixture failure");

            GameContractSurfaceAvailability entry = Assert.Single(
                GameContractAvailability.CoverageMatrix,
                surface => surface.Driver == driver && surface.GameVersion == version);
            Assert.Equal(GameContractAvailabilityStatus.Unavailable, entry.Status);
            Assert.Contains("fixture failure", entry.Failures);
        });
    }

    [Fact]
    public void Set_WhenNameMatchesHiddenProperties_ReportsAmbiguousContract()
    {
        GameContractException exception = Assert.Throws<GameContractException>(() => GameMembers.Set(new HiddenPropertyTarget(), "Value", "next"));

        Assert.Equal("Value", exception.MemberName);
        Assert.Equal(2, exception.Candidates.Count);
    }

    private sealed class OverloadedTarget
    {
        public string Accept(string? value) => "string";
        public string Accept(object? value) => "object";
        public string Accept(int value) => "integer";
    }

    private sealed class UnrelatedOverloads
    {
        public string Accept(Uri? value) => "uri";
        public string Accept(Stream? value) => "stream";
    }

    private sealed class ByRefTarget
    {
        public void SetHandling(ref Handling handling) => handling = Handling.PreventDefault;
    }

    private enum Handling
    {
        PassThrough,
        PreventDefault,
    }

    private class BasePropertyTarget
    {
        public int Value { get; set; }
    }

    private sealed class HiddenPropertyTarget : BasePropertyTarget
    {
        public new string Value { get; set; } = "value";
    }

    private static void InvokeMissingFromLambda()
    {
        Action action = () => GameMembers.Get(new OverloadedTarget(), "LambdaMissing");
        action();
    }

    private sealed class AvailabilityTarget
    {
        public int Value = 0;
    }
}
