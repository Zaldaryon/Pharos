using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Graphics;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>Engine-mode inspection of tessellated chunk geometry and resolved block/item shapes.</summary>
public sealed partial class TessellationInspector
{
    private const int MaxSnapshots = 8;
    private readonly HeadlessClient _client;
    private readonly Dictionary<BlockPos, BlockTessellationSnapshot> _snapshots = [];
    private int _session;
    private long _version;

    internal TessellationInspector(HeadlessClient client) => _client = client;

    /// <summary>
    /// Requests a fresh native retessellation of the loaded cell and advances the session until
    /// the captured mesh is uploaded. Invoke after synchronizing server-side changes to the client.
    /// </summary>
    /// <remarks>One outstanding capture per client; no capture runs during ordinary terrain work.
    /// The position can be empty or occluded, which produces an empty snapshot.</remarks>
    public async Task WaitForRetessellationAsync(BlockPos pos, int maxFrames = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pos);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);
        ct.ThrowIfCancellationRequested();
        BlockPos target = pos.Copy();
        ClientMain game = _client.RunOnClientThread(() => ClientGame.Require(_client));
        int session = _client.SessionNumber;
        TessellationCapture.Request? request = null;
        try
        {
            for (int frame = 0; frame <= maxFrames; frame++)
            {
                ct.ThrowIfCancellationRequested();
                bool complete = _client.RunOnClientThread(() =>
                {
                    if (_client.SessionNumber != session || !ReferenceEquals(game, _client.Client))
                        throw new InvalidOperationException("The client reconnected during tessellation capture.");
                    RefreshSession();
                    if (target.Y < 0 || target.InternalY < 0)
                        throw new ArgumentOutOfRangeException(nameof(pos), "The position lies outside the native chunk address space.");
                    var access = game.api.World.BlockAccessor;
                    if (access.GetChunkAtBlockPos(target) is not ClientChunk chunk || !chunk.LoadedFromServer)
                        return false;
                    if (request == null)
                    {
                        TessellationCapture.RegisterCallbacks(access.GetBlockEntity(target));
                        request = new(target, chunk, Environment.CurrentManagedThreadId);
                        TessellationCapture.Start(game, request);
                        _snapshots.Remove(target);
                        // Use the native dirty path, which forces a full redraw of the cell's chunk.
                        access.MarkBlockDirty(target, request.AcknowledgeDirty);
                    }
                    if (!request.SameChunk(chunk))
                        throw new InvalidOperationException("The watched chunk was unloaded during tessellation capture.");
                    if (request.Completed is not { } completed) return false;
                    if (completed.Error != null)
                        throw new InvalidOperationException($"Could not copy native tessellation at {target}.", completed.Error);
                    var atlas = new TessellationAtlas(game.BlockAtlasManager);
                    TessellationPart[] parts = completed.Parts.Select(part => new TessellationPart(
                        part.BlockCode, part.RenderPass, part.LodPool, part.AtlasTextureId, part.Vertices,
                        part.Uv, part.Indices, part.ColorMapData, atlas.Resolve(part.AtlasTextureId, part.Uv, part.Indices))).ToArray();
                    _snapshots.Remove(target);
                    if (_snapshots.Count >= MaxSnapshots)
                        _snapshots.Remove(_snapshots.Keys.First());
                    _snapshots.Add(target, new(target, ++_version, Array.AsReadOnly(parts),
                        Array.AsReadOnly(completed.Calls.ToArray())));
                    return true;
                });
                if (complete) return;
                if (frame < maxFrames) await _client.StepAsync(ct).ConfigureAwait(false);
            }
            throw new PharosTimeoutException($"No fresh native chunk mesh was uploaded at {target} within {maxFrames} frames. Check that the client received the block and its neighbouring chunks.");
        }
        finally
        {
            if (request != null)
            {
                request.Cancel();
                TessellationCapture.Stop(game, request);
            }
        }
    }

    /// <summary>The latest snapshot for the exact cell in the current session.</summary>
    /// <exception cref="InvalidOperationException">No capture exists for this position.</exception>
    public BlockTessellationSnapshot MeshAt(BlockPos pos)
    {
        ArgumentNullException.ThrowIfNull(pos);
        return _client.RunOnClientThread(() =>
        {
            ClientGame.Require(_client);
            RefreshSession();
            if (!_snapshots.TryGetValue(pos, out BlockTessellationSnapshot? snapshot))
                throw new InvalidOperationException($"No native mesh was captured at {pos}. Call WaitForRetessellationAsync first.");
            return snapshot;
        });
    }

    /// <summary>
    /// Selects the captured pools for a given horizontal camera-to-chunk bounding-sphere
    /// distance, using the live engine's LOD thresholds. Does not simulate frustum or occlusion.
    /// </summary>
    public BlockTessellationSnapshot MeshAt(BlockPos pos, double distance)
    {
        if (!double.IsFinite(distance) || distance < 0) throw new ArgumentOutOfRangeException(nameof(distance));
        BlockTessellationSnapshot snapshot = MeshAt(pos);
        return _client.RunOnClientThread(() =>
        {
            FrustumCulling culler = ClientGame.Require(_client).frustumCuller;
            double squared = distance * distance;
            var selected = snapshot.Parts.Where(part => LodPoolAtDistance(part.LodPool, squared,
                culler.ViewDistanceSq, culler.lod0BiasSq, culler.lod2BiasSq)).ToArray();
            return new BlockTessellationSnapshot(snapshot.Position, snapshot.Version,
                Array.AsReadOnly(selected), snapshot.Calls);
        });
    }

    internal static bool LodPoolAtDistance(int pool, double squared, int viewDistanceSquared, float nearBiasSquared, double farBiasSquared) =>
        pool switch
        {
            EnumLodPool.NearbyDetail => nearBiasSquared > 0 && squared < nearBiasSquared + 1024,
            EnumLodPool.Everywhere => squared < viewDistanceSquared,
            EnumLodPool.EverywhereExceptFar => squared <= farBiasSquared,
            EnumLodPool.FarDistanceOnly => squared > farBiasSquared && squared < viewDistanceSquared,
            _ => false
        };

    private void RefreshSession()
    {
        if (_session == _client.SessionNumber) return;
        _snapshots.Clear();
        _session = _client.SessionNumber;
    }
}

