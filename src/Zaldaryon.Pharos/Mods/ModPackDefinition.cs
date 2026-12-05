using System.Text.Json;
using System.Text.Json.Serialization;

namespace Zaldaryon.Pharos.Mods;

/// <summary>A versioned list of local mods and exact Vintage Story ModDB releases.</summary>
internal sealed record ModPackDefinition
{
    /// <summary>The manifest schema version supported by this Pharos build.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Mods in load order. Paths are relative to this manifest.</summary>
    public IReadOnlyList<ModPackEntry> Mods { get; init; } = [];

    /// <summary>Reads and validates a pack manifest.</summary>
    internal static ModPackDefinition Load(string path, bool allowEmpty = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        if (new FileInfo(fullPath).Length > 1024 * 1024)
            throw new InvalidDataException($"Mod pack '{fullPath}' is larger than the 1 MB manifest limit.");
        byte[] bytes = File.ReadAllBytes(fullPath);
        ModPackDefinition definition = JsonSerializer.Deserialize<ModPackDefinition>(bytes, JsonOptions)
            ?? throw new InvalidDataException($"Mod pack '{fullPath}' is empty.");
        Validate(definition, fullPath, allowEmpty);
        return definition;
    }

    /// <summary>Validates manifest invariants without touching the filesystem.</summary>
    internal static void Validate(ModPackDefinition definition, string? sourceName = null, bool allowEmpty = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        string source = sourceName ?? "mod pack";
        if (definition.SchemaVersion != 1)
            throw new InvalidDataException($"{source}: unsupported schemaVersion {definition.SchemaVersion}; expected 1.");
        if (definition.Mods is null || (!allowEmpty && definition.Mods.Count == 0))
            throw new InvalidDataException($"{source}: mods must contain at least one entry.");
        if (definition.Mods.Count > 1024)
            throw new InvalidDataException($"{source}: mods cannot contain more than 1024 entries.");

        for (int index = 0; index < definition.Mods.Count; index++)
        {
            ModPackEntry? entry = definition.Mods[index];
            if (entry is null) throw new InvalidDataException($"{source}: mods[{index}] is null.");
            bool hasPath = !string.IsNullOrWhiteSpace(entry.Path);
            bool hasModDb = !string.IsNullOrWhiteSpace(entry.ModDbId) || !string.IsNullOrWhiteSpace(entry.Version);
            if (hasPath == hasModDb)
                throw new InvalidDataException($"{source}: mods[{index}] must specify either path or both modDbId and version.");
            if (hasPath)
            {
                if (entry.Path!.IndexOfAny(['\0', '\r', '\n']) >= 0)
                    throw new InvalidDataException($"{source}: mods[{index}].path contains an invalid character.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.ModDbId) || string.IsNullOrWhiteSpace(entry.Version))
                throw new InvalidDataException($"{source}: mods[{index}] must specify both modDbId and version.");
            if (entry.ModDbId.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')))
                throw new InvalidDataException($"{source}: mods[{index}].modDbId contains an invalid character.");
            if (entry.Version.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '+' or '-')))
                throw new InvalidDataException($"{source}: mods[{index}].version contains an invalid character.");
        }
    }

    internal static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
    };
}

/// <summary>One local path or one exact ModDB ID and version in a pack.</summary>
internal sealed record ModPackEntry
{
    /// <summary>A local mod folder, zip, or assembly, relative to the manifest unless rooted.</summary>
    public string? Path { get; init; }

    /// <summary>A Vintage Story ModDB mod ID, as accepted by its install-information API.</summary>
    public string? ModDbId { get; init; }

    /// <summary>An exact ModDB release version. Mod ranges are not accepted.</summary>
    public string? Version { get; init; }
}

/// <summary>A locally resolved mod in manifest order.</summary>
internal sealed record ResolvedModPackEntry(int Index, string Path, string? ModDbId, string? Version, string? Sha256);

/// <summary>The lock data for one ModDB artifact restored from a pack manifest.</summary>
internal sealed record ModPackLockEntry(int Index, string ModDbId, string Version, string FileName, string Sha256);

/// <summary>The lock file binding a manifest to exact cached ModDB artifacts.</summary>
internal sealed record ModPackLock
{
    /// <summary>The lock schema version.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>SHA-256 of the exact manifest bytes used for restore.</summary>
    public string ManifestSha256 { get; init; } = string.Empty;

    /// <summary>Restored remote files in manifest order.</summary>
    public IReadOnlyList<ModPackLockEntry> Mods { get; init; } = [];
}
