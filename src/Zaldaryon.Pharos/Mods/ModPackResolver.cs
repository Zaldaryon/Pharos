using System.Security.Cryptography;
using System.Text.Json;

namespace Zaldaryon.Pharos.Mods;

/// <summary>Loads packs without network access and verifies locked ModDB files in the local cache.</summary>
internal static class ModPackResolver
{
    /// <summary>Maximum downloaded or cached ModDB artifact size.</summary>
    internal const long MaximumArtifactBytes = 512L * 1024 * 1024;

    /// <summary>Environment variable selecting the shared Pharos cache root.</summary>
    internal const string CacheEnvironmentVariable = "PHAROS_CACHE";

    /// <summary>The sidecar lock-file suffix.</summary>
    internal const string LockFileSuffix = ".lock.json";

    /// <summary>Resolves a manifest to local mod paths. This method never accesses the network.</summary>
    internal static IReadOnlyList<ResolvedModPackEntry> Resolve(string manifestPath, string? cacheRoot = null, bool allowEmpty = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        string fullManifestPath = Path.GetFullPath(manifestPath);
        ModPackDefinition definition = ModPackDefinition.Load(fullManifestPath, allowEmpty);
        byte[] manifestBytes = File.ReadAllBytes(fullManifestPath);
        string manifestHash = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
        ModPackLock? packLock = LoadLock(fullManifestPath);
        ModPackEntry[] remoteEntries = definition.Mods.Where(entry => entry.Path is null).ToArray();

        if (remoteEntries.Length > 0)
        {
            if (packLock == null)
                throw new InvalidDataException($"Mod pack '{fullManifestPath}' has ModDB entries but no lock file. Run 'pharos pack restore --pack {fullManifestPath}'.");
            if (!string.Equals(packLock.ManifestSha256, manifestHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Mod pack lock '{fullManifestPath + LockFileSuffix}' does not match the manifest; run 'pharos pack restore'.");
            if (packLock.SchemaVersion != 1)
                throw new InvalidDataException($"Mod pack lock '{fullManifestPath + LockFileSuffix}' has unsupported schemaVersion {packLock.SchemaVersion}.");
        }

        string cache = Path.GetFullPath(cacheRoot ?? GetCacheRoot());
        Dictionary<int, ModPackLockEntry> locked = (packLock?.Mods ?? [])
            .ToDictionary(entry => entry.Index);
        List<ResolvedModPackEntry> resolved = new(definition.Mods.Count);
        for (int index = 0; index < definition.Mods.Count; index++)
        {
            ModPackEntry entry = definition.Mods[index];
            if (entry.Path is { } rawPath)
            {
                string path = Path.GetFullPath(Path.IsPathRooted(rawPath)
                    ? rawPath
                    : Path.Combine(Path.GetDirectoryName(fullManifestPath)!, rawPath));
                if (!File.Exists(path) && !Directory.Exists(path))
                    throw new FileNotFoundException($"Mod pack '{fullManifestPath}' lists missing mod path '{rawPath}'.", path);
                resolved.Add(new ResolvedModPackEntry(index, path, null, null, null));
                continue;
            }

            if (!locked.TryGetValue(index, out ModPackLockEntry? item)
                || !string.Equals(item.ModDbId, entry.ModDbId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(item.Version, entry.Version, StringComparison.Ordinal))
                throw new InvalidDataException($"Mod pack lock '{fullManifestPath + LockFileSuffix}' is missing mods[{index}] ({entry.ModDbId}@{entry.Version}); run 'pharos pack restore'.");

            ValidateFileName(item.FileName, fullManifestPath, index);
            ValidateHash(item.Sha256, fullManifestPath, index);
            string artifact = Path.Combine(cache, "pharos", "mods", item.Sha256.ToLowerInvariant(), item.FileName);
            if (!File.Exists(artifact))
                throw new FileNotFoundException($"ModDB artifact {item.ModDbId}@{item.Version} is not cached at '{artifact}'. Run 'pharos pack restore'.", artifact);
            if (new FileInfo(artifact).Length > MaximumArtifactBytes)
                throw new InvalidDataException($"Cached ModDB artifact '{artifact}' exceeds the {MaximumArtifactBytes / (1024 * 1024)} MB limit.");
            using FileStream artifactStream = File.OpenRead(artifact);
            string actualHash = Convert.ToHexStringLower(SHA256.HashData(artifactStream));
            if (!string.Equals(actualHash, item.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Cached ModDB artifact '{artifact}' failed its SHA-256 check.");
            resolved.Add(new ResolvedModPackEntry(index, artifact, item.ModDbId, item.Version, actualHash));
        }

        if (packLock != null && locked.Count != remoteEntries.Length)
            throw new InvalidDataException($"Mod pack lock '{fullManifestPath + LockFileSuffix}' contains entries that do not match the manifest; run 'pharos pack restore'.");
        return resolved.AsReadOnly();
    }

    /// <summary>Gets the shared cache root, or a stable per-user default when none is configured.</summary>
    internal static string GetCacheRoot()
    {
        string? configured = Environment.GetEnvironmentVariable(CacheEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured)) return Path.GetFullPath(configured);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local)) local = Path.GetTempPath();
        return Path.Combine(local, "Pharos");
    }

    internal static ModPackLock? LoadLock(string manifestPath)
    {
        string path = manifestPath + LockFileSuffix;
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 4 * 1024 * 1024)
            throw new InvalidDataException($"Mod pack lock '{path}' is larger than the 4 MB limit.");
        byte[] bytes = File.ReadAllBytes(path);
        ModPackLock packLock = JsonSerializer.Deserialize<ModPackLock>(bytes, ModPackDefinition.JsonOptions)
            ?? throw new InvalidDataException($"Mod pack lock '{path}' is empty.");
        if (packLock.Mods is null || packLock.Mods.Any(entry => entry is null) || packLock.Mods.Select(entry => entry.Index).Distinct().Count() != packLock.Mods.Count)
            throw new InvalidDataException($"Mod pack lock '{path}' has missing or duplicate entries.");
        return packLock;
    }

    internal static string LockJson(ModPackLock packLock) =>
        JsonSerializer.Serialize(packLock, new JsonSerializerOptions(ModPackDefinition.JsonOptions) { WriteIndented = true }) + Environment.NewLine;

    internal static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void ValidateFileName(string fileName, string manifestPath, int index)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName)
            || fileName.Contains('/') || fileName.Contains('\\')
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || fileName is "." or "..")
            throw new InvalidDataException($"Mod pack lock '{manifestPath + LockFileSuffix}' has an invalid file name for mods[{index}].");
    }

    private static void ValidateHash(string hash, string manifestPath, int index)
    {
        if (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidDataException($"Mod pack lock '{manifestPath + LockFileSuffix}' has an invalid SHA-256 for mods[{index}].");
    }
}
