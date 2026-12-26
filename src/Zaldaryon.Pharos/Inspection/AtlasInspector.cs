using System.Collections.ObjectModel;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Graphics;
using Zaldaryon.Pharos.Metrics;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>One live page of a texture atlas.</summary>
public sealed class AtlasPageSnapshot
{
    internal AtlasPageSnapshot(int textureId, int width, int height, long filledPixels)
    {
        TextureId = textureId;
        Width = width;
        Height = height;
        FilledPixels = filledPixels;
    }

    /// <summary>OpenGL texture name.</summary>
    public int TextureId { get; }
    /// <summary>Page width in pixels.</summary>
    public int Width { get; }
    /// <summary>Page height in pixels.</summary>
    public int Height { get; }
    /// <summary>Area occupied by unique reported texture rectangles, excluding packing gaps.</summary>
    public long FilledPixels { get; }
    /// <summary>Fraction of the page occupied.</summary>
    public double FillRatio => Width > 0 && Height > 0 ? FilledPixels / ((double)Width * Height) : 0;
}

/// <summary>One class of texture atlas, with its pages and asset-domain attribution.</summary>
public sealed class AtlasClassSnapshot
{
    internal AtlasClassSnapshot(List<AtlasPageSnapshot> pages, Dictionary<string, long> bytes, Dictionary<string, IReadOnlyList<string>> textures)
    {
        PageDetails = pages.AsReadOnly();
        BytesByDomain = new ReadOnlyDictionary<string, long>(bytes);
        TexturesByDomain = new ReadOnlyDictionary<string, IReadOnlyList<string>>(textures);
    }

    /// <summary>Number of pages currently backed by GL textures.</summary>
    public int Pages => PageDetails.Count;
    /// <summary>Dimensions and occupancy of each page.</summary>
    public IReadOnlyList<AtlasPageSnapshot> PageDetails { get; }
    /// <summary>Occupied pixels divided by the total page area.</summary>
    public double FillRatio
    {
        get
        {
            long capacity = PageDetails.Sum(page => (long)page.Width * page.Height);
            return capacity == 0 ? 0 : PageDetails.Sum(page => page.FilledPixels) / (double)capacity;
        }
    }
    /// <summary>RGBA8 base-level bytes occupied by textures in each asset domain; shared aliases may belong to several domains.</summary>
    public IReadOnlyDictionary<string, long> BytesByDomain { get; }
    /// <summary>Asset codes resolved to each domain's atlas slots; unattributed slots lack an asset name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TexturesByDomain { get; }
}

/// <summary>Texture atlas state at a single client-thread boundary.</summary>
public sealed class AtlasSnapshot : IMetricSource
{
    internal AtlasSnapshot(string testbed, AtlasClassSnapshot blocks, AtlasClassSnapshot items, AtlasClassSnapshot entities, int runtimeCreated)
    {
        Testbed = testbed;
        Blocks = blocks;
        Items = items;
        Entities = entities;
        RuntimeAtlasesCreated = runtimeCreated;
    }

    /// <summary>Client testbed identity.</summary>
    public string Testbed { get; }
    /// <summary>Block atlas.</summary>
    public AtlasClassSnapshot Blocks { get; }
    /// <summary>Item atlas.</summary>
    public AtlasClassSnapshot Items { get; }
    /// <summary>Entity atlas.</summary>
    public AtlasClassSnapshot Entities { get; }
    /// <summary>Texture names allocated through the engine's runtime atlas creation path since client boot.</summary>
    public int RuntimeAtlasesCreated { get; }

    /// <summary>Atlas measurements for scenario metrics.</summary>
    public IReadOnlyList<MetricReading> Metrics()
    {
        List<MetricReading> readings = [new("gl.atlas.runtime.created", RuntimeAtlasesCreated, MetricUnit.Count, MetricDirection.LowerIsBetter)];
        foreach ((string name, AtlasClassSnapshot atlas) in new[] { ("blocks", Blocks), ("items", Items), ("entities", Entities) })
        {
            readings.Add(new($"gl.atlas.{name}.pages", atlas.Pages, MetricUnit.Count, MetricDirection.LowerIsBetter));
            readings.Add(new($"gl.atlas.{name}.fill", atlas.FillRatio, MetricUnit.Ratio, MetricDirection.LowerIsBetter));
            foreach ((string domain, long bytes) in atlas.BytesByDomain)
                readings.Add(new($"gl.atlas.{name}.domain.{domain}.bytes", bytes, MetricUnit.Bytes, MetricDirection.LowerIsBetter));
        }
        return readings;
    }
}

