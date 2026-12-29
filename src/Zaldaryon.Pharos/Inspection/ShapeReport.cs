using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>A face of an engine-resolved shape element and its atlas lookup.</summary>
/// <param name="Element">The element path in the resolved shape.</param>
/// <param name="Face">The face direction.</param>
/// <param name="TextureCode">The shape's logical texture key.</param>
/// <param name="Texture">The native atlas lookup result.</param>
public sealed record ShapeFaceReport(string Element, string Face, string TextureCode, TessellationTexture Texture);

/// <summary>A block or item shape, alternate, overlay, inventory model or LOD model.</summary>
/// <param name="Collectible">The registered block or item code.</param>
/// <param name="Kind">Block or item.</param>
/// <param name="Role">The shape's role (world, inventory, alternate, overlay or LOD).</param>
/// <param name="Shape">The resolved asset code, or null for a voxelized texture.</param>
/// <param name="Elements">The element paths in the resolved shape.</param>
/// <param name="Faces">The enabled faces and their native texture resolution.</param>
/// <param name="Textures">Native texture lookups performed during tessellation.</param>
/// <param name="VertexCount">The actual tessellated vertex count.</param>
/// <param name="IndexCount">The actual tessellated index count.</param>
/// <param name="MissingShape">Whether the native shape loader could not resolve the requested model.</param>
/// <param name="Error">Native tessellation or texture resolution failure, if any.</param>
public sealed record ShapeModelReport(string Collectible, string Kind, string Role, string? Shape,
    IReadOnlyList<string> Elements, IReadOnlyList<ShapeFaceReport> Faces, IReadOnlyList<TessellationTexture> Textures,
    int VertexCount, int IndexCount, bool MissingShape, string? Error);

/// <summary>Runtime shape resolution results for every registered block and item in a domain.</summary>
public sealed class ShapeReport
{
    internal ShapeReport(string domain, ShapeModelReport[] models, string[] diagnostics)
    {
        Domain = domain;
        Models = Array.AsReadOnly(models);
        Diagnostics = Array.AsReadOnly(diagnostics);
    }

    /// <summary>The requested registry domain.</summary>
    public string Domain { get; }
    /// <summary>All inspected base, alternate, overlay, LOD and inventory models.</summary>
    public IReadOnlyList<ShapeModelReport> Models { get; }
    /// <summary>Shape and texture diagnostics from the native game logger for this domain.</summary>
    public IReadOnlyList<string> Diagnostics { get; }
    /// <summary>Models that used an unknown or unresolved texture.</summary>
    public IReadOnlyList<ShapeModelReport> MissingTextures => Models.Where(model =>
        model.Textures.Any(texture => texture.IsUnknown) || model.Faces.Any(face => face.Texture.IsUnknown)).ToArray();
    /// <summary>Native missing-texture messages, including a missing PNG baked into a nonzero fallback slot.</summary>
    public IReadOnlyList<string> MissingTextureDiagnostics => Diagnostics.Where(message =>
        message.Contains("Texture asset", StringComparison.OrdinalIgnoreCase) && message.Contains("not found", StringComparison.OrdinalIgnoreCase)
        || message.Contains("Missing mapping for texture code", StringComparison.OrdinalIgnoreCase)
        || message.Contains("has no texture definition", StringComparison.OrdinalIgnoreCase)).ToArray();
    /// <summary>Models with a missing shape or an error during native tessellation.</summary>
    public IReadOnlyList<ShapeModelReport> MissingShapes => Models.Where(model => model.MissingShape || model.Error != null).ToArray();
}

