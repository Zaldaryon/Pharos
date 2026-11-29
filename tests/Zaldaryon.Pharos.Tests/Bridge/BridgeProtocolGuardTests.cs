using System.Reflection;
using Zaldaryon.Pharos.Bootstrap;
using Zaldaryon.Pharos.Bridge;
using Xunit;

namespace Zaldaryon.Pharos.Tests.Bridge;

public sealed class BridgeProtocolGuardTests
{
    [Fact]
    public void BridgeAssemblyMetadata_MatchesTheSupportedProtocolVersion()
    {
        string? version = typeof(BridgeChannel).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "Zaldaryon.Pharos.Bridge.ProtocolVersion")
            ?.Value;

        BridgeProtocolGuard.ValidateProtocolVersion(version);
    }

    [Fact]
    public void ValidateProtocolVersion_AcceptsTheSupportedVersion()
    {
        BridgeProtocolGuard.ValidateProtocolVersion(BridgeProtocolGuard.SupportedProtocolVersion.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-version")]
    [InlineData("0")]
    [InlineData("2")]
    public void ValidateProtocolVersion_RejectsMissingOrUnsupportedVersions(string? version)
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => BridgeProtocolGuard.ValidateProtocolVersion(version));

        Assert.Contains("bridge protocol", exception.Message.ToLowerInvariant());
    }
}
