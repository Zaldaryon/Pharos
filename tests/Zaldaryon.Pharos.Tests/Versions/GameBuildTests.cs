using Xunit;
using Zaldaryon.Pharos.XUnit;
using Zaldaryon.Pharos.Platform;

namespace Zaldaryon.Pharos.Tests.Versions;

public sealed class GameBuildTests
{
    [Theory]
    [InlineData("vanilla", true)]
    [InlineData("optimum", true)]
    [InlineData("custom", false)]
    public void KnownFlagsAcceptEitherBuild(string build, bool runs)
    {
        var method = typeof(Known).GetMethod(nameof(Known.Test))!;
        Assert.Equal(runs, GameBuildGate.SkipReasonFor(typeof(Known), method, build) == null);
    }

    [Theory]
    [InlineData("custom", true)]
    [InlineData("vanilla", false)]
    [InlineData("optimum", false)]
    public void CustomBuildAndClassRequirementsIntersect(string build, bool runs)
    {
        var method = typeof(Custom).GetMethod(nameof(Custom.Test))!;
        Assert.Equal(runs, GameBuildGate.SkipReasonFor(typeof(Custom), method, build) == null);
    }

    [Fact]
    public void ConflictingRequirementsFailRatherThanSilentlySkip()
    {
        var method = typeof(Conflict).GetMethod(nameof(Conflict.Test))!;
        Assert.Throws<OptimumGateConflictException>(() => GameBuildGate.SkipReasonFor(typeof(Conflict), method, "vanilla"));
    }

    [Fact]
    public void RegistryContainsDeclaredMembersAndTheirDrivers()
    {
        Assert.NotEmpty(ReflectedMembers.All);
        Assert.All(ReflectedMembers.All, member => Assert.NotEmpty(member.Drivers));
    }

    private sealed class Known
    {
        [RequireBuild(GameBuild.Vanilla | GameBuild.Optimum)]
        public void Test() { }
    }

    [RequireBuild(GameBuild.Vanilla, "custom")]
    private sealed class Custom
    {
        [RequireBuild("custom", Reason = "needs a custom engine")]
        public void Test() { }
    }

    [RequireBuild(GameBuild.Vanilla)]
    private sealed class Conflict
    {
        [RequireBuild(GameBuild.Optimum)]
        public void Test() { }
    }
}
