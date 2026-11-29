using System.Globalization;
using System.Reflection;

namespace Zaldaryon.Pharos.Bootstrap;

/// <summary>
/// Checks that the optional bridge mod loaded into the client understands the event contract
/// consumed by this Pharos assembly.
/// </summary>
internal static class BridgeProtocolGuard
{
    private const string BridgeAssemblyName = "Zaldaryon.Pharos.Bridge";
    private const string ProtocolMetadataKey = "Zaldaryon.Pharos.Bridge.ProtocolVersion";

    internal const int SupportedProtocolVersion = 1;

    internal static void ValidateAssemblyFile(string assemblyPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);

        Assembly bridgeAssembly = Assembly.LoadFrom(Path.GetFullPath(assemblyPath));
        ValidateAssembly(bridgeAssembly);
    }

    internal static void ValidateLoadedAssembly()
    {
        Assembly[] bridgeAssemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => string.Equals(assembly.GetName().Name, BridgeAssemblyName, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (bridgeAssemblies.Length != 1)
        {
            throw new InvalidOperationException(
                $"Pharos staged the bridge mod but expected one {BridgeAssemblyName} assembly to load; found {bridgeAssemblies.Length}.");
        }

        ValidateAssembly(bridgeAssemblies[0]);
    }

    private static void ValidateAssembly(Assembly bridgeAssembly)
    {
        string? protocolVersion = bridgeAssembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == ProtocolMetadataKey)
            ?.Value;
        ValidateProtocolVersion(protocolVersion);
    }

    internal static void ValidateProtocolVersion(string? protocolVersion)
    {
        if (!int.TryParse(protocolVersion, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedVersion)
            || parsedVersion != SupportedProtocolVersion)
        {
            string actual = string.IsNullOrWhiteSpace(protocolVersion) ? "missing" : $"'{protocolVersion}'";
            throw new InvalidOperationException(
                $"Pharos supports bridge protocol {SupportedProtocolVersion}, but the loaded bridge reports {actual}. " +
                "Update Zaldaryon.Pharos and Zaldaryon.Pharos.Bridge together.");
        }
    }
}