/// <summary>Reads the native block, item and entity texture atlas managers on the client thread.</summary>
public sealed class AtlasInspector
{
    private readonly HeadlessClient _client;
    internal AtlasInspector(HeadlessClient client) => _client = client;

    /// <summary>Capture actual page count, dimensions, occupied rectangles and named asset domains.</summary>
    public AtlasSnapshot Snapshot()
    {
        if (!_client.IsEngineMode) throw new InvalidOperationException("Texture atlas inspection requires an engine-mode client.");
        return _client.RunOnClientThread(() =>
        {
            var game = _client.Client;
            string testbed = Environment.GetEnvironmentVariable("PHAROS_TESTBED") ?? _client.RendererInfo?.TestbedKey
                ?? throw new InvalidOperationException("The client has no GL testbed identity.");
            List<AssetLocation> textures = game.api.Assets.GetLocations("textures/");
            List<CompositeTexture> blockTextures = [];
            List<CompositeTexture> itemTextures = [];
            List<CompositeTexture> entityTextures = [];
            foreach (Block? block in game.api.World.Blocks)
            {
                if (block?.Textures != null) blockTextures.AddRange(block.Textures.Values);
                if (block?.TexturesInventory != null) blockTextures.AddRange(block.TexturesInventory.Values);
            }
            foreach (Item? item in game.api.World.Items)
                if (item?.Textures != null) itemTextures.AddRange(item.Textures.Values);
            foreach (var entity in game.api.World.EntityTypes)
                if (entity?.Client?.Textures != null) entityTextures.AddRange(entity.Client.Textures.Values);
            return new AtlasSnapshot(testbed,
                Read(game.BlockAtlasManager, textures, blockTextures),
                Read(game.ItemAtlasManager, textures, itemTextures),
                Read(game.EntityAtlasManager, textures, entityTextures),
                GlMemoryTracker.Current?.RuntimeAtlasesCreated ?? 0);
        });
    }

    private readonly record struct Slot(int Page, int X, int Y, int Width, int Height)
    {
        public long Area => (long)Width * Height;
    }

