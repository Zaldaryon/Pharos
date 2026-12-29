using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Graphics;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>A texture slot that the captured mesh's UVs reference on a native atlas page.</summary>
/// <param name="SubId">The atlas sub-id; null when the UV cannot be uniquely attributed.</param>
/// <param name="AssetCodes">The asset codes registered for that slot, including aliases.</param>
/// <param name="IsUnknown">Whether the slot is the game's unknown texture.</param>
public sealed record TessellationTexture(int? SubId, IReadOnlyList<string> AssetCodes, bool IsUnknown);

/// <summary>A contiguous contribution to one native chunk mesh pool, before GPU upload.</summary>
public sealed class TessellationPart
{
    internal TessellationPart(string blockCode, EnumChunkRenderPass renderPass, int lodPool, int atlasTextureId,
        VertexPosition[] vertices, UvSample[] uv, int[] indices, int[] colorMapData, IReadOnlyList<TessellationTexture> textures)
    {
        BlockCode = blockCode;
        RenderPass = renderPass;
        LodPool = lodPool;
        AtlasTextureId = atlasTextureId;
        Vertices = Array.AsReadOnly(vertices);
        Uv = Array.AsReadOnly(uv);
        Indices = Array.AsReadOnly(indices);
        ColorMapData = Array.AsReadOnly(colorMapData);
        Textures = textures;
    }

    /// <summary>Code of the block, fluid or decor that contributed this part.</summary>
    public string BlockCode { get; }
    /// <summary>The actual destination render pass.</summary>
    public EnumChunkRenderPass RenderPass { get; }
    /// <summary>Native LOD pool (0: nearby detail, 1: everywhere, 2: except far, 3: far only).</summary>
    public int LodPool { get; }
    /// <summary>GL texture name of the destination atlas page.</summary>
    public int AtlasTextureId { get; }
    /// <summary>Vertex positions in chunk-local coordinates, copied from the native pool.</summary>
    public IReadOnlyList<VertexPosition> Vertices { get; }
    /// <summary>Atlas UV coordinates, one per vertex.</summary>
    public IReadOnlyList<UvSample> Uv { get; }
    /// <summary>Triangle indices relative to the start of this contribution.</summary>
    public IReadOnlyList<int> Indices { get; }
    /// <summary>Packed native destination color maps, one integer per vertex. Decode with <see cref="Vintagestory.API.Client.ColorMapData"/> (climate and season IDs, temperature and rainfall).</summary>
    public IReadOnlyList<int> ColorMapData { get; }
    /// <summary>Texture slots resolved from the UVs of this contribution.</summary>
    public IReadOnlyList<TessellationTexture> Textures { get; }
}

/// <summary>An observed block entity or behavior tessellation callback.</summary>
/// <param name="DeclaringType">The type declaring the executed implementation.</param>
/// <param name="InstanceType">The concrete type of the instance.</param>
/// <param name="ThreadId">The managed thread that invoked the callback.</param>
/// <param name="OffThread">Whether the callback ran outside the client thread.</param>
/// <param name="Handled">The callback's return value (null if it threw).</param>
/// <param name="Exception">Exception type and message if the callback threw.</param>
public sealed record TessellationCall(string DeclaringType, string InstanceType, int ThreadId, bool OffThread, bool? Handled, string? Exception);

/// <summary>Callbacks observed during the native tessellation of a captured block position.</summary>
public sealed class TessellationProbe
{
    internal TessellationProbe(IReadOnlyList<TessellationCall> calls) => Calls = calls;

    /// <summary>Callbacks, in completion order, including handled results and exceptions.</summary>
    public IReadOnlyList<TessellationCall> Calls { get; }
}

/// <summary>Immutable native tessellation output for one watched block position.</summary>
public sealed class BlockTessellationSnapshot
{
    private readonly BlockPos _position;
    internal BlockTessellationSnapshot(BlockPos position, long version, IReadOnlyList<TessellationPart> parts,
        IReadOnlyList<TessellationCall> calls)
    {
        _position = position.Copy();
        Version = version;
        Parts = parts;
        Probe = new(calls);
    }

    /// <summary>Position in the captured dimension; returned as a copy.</summary>
    public BlockPos Position => _position.Copy();
    /// <summary>Monotonic capture version, scoped to this client inspector.</summary>
    public long Version { get; }
    /// <summary>All captured contributions, or the contributions selected by distance.</summary>
    public IReadOnlyList<TessellationPart> Parts { get; }
    /// <summary>Actual callbacks, including errors swallowed by the engine.</summary>
    public IReadOnlyList<TessellationCall> Calls => Probe.Calls;
    /// <summary>Probe of the callbacks that ran while producing this mesh.</summary>
    public TessellationProbe Probe { get; }
    /// <summary>Native LOD pools used by the included contributions.</summary>
    public IReadOnlyList<int> LodPools => Parts.Select(part => part.LodPool).Distinct().Order().ToArray();
    /// <summary>Total vertex count across the included pools.</summary>
    public int VertexCount => Parts.Sum(part => part.Vertices.Count);
    /// <summary>Total index count across the included pools.</summary>
    public int IndexCount => Parts.Sum(part => part.Indices.Count);
    /// <summary>Render passes used by the included pools.</summary>
    public IReadOnlyList<EnumChunkRenderPass> RenderPasses => Parts.Select(part => part.RenderPass).Distinct().ToArray();
    /// <summary>Render pass when all parts use the same pass; null for empty or mixed meshes.</summary>
    public EnumChunkRenderPass? RenderPass => RenderPasses is [var pass] ? pass : null;
    /// <summary>Asset codes attributable to the included mesh UVs.</summary>
    public IReadOnlyList<string> Textures => Parts.SelectMany(part => part.Textures).SelectMany(slot => slot.AssetCodes)
        .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
}