// Native sub-ids are not written into final chunk pools; those pools contain atlas-page
// UVs. Resolve triangles against the current atlas rectangles and retain all asset aliases.
internal sealed class TessellationAtlas
{
    private static readonly FieldInfo s_textureNames = typeof(TextureAtlasManager).GetField("textureNamesDict",
        BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(nameof(TextureAtlasManager), "textureNamesDict");

    private readonly Dictionary<Rect, int[]> _rectangles;
    private readonly Dictionary<(int Page, int X, int Y), Slot[]> _buckets;
    private const int Grid = 32;
    private readonly Dictionary<int, string[]> _names;
    private readonly TextureAtlasPosition? _unknown;
    private readonly TextureAtlasPosition[] _positions;

    internal TessellationAtlas(TextureAtlasManager atlas)
    {
        _unknown = atlas.UnknownTexturePosition;
        _positions = atlas.Positions;
        _names = ((IEnumerable<KeyValuePair<AssetLocation, int>>)s_textureNames.GetValue(atlas)!)
            .GroupBy(entry => entry.Value).ToDictionary(group => group.Key,
                group => group.Select(entry => entry.Key.ToString()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
        Slot[] slots = _positions.Select((position, id) => new Slot(id, position))
            .Where(slot => slot.Position != null && slot.Position.x2 > slot.Position.x1 && slot.Position.y2 > slot.Position.y1)
            .ToArray();
        _rectangles = slots.GroupBy(slot => Rect.Of(slot.Position)).ToDictionary(
            group => group.Key, group => group.Select(slot => slot.Id).ToArray());
        var buckets = new Dictionary<(int, int, int), List<Slot>>();
        foreach (Slot slot in slots)
        {
            TextureAtlasPosition p = slot.Position;
            for (int x = Cell(p.x1); x <= Cell(p.x2); x++)
            for (int y = Cell(p.y1); y <= Cell(p.y2); y++)
            {
                var key = (p.atlasTextureId, x, y);
                if (!buckets.TryGetValue(key, out List<Slot>? list)) buckets.Add(key, list = []);
                list.Add(slot);
            }
        }
        _buckets = buckets.ToDictionary(entry => entry.Key, entry => entry.Value.ToArray());
    }

    internal TessellationTexture At(TextureAtlasPosition? position)
    {
        if (position == null) return new(null, [], true);
        if (!_rectangles.TryGetValue(Rect.Of(position), out int[]? slots))
            return new(null, [], Same(position, _unknown));
        return Describe(slots);
    }

    internal IReadOnlyList<TessellationTexture> Resolve(int page, IReadOnlyList<UvSample> uv, IReadOnlyList<int> indices)
    {
        var ids = new HashSet<Rect>();
        bool unresolved = false;
        for (int i = 0; i + 2 < indices.Count; i += 3)
        {
            UvSample a = uv[indices[i]], b = uv[indices[i + 1]], c = uv[indices[i + 2]];
            float x = (a.U + b.U + c.U) / 3, y = (a.V + b.V + c.V) / 3;
            if (!_buckets.TryGetValue((page, Cell(x), Cell(y)), out Slot[]? slots))
            {
                unresolved = true;
                continue;
            }
            Rect[] matches = slots.Where(slot => Contains(slot.Position, x, y) &&
                Contains(slot.Position, a.U, a.V) && Contains(slot.Position, b.U, b.V) &&
                Contains(slot.Position, c.U, c.V)).Select(slot => Rect.Of(slot.Position)).Distinct().ToArray();
            if (matches.Length == 1) ids.Add(matches[0]);
            else unresolved = true;
        }
        var result = ids.Select(rect => _rectangles[rect]).OrderBy(group => group[0]).Select(Describe).ToList();
        if (unresolved) result.Add(new(null, [], false));
        return result.AsReadOnly();
    }

    private TessellationTexture Describe(int[] ids) => new(ids.Length == 1 ? ids[0] : null,
        Array.AsReadOnly(ids.SelectMany(id => _names.GetValueOrDefault(id) ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()),
        ids.Any(id => id == 0 || Same(_positions[id], _unknown)));

    private static int Cell(float value) => Math.Clamp((int)(value * Grid), 0, Grid - 1);

    private static bool Contains(TextureAtlasPosition p, float u, float v) =>
        u >= p.x1 - 0.000001f && u <= p.x2 + 0.000001f && v >= p.y1 - 0.000001f && v <= p.y2 + 0.000001f;

    private static bool Same(TextureAtlasPosition? a, TextureAtlasPosition? b) =>
        a != null && b != null && a.atlasTextureId == b.atlasTextureId &&
        a.x1 == b.x1 && a.y1 == b.y1 && a.x2 == b.x2 && a.y2 == b.y2;

    private readonly record struct Rect(int Page, float X1, float Y1, float X2, float Y2)
    {
        internal static Rect Of(TextureAtlasPosition p) => new(p.atlasTextureId, p.x1, p.y1, p.x2, p.y2);
    }

    private sealed record Slot(int Id, TextureAtlasPosition Position);
}