    private static AtlasClassSnapshot Read(ITextureAtlasAPI? atlas, IReadOnlyList<AssetLocation> assets, IReadOnlyList<CompositeTexture> composites)
    {
        if (atlas == null || atlas.AtlasTextures == null || atlas.Positions == null)
            return new AtlasClassSnapshot([], new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        Dictionary<int, LoadedTexture> pages = new();
        foreach (LoadedTexture texture in atlas.AtlasTextures)
            if (texture.TextureId != 0 && texture.Width > 0 && texture.Height > 0)
                pages.TryAdd(texture.TextureId, texture);

        Slot? ReadSlot(TextureAtlasPosition? position)
        {
            if (position == null || !pages.TryGetValue(position.atlasTextureId, out LoadedTexture? page)) return null;
            if (!float.IsFinite(position.x1) || !float.IsFinite(position.x2) || !float.IsFinite(position.y1) || !float.IsFinite(position.y2)) return null;
            int x1 = Math.Clamp((int)Math.Round(Math.Min(position.x1, position.x2) * page.Width), 0, page.Width);
            int x2 = Math.Clamp((int)Math.Round(Math.Max(position.x1, position.x2) * page.Width), 0, page.Width);
            int y1 = Math.Clamp((int)Math.Round(Math.Min(position.y1, position.y2) * page.Height), 0, page.Height);
            int y2 = Math.Clamp((int)Math.Round(Math.Max(position.y1, position.y2) * page.Height), 0, page.Height);
            return x2 > x1 && y2 > y1 ? new Slot(page.TextureId, x1, y1, x2 - x1, y2 - y1) : null;
        }

        Dictionary<Slot, HashSet<string>> slots = [];
        foreach (TextureAtlasPosition? position in atlas.Positions)
            if (ReadSlot(position) is { } slot) slots.TryAdd(slot, new HashSet<string>(StringComparer.Ordinal));

        Slot? unknown = ReadSlot(atlas.UnknownTexturePosition);
        // Use baked metadata for composites, alternates and tiles that have no standalone PNG.
        HashSet<BakedCompositeTexture> visited = new(ReferenceEqualityComparer.Instance);
        void Attribute(BakedCompositeTexture? baked)
        {
            if (baked == null || !visited.Add(baked)) return;
            int subId = baked.TextureSubId;
            if (subId >= 0 && subId < atlas.Positions.Length && baked.BakedName != null
                && ReadSlot(atlas.Positions[subId]) is { } slot && slot != unknown
                && slots.TryGetValue(slot, out HashSet<string>? names))
                names.Add(baked.BakedName.ToString());
            if (baked.BakedVariants != null)
                foreach (BakedCompositeTexture variant in baked.BakedVariants) Attribute(variant);
            if (baked.BakedTiles != null)
                foreach (BakedCompositeTexture tile in baked.BakedTiles) Attribute(tile);
        }
        foreach (CompositeTexture? composite in composites) Attribute(composite?.Baked);

        foreach (AssetLocation asset in assets)
        {
            if (!asset.Path.StartsWith("textures/", StringComparison.Ordinal) || !asset.Path.EndsWith(".png", StringComparison.Ordinal)) continue;
            AssetLocation code = new(asset.Domain, asset.Path["textures/".Length..^".png".Length]);
            TextureAtlasPosition? position;
            try { position = atlas[code]; }
            catch (KeyNotFoundException) { continue; }
            if (ReadSlot(position) is { } slot && slot != unknown && slots.TryGetValue(slot, out HashSet<string>? names))
                names.Add(code.ToString());
        }

        Dictionary<string, long> bytes = new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> namesByDomain = new(StringComparer.Ordinal);
        foreach ((Slot slot, HashSet<string> names) in slots)
        {
            if (names.Count == 0)
            {
                bytes["unattributed"] = checked(bytes.GetValueOrDefault("unattributed") + slot.Area * 4);
                continue;
            }
            foreach (IGrouping<string, string> domain in names.GroupBy(name => new AssetLocation(name).Domain, StringComparer.Ordinal))
            {
                bytes[domain.Key] = checked(bytes.GetValueOrDefault(domain.Key) + slot.Area * 4);
                if (!namesByDomain.TryGetValue(domain.Key, out HashSet<string>? codes))
                    namesByDomain.Add(domain.Key, codes = new HashSet<string>(StringComparer.Ordinal));
                codes.UnionWith(domain);
            }
        }

        List<AtlasPageSnapshot> result = [];
        foreach (LoadedTexture page in pages.Values)
        {
            // A stale or aliased slot can overlap another one; measure the union, not the sum.
            long pixels = UnionArea(slots.Keys.Where(slot => slot.Page == page.TextureId));
            result.Add(new AtlasPageSnapshot(page.TextureId, page.Width, page.Height, pixels));
        }
        return new AtlasClassSnapshot(result, bytes, namesByDomain.ToDictionary(
            pair => pair.Key, pair => (IReadOnlyList<string>)Array.AsReadOnly(pair.Value.Order(StringComparer.Ordinal).ToArray()), StringComparer.Ordinal));
    }

    // Sweep the rectangles by x, then merge y intervals in each slab. No image-sized bitmap.
    private static long UnionArea(IEnumerable<Slot> source)
    {
        List<(int X, bool Start, Slot Slot)> edges = [];
        foreach (Slot slot in source)
        {
            edges.Add((slot.X, true, slot));
            edges.Add((slot.X + slot.Width, false, slot));
        }
        edges.Sort((a, b) => a.X.CompareTo(b.X));
        HashSet<Slot> active = [];
        long area = 0;
        int previous = edges.Count == 0 ? 0 : edges[0].X;
        int index = 0;
        while (index < edges.Count)
        {
            int x = edges[index].X;
            if (x != previous && active.Count != 0)
            {
                int covered = 0, end = 0;
                foreach (Slot slot in active.OrderBy(slot => slot.Y))
                {
                    int bottom = slot.Y + slot.Height;
                    covered += Math.Max(0, bottom - Math.Max(end, slot.Y));
                    end = Math.Max(end, bottom);
                }
                area += (long)(x - previous) * covered;
            }
            while (index < edges.Count && edges[index].X == x)
            {
                var edge = edges[index++];
                if (edge.Start) active.Add(edge.Slot);
                else active.Remove(edge.Slot);
            }
            previous = x;
        }
        return area;
    }
}