public sealed partial class TessellationInspector
{
    /// <summary>
    /// Sweeps the client's registered block and item models in a domain using the native
    /// loaded shape cache, texture sources, and shape tessellator. No offline JSON approximation.
    /// </summary>
    public Task<ShapeReport> ShapeReportAsync(string domain, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        if (domain.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.')))
            throw new ArgumentException("Use one registered asset domain.", nameof(domain));
        ct.ThrowIfCancellationRequested();
        domain = domain.ToLowerInvariant();
        return Task.FromResult(_client.RunOnClientThread(() =>
        {
            ClientMain game = ClientGame.Require(_client);
            if (!_client.IsJoined || !game.DoneBlockAndItemShapeLoading)
                throw new InvalidOperationException("Join a world before inspecting the loaded block and item models.");
            return new ShapeSweep(game, domain, ct).Run(_client);
        }));
    }
}

internal sealed class ShapeSweep(ClientMain game, string domain, CancellationToken ct)
{
    private readonly ShapeTesselatorManager _manager = game.TesselatorManager;
    // Isolated metadata instance: do not modify the worker's shared tread-local tessellator.
    private readonly ShapeTesselator _tesselator = new(game, game.TesselatorManager.shapes,
        game.TesselatorManager.objs, game.TesselatorManager.gltfs);
    private readonly TessellationAtlas _blocks = new(game.BlockAtlasManager);
    private readonly TessellationAtlas _items = new(game.ItemAtlasManager);
    private readonly List<ShapeModelReport> _models = [];

    internal ShapeReport Run(HeadlessClient client)
    {
        foreach (Block block in game.api.World.Blocks.Where(block => block?.Code?.Domain == domain))
        {
            ct.ThrowIfCancellationRequested();
            if (block.DrawType == EnumDrawType.Empty && block.Shape == null)
                _models.Add(new(block.Code.ToString(), "block", "world", null, [], [], [], 0, 0, false, null));
            else
                Sweep(block, block.Shape, "world", false);
            if (block.ShapeInventory != null || block.DrawType != EnumDrawType.Empty)
                Sweep(block, block.ShapeInventory ?? block.Shape, "inventory", true);
            if (block.Lod0Shape != null) Sweep(block, block.Lod0Shape, "lod0", false);
            if (block.Lod2Shape != null) Sweep(block, block.Lod2Shape, "lod2", false);
        }
        foreach (Item item in game.api.World.Items.Where(item => item?.Code?.Domain == domain))
        {
            ct.ThrowIfCancellationRequested();
            Sweep(item, item.Shape, "inventory", true);
        }
        if (_models.Count == 0 && !game.api.World.Blocks.Any(block => block?.Code?.Domain == domain))
            throw new ArgumentException($"No registered block or item domain '{domain}'.", nameof(domain));

        // Missing PNGs may be in another domain; the native atlas can allocate a normal
        // slot populated with fallback pixels. Match the logged source to the resolved assets.
        var usedAssets = _models.SelectMany(model => model.Textures.Concat(model.Faces.Select(face => face.Texture)))
            .SelectMany(texture => texture.AssetCodes).ToHashSet(StringComparer.Ordinal);
        string[] diagnostics = client.Logs.Entries
            .Where(entry => entry.IsWarningOrWorse && (entry.Message.Contains(domain + ":", StringComparison.OrdinalIgnoreCase)
                    || RefersToMissingTexture(entry.Message, usedAssets))
                && (entry.Message.Contains("shape", StringComparison.OrdinalIgnoreCase)
                    || entry.Message.Contains("texture", StringComparison.OrdinalIgnoreCase)
                    || entry.Message.Contains("tesselat", StringComparison.OrdinalIgnoreCase)))
            .Select(entry => entry.Message).Distinct(StringComparer.Ordinal).ToArray();
        return new(domain, _models.ToArray(), diagnostics);
    }

