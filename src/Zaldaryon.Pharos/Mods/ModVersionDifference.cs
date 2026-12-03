namespace Zaldaryon.Pharos.Mods;

/// <summary>A version difference for the same mod ID loaded on an embedded server and its client.</summary>
internal sealed record ModVersionDifference(
    string ModId,
    string ServerVersion,
    string ClientVersion,
    string ServerNetworkVersion,
    string ClientNetworkVersion);