    internal static bool RefersToMissingTexture(string message, HashSet<string> usedAssets)
    {
        const string marker = "Texture asset '";
        int start = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return false;
        start += marker.Length;
        int end = message.IndexOf('\'', start);
        if (end < 0) return false;
        string logged = message[start..end];
        foreach (string asset in usedAssets)
        {
            var composite = new AssetLocation(asset);
            foreach (string layer in asset.Split("++", StringSplitOptions.None))
            {
                string name = layer[(layer.IndexOf('~') + 1)..];
                var location = AssetLocation.Create(name, composite.Domain);
                var path = TextureAtlasManager.ToTextureAssetLocation(new AssetLocationAndSource(location));
                if (path.ToString().Equals(logged, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        return false;
    }

    private void Sweep(CollectibleObject collectible, CompositeShape? shape, string role, bool inventory)
    {
        ReadWithOverlays(collectible, shape, role, inventory, -1);
        CompositeShape[] baked = shape?.BakedAlternates ?? [];
        int textureVariants = collectible is Block block && !inventory
            ? Math.Max(_tesselator.AltTexturesCount(block), _tesselator.TileTexturesCount(block)) : 0;
        int count = Math.Max(baked.Length, textureVariants);
        for (int index = 0; index < count; index++)
        {
            CompositeShape? variant = baked.Length == 0 ? shape : baked[index % baked.Length];
            if (textureVariants == 0 && ReferenceEquals(variant, shape)) continue;
            ReadWithOverlays(collectible, variant, $"{role}/alternate:{index}", inventory, index);
        }
    }

    private void ReadWithOverlays(CollectibleObject collectible, CompositeShape? shape, string role, bool inventory, int variant)
    {
        Read(collectible, shape, role, inventory, variant);
        if (shape?.Overlays != null)
            for (int index = 0; index < shape.Overlays.Length; index++)
                Read(collectible, shape.Overlays[index], $"{role}/overlay:{index}", inventory, variant);
    }

    private void Read(CollectibleObject collectible, CompositeShape? shape, string role, bool inventory, int variant)
    {
        ct.ThrowIfCancellationRequested();
        var elements = new List<string>();
        var faces = new List<ShapeFaceReport>();
        var textures = new List<TessellationTexture>();
        int vertices = 0, indices = 0;
        bool missing = false;
        string? error = null;
        bool isBlock = collectible is Block;
        TessellationAtlas atlas = isBlock ? _blocks : _items;
        string? asset = shape?.Base?.ToString();
        try
        {
            if (collectible is Item item && (shape == null || shape.VoxelizeTexture))
            {
                // The actual item voxelizer resolves its texture from the item's first or named texture.
                CompositeTexture? texture = item.FirstTexture;
                if (shape?.Base != null && !item.Textures.TryGetValue(shape.Base.ToShortString(), out texture))
                    texture = null;
                int id = texture?.Baked?.TextureSubId ?? 0;
                TextureAtlasPosition[] positions = game.ItemAtlasManager.Positions;
                textures.Add(atlas.At(id >= 0 && id < positions.Length ? positions[id] : null));
                _tesselator.TesselateItem(item, shape, out MeshData mesh);
                vertices = mesh.VerticesCount;
                indices = mesh.IndicesCount;
            }
            else if (collectible is Block voxelBlock && shape?.VoxelizeTexture == true)
            {
                // The native block inventory voxelizer uses the first resolved inventory texture.
                CompositeTexture? texture = voxelBlock.FirstTextureInventory;
                int id = texture?.Baked?.TextureSubId ?? 0;
                TextureAtlasPosition[] positions = game.BlockAtlasManager.Positions;
                TextureAtlasPosition? position = id >= 0 && id < positions.Length ? positions[id] : null;
                textures.Add(atlas.At(position));
                if (texture?.Baked != null && position != null)
                {
                    MeshData mesh = _tesselator.VoxelizeTexture(texture, game.BlockAtlasManager.Size, position);
                    vertices = mesh.VerticesCount;
                    indices = mesh.IndicesCount;
                }
            }
            else if (shape?.Base == null)
            {
                missing = true;
                error = "No resolved native shape.";
            }
            else
            {
                Shape? resolved = null;
                switch (shape.Format)
                {
                    case EnumShapeFormat.VintageStory:
                        // Missing JSON shapes are mapped to the basic cube by the loader.
                        // A dictionary key alone is not proof the named asset loaded.
                        if (!_manager.shapes.TryGetValue(shape.Base, out UnloadableShape? cached)
                            || (_manager.shapes.TryGetValue(new AssetLocation("block/basic/cube"), out UnloadableShape? fallback)
                                && ReferenceEquals(cached, fallback) && shape.Base != new AssetLocation("block/basic/cube")))
                            missing = true;
                        else
                            resolved = _manager.GetCachedShape(shape.Base);
                        missing |= resolved == null;
                        break;
                    case EnumShapeFormat.Obj:
                        missing = !_manager.objs.ContainsKey(shape.Base);
                        break;
                    case EnumShapeFormat.GltfEmbedded:
                        missing = !_manager.gltfs.ContainsKey(shape.Base);
                        break;
                    default:
                        missing = true;
                        break;
                }
                if (!missing)
                {
                    TextureSource source = collectible switch
                    {
                        Block block when inventory => new(game, game.BlockAtlasManager.Size, block, forInventory: true),
                        Block block => new(game, game.BlockAtlasManager.Size, block, variant),
                        Item shapedItem => new(game, game.ItemAtlasManager.Size, shapedItem),
                        _ => throw new InvalidOperationException("Unregistered collectible kind.")
                    };
                    if (resolved?.Elements != null)
                        ReadElements(resolved.Elements, "", source, atlas, elements, faces);
                    // Inspect each overlay separately; cloning avoids altering the registered shape.
                    CompositeShape isolated = shape.CloneWithoutAlternates();
                    isolated.Overlays = null;
                    // Embedded glTF textures were already inserted by the native loader. Re-use its
                    // cached positions instead of asking inspection to insert them again.
                    bool embedded = isolated.Format == EnumShapeFormat.GltfEmbedded && isolated.InsertBakedTextures;
                    if (embedded)
                    {
                        isolated.InsertBakedTextures = false;
                        var gltf = _manager.gltfs[shape.Base];
                        foreach (TextureAtlasPosition? position in gltf.BaseTextures ?? [])
                            if (position != null) textures.Add(_blocks.At(position));
                        foreach (TextureAtlasPosition? position in gltf.PBRTextures ?? [])
                            if (position != null) textures.Add(_blocks.At(position));
                        foreach (TextureAtlasPosition? position in gltf.NormalTextures ?? [])
                            if (position != null) textures.Add(_blocks.At(position));
                    }
                    var recording = new RecordingSource(source, atlas, textures, embedded && textures.Any(texture => !texture.IsUnknown));
                    _tesselator.TesselateShape(isBlock ? "block" : "item", collectible.Code, isolated, out MeshData mesh,
                        recording, quantityElements: isolated.QuantityElements, selectiveElements: isolated.SelectiveElements);
                    vertices = mesh.VerticesCount;
                    indices = mesh.IndicesCount;
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            error = $"{e.GetType().Name}: {e.Message}";
        }
        _models.Add(new(collectible.Code.ToString(), isBlock ? "block" : "item", role, asset, elements.AsReadOnly(),
            faces.AsReadOnly(), textures.DistinctBy(texture => (texture.SubId, texture.IsUnknown, string.Join("\n", texture.AssetCodes))).ToList().AsReadOnly(),
            vertices, indices, missing, error));
    }

    private void ReadElements(ShapeElement[] nodes, string parent, ITexPositionSource source, TessellationAtlas atlas,
        List<string> elements, List<ShapeFaceReport> faces)
    {
        foreach (ShapeElement node in nodes)
        {
            ct.ThrowIfCancellationRequested();
            string path = parent.Length == 0 ? node.Name : $"{parent}/{node.Name}";
            elements.Add(path);
            if (node.FacesResolved != null)
                for (int side = 0; side < node.FacesResolved.Length; side++)
                {
                    ShapeElementFace? face = node.FacesResolved[side];
                    if (face == null || !face.Enabled) continue;
                    TextureAtlasPosition? position = source[face.Texture];
                    faces.Add(new(path, BlockFacing.ALLFACES[side].Code, face.Texture, atlas.At(position)));
                }
            if (node.Children != null) ReadElements(node.Children, path, source, atlas, elements, faces);
        }
    }

    private sealed class RecordingSource(ITexPositionSource source, TessellationAtlas atlas, List<TessellationTexture> textures, bool embedded) : ITexPositionSource
    {
        public Size2i AtlasSize => source.AtlasSize;
        public TextureAtlasPosition this[string textureCode]
        {
            get
            {
                TextureAtlasPosition position = source[textureCode];
                TessellationTexture texture = atlas.At(position);
                if (!(embedded && textureCode == "gltf" && texture.IsUnknown)) textures.Add(texture);
                return position;
            }
        }
    }
}
