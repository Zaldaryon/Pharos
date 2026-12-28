using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Graphics;

namespace Zaldaryon.Pharos.Inspection;

// Native pools are reused on the tessellation worker. Copy only the increments for the
// explicitly watched position while that worker owns the buffers. Never retain MeshData.
internal static class TessellationCapture
{
    private static readonly ConcurrentDictionary<ClientMain, Request> s_requests = new();
    private static readonly ConditionalWeakTable<TesselatedChunk, Batch> s_batches = new();
    private static readonly Harmony s_harmony = new("zaldaryon.pharos.tessellation");
    private static readonly HashSet<MethodBase> s_callbacks = [];
    private static readonly object s_patchLock = new();

    [ThreadStatic] private static Batch? s_batch;
    [ThreadStatic] private static Batch? s_block;

    internal static void Install()
    {
        // Validate the native fields Harmony injects before installing any capture hook.
        _ = AccessTools.Field(typeof(ChunkTesselator), "game") ?? throw new MissingFieldException(nameof(ChunkTesselator), "game");
        _ = AccessTools.Field(typeof(ChunkTesselator), "vars") ?? throw new MissingFieldException(nameof(ChunkTesselator), "vars");
        _ = AccessTools.Field(typeof(ChunkTesselator), "currentModeldataByRenderPassByLodLevel") ?? throw new MissingFieldException(nameof(ChunkTesselator), "currentModeldataByRenderPassByLodLevel");
        _ = AccessTools.Field(typeof(ChunkTesselator), "TextureIdToReturnNum") ?? throw new MissingFieldException(nameof(ChunkTesselator), "TextureIdToReturnNum");
        _ = AccessTools.Field(typeof(ClientSystem), "game") ?? throw new MissingFieldException(nameof(ClientSystem), "game");
        s_harmony.Patch(AccessTools.Method(typeof(ChunkTesselator), nameof(ChunkTesselator.NowProcessChunk)),
            prefix: Hook(nameof(BeginChunk)), finalizer: Hook(nameof(EndChunk)));
        s_harmony.Patch(AccessTools.Method(typeof(ChunkTesselator), "TesselateBlock",
                [typeof(Block), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int)]),
            prefix: Hook(nameof(BeginBlock)), finalizer: Hook(nameof(EndBlock)));
        s_harmony.Patch(AccessTools.Method(typeof(TesselatedChunk), nameof(TesselatedChunk.MergeIfEqual)),
            postfix: Hook(nameof(MergeChunks)));
        s_harmony.Patch(AccessTools.Method(typeof(ChunkRenderer), nameof(ChunkRenderer.AddTesselatedChunk)),
            prefix: Hook(nameof(BeginUpload)), postfix: Hook(nameof(UploadChunk)));
        s_harmony.Patch(AccessTools.Method(typeof(ChunkTesselatorManager), nameof(ChunkTesselatorManager.TesselateChunk)),
            prefix: Hook(nameof(BeginManager)), postfix: Hook(nameof(EndManager)));
    }

    private static HarmonyMethod Hook(string name) => new(typeof(TessellationCapture), name);

    internal static void Start(ClientMain game, Request request)
    {
        if (!s_requests.TryAdd(game, request))
            throw new InvalidOperationException("A tessellation capture is already active on this client.");
    }

    internal static void Stop(ClientMain game, Request request) =>
        ((ICollection<KeyValuePair<ClientMain, Request>>)s_requests).Remove(new(game, request));

    internal static void StopFor(ClientMain game)
    {
        if (s_requests.TryRemove(game, out Request? request)) request.Cancel();
    }

    // Called on the client thread before the dirty request. Patch all actual overrides in
    // the entity/behavior hierarchies, not a synthetic invocation of their base methods.
    internal static void RegisterCallbacks(BlockEntity? entity)
    {
        if (entity == null) return;
        lock (s_patchLock)
        {
            PatchHierarchy(entity.GetType(), typeof(BlockEntity));
            foreach (BlockEntityBehavior behavior in entity.Behaviors)
                PatchHierarchy(behavior.GetType(), typeof(BlockEntityBehavior));
        }
    }

    private static void PatchHierarchy(Type type, Type root)
    {
        for (Type? current = type; current != null && root.IsAssignableFrom(current); current = current.BaseType)
        {
            MethodInfo? method = current.GetMethod(nameof(BlockEntity.OnTesselation),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                null, [typeof(ITerrainMeshPool), typeof(ITesselatorAPI)], null);
            if (method == null || method.IsAbstract || !s_callbacks.Add(method)) continue;
            try { s_harmony.Patch(method, finalizer: Hook(nameof(CallbackFinished))); }
            catch { s_callbacks.Remove(method); throw; }
        }
    }

    private static Exception? CallbackFinished(object __instance, MethodBase __originalMethod, bool __result, Exception? __exception)
    {
        Batch? batch = s_block;
        if (batch != null)
        {
            int thread = Environment.CurrentManagedThreadId;
            if (batch.Calls.Count >= 4096) { batch.Error ??= new InvalidOperationException("Too many tessellation callbacks at the watched position."); return __exception; }
            batch.Calls.Add(new(__originalMethod.DeclaringType!.FullName!, __instance.GetType().FullName!,
                thread, thread != batch.Request.ClientThreadId, __exception == null ? __result : null,
                __exception == null ? null : $"{__exception.GetType().FullName}: {__exception.Message}"));
        }
        return __exception;
    }

    private static void BeginChunk(ClientMain ___game, int chunkX, int chunkY, int chunkZ,
        TesselatedChunk tessChunk, bool skipChunkCenter, out Batch? __state)
    {
        __state = null;
        if (!s_requests.TryGetValue(___game, out Request? request) || !request.Matches(chunkX, chunkY, chunkZ)
            || (skipChunkCenter && !request.IsEdge) || request.Cancelled
            || s_chunk.GetValue(tessChunk) is not ClientChunk chunk || !request.IsFresh(chunk))
            return;
        __state = new Batch(request, DrawCount(chunk));
        s_batch = __state;
    }

    private static Exception? EndChunk(TesselatedChunk tessChunk, Batch? __state, Exception? __exception)
    {
        if (__state == null) return __exception;
        s_batch = null;
        s_block = null;
        if (__exception == null && !__state.Request.Cancelled)
        {
            s_batches.Remove(tessChunk);
            s_batches.Add(tessChunk, __state);
        }
        return __exception;
    }

    private static void BeginBlock(Block block, TCTCache ___vars, MeshData[][][] ___currentModeldataByRenderPassByLodLevel,
        int[] ___TextureIdToReturnNum, out PoolCapture? __state)
    {
        __state = null;
        Batch? batch = s_batch;
        // index3d is the owning cell, also for decor polygons whose drawing position is displaced.
        if (batch == null || ___vars.index3d != batch.Request.LocalIndex || batch.Request.Cancelled) return;
        s_block = batch;
        try
        {
            __state = new PoolCapture(batch, block.Code?.ToString() ?? $"block:{block.Id}",
                ___currentModeldataByRenderPassByLodLevel, ___TextureIdToReturnNum);
        }
        catch (Exception e)
        {
            batch.Error ??= e;
            s_block = null;
        }
    }

    private static Exception? EndBlock(PoolCapture? __state, Exception? __exception)
    {
        if (__state == null) return __exception;
        try { __state.Copy(); }
        catch (Exception e) { __state.Batch.Error ??= e; }
        finally { s_block = null; }
        return __exception;
    }

    private static void MergeChunks(TesselatedChunk __instance, TesselatedChunk otc, bool __result)
    {
        if (!__result) return;
        // The queue merges replacement meshes into an earlier object. An edge-only
        // replacement cannot invalidate the watched interior.
        if (s_batches.TryGetValue(otc, out Batch? incoming))
        {
            s_batches.Remove(__instance);
            s_batches.Add(__instance, incoming);
        }
        else if (s_batches.TryGetValue(__instance, out Batch? existing) &&
                 (existing.Request.IsEdge || s_centerParts.GetValue(otc) != null))
        {
            s_batches.Remove(__instance);
        }
    }

    private static readonly FieldInfo s_centerParts = typeof(TesselatedChunk).GetField("centerParts", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(TesselatedChunk), "centerParts");
    private static readonly FieldInfo s_edgeParts = typeof(TesselatedChunk).GetField("edgeParts", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(TesselatedChunk), "edgeParts");
    private static readonly FieldInfo s_drawCount = typeof(ClientChunk).GetField("quantityDrawn", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(ClientChunk), "quantityDrawn");
    private static readonly FieldInfo s_chunk = typeof(TesselatedChunk).GetField("chunk", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(nameof(TesselatedChunk), "chunk");

    internal static int DrawCount(ClientChunk chunk) => (int)s_drawCount.GetValue(chunk)!;

    private sealed record UploadState(Request Request, Batch? Batch);

    private static void BeginUpload(ClientMain ___game, TesselatedChunk tesschunk, ClientChunk hostChunk, out UploadState? __state)
    {
        __state = null;
        if (!s_requests.TryGetValue(___game, out Request? request) || !request.SameChunk(hostChunk)) return;
        if ((request.IsEdge ? s_edgeParts : s_centerParts).GetValue(tesschunk) == null) return;
        s_batches.TryGetValue(tesschunk, out Batch? batch);
        __state = new(request, batch?.Request == request ? batch : null);
    }

    private static void UploadChunk(TesselatedChunk tesschunk, ClientChunk hostChunk, UploadState? __state)
    {
        s_batches.Remove(tesschunk);
        if (__state != null) __state.Request.RecordUpload(__state.Batch, hostChunk);
    }

    private static void BeginManager(ClientMain ___game, int chunkX, int chunkY, int chunkZ, out Request? __state)
    {
        __state = null;
        if (s_requests.TryGetValue(___game, out Request? request) && request.Matches(chunkX, chunkY, chunkZ)
            && ___game.WorldMap.GetChunk(chunkX, chunkY, chunkZ) is ClientChunk { Empty: true } chunk && request.SameChunk(chunk))
            __state = request;
    }

    private static void EndManager(ClientMain ___game, int chunkX, int chunkY, int chunkZ, bool requeue, Request? __state)
    {
        // Empty chunks have no NowProcessChunk call or mesh upload. Only the native
        // manager's completed empty-chunk path may produce an empty capture here.
        if (__state != null && !requeue && ___game.WorldMap.GetChunk(chunkX, chunkY, chunkZ) is ClientChunk { Empty: true } chunk)
        {
            if (__state.IsFresh(chunk)) __state.Complete(new Batch(__state, DrawCount(chunk)) { EmptyChunk = true }, chunk);
        }
    }

    internal sealed class Request(BlockPos position, ClientChunk chunk, int clientThreadId)
    {
        private readonly int _chunkX = position.X >> 5;
        private readonly int _chunkY = position.InternalY >> 5;
        private readonly int _chunkZ = position.Z >> 5;
        private Batch? _completed;
        private int _cancelled;
        private int _acknowledgedDraw = -1;
        private int _highestUploaded = -1;
        private readonly int _baseline = DrawCount(chunk);
        internal readonly int ClientThreadId = clientThreadId;
        internal readonly int LocalIndex = ((position.Y & 31) * 32 + (position.Z & 31)) * 32 + (position.X & 31);
        internal readonly bool IsEdge = (position.X & 31) is 0 or 31 || (position.Y & 31) is 0 or 31 || (position.Z & 31) is 0 or 31;
        internal bool Cancelled => Volatile.Read(ref _cancelled) != 0;
        internal Batch? Completed
        {
            get
            {
                Batch? batch = Volatile.Read(ref _completed);
                int acknowledged = Volatile.Read(ref _acknowledgedDraw);
                return batch != null && (batch.EmptyChunk || (acknowledged > _baseline && batch.DrawCount >= acknowledged)) ? batch : null;
            }
        }
        internal void AcknowledgeDirty() => Volatile.Write(ref _acknowledgedDraw, DrawCount(chunk));
        internal bool SameChunk(ClientChunk candidate) => ReferenceEquals(chunk, candidate);
        internal bool IsFresh(ClientChunk candidate) => SameChunk(candidate) && DrawCount(candidate) > _baseline;
        internal bool Matches(int x, int y, int z) => x == _chunkX && y == _chunkY && z == _chunkZ;
        internal void RecordUpload(Batch? batch, ClientChunk uploaded)
        {
            if (Cancelled || !SameChunk(uploaded)) return;
            // A queued older/untagged upload may replace the region before the next frame.
            // Do not return a captured batch that no longer describes the uploaded region.
            if (batch == null || batch.DrawCount <= _baseline || batch.DrawCount < _highestUploaded)
            {
                Volatile.Write(ref _completed, null);
                return;
            }
            _highestUploaded = batch.DrawCount;
            Volatile.Write(ref _completed, batch);
        }

        internal void Complete(Batch batch, ClientChunk uploaded)
        {
            if (!Cancelled && SameChunk(uploaded) && batch.DrawCount > _baseline)
                Volatile.Write(ref _completed, batch);
        }
        internal void Cancel()
        {
            Interlocked.Exchange(ref _cancelled, 1);
            Interlocked.Exchange(ref _completed, null);
        }
    }

    internal sealed class Batch(Request request, int drawCount)
    {
        internal Request Request { get; } = request;
        internal int DrawCount { get; } = drawCount;
        internal bool EmptyChunk { get; init; }
        internal List<RawPart> Parts { get; } = [];
        internal List<TessellationCall> Calls { get; } = [];
        internal Exception? Error { get; set; }
        internal int Vertices;
    }

    internal sealed record RawPart(string BlockCode, EnumChunkRenderPass RenderPass, int LodPool, int AtlasTextureId,
        VertexPosition[] Vertices, UvSample[] Uv, int[] Indices, int[] ColorMapData);

    private sealed class PoolCapture
    {
        internal Batch Batch { get; }
        private readonly string _code;
        private readonly List<PoolStart> _starts = [];
        internal PoolCapture(Batch batch, string code, MeshData[][][] pools, int[] pages)
        {
            Batch = batch;
            _code = code;
            for (int lod = 0; lod < pools.Length; lod++)
            for (int pass = 0; pass < pools[lod].Length; pass++)
            for (int page = 0; pools[lod][pass] != null && page < pools[lod][pass].Length; page++)
            {
                MeshData mesh = pools[lod][pass][page];
                if (mesh != null)
                    _starts.Add(new(mesh, (EnumChunkRenderPass)pass, lod, pages[page], mesh.VerticesCount,
                        mesh.IndicesCount, mesh.CustomInts?.Count ?? 0));
            }
        }

        internal void Copy()
        {
            foreach (PoolStart start in _starts)
            {
                MeshData mesh = start.Mesh;
                int vertices = mesh.VerticesCount - start.Vertices;
                int indices = mesh.IndicesCount - start.Indices;
                if (vertices == 0 && indices == 0) continue;
                if (vertices < 0 || indices < 0) throw new InvalidOperationException("A native mesh pool was rewritten instead of appended.");
                Batch.Vertices = checked(Batch.Vertices + vertices);
                if (Batch.Vertices > 250_000) throw new InvalidOperationException("One watched position exceeded 250,000 captured vertices.");
                if (indices > 1_500_000 || Batch.Parts.Sum(part => part.Indices.Length) > 1_500_000 - indices)
                    throw new InvalidOperationException("One watched position exceeded 1,500,000 captured indices.");
                var xyz = new VertexPosition[vertices];
                var uv = new UvSample[vertices];
                for (int i = 0; i < vertices; i++)
                {
                    int vertex = start.Vertices + i;
                    xyz[i] = new(mesh.xyz[vertex * 3], mesh.xyz[vertex * 3 + 1], mesh.xyz[vertex * 3 + 2]);
                    uv[i] = new(mesh.Uv[vertex * 2], mesh.Uv[vertex * 2 + 1]);
                }
                int[] index = mesh.Indices.AsSpan(start.Indices, indices).ToArray();
                for (int i = 0; i < index.Length; i++)
                {
                    index[i] -= start.Vertices;
                    if (index[i] < 0 || index[i] >= vertices)
                        throw new InvalidOperationException("A mesh contribution references vertices outside its native pool increment.");
                }
                int stride = start.Pass == EnumChunkRenderPass.Liquid ? 2 : 1;
                int[] colors = new int[vertices];
                if (mesh.CustomInts is not { } custom || custom.Count - start.CustomInts != vertices * stride)
                    throw new InvalidOperationException("Native terrain color-map stride did not match the emitted vertices.");
                for (int i = 0; i < vertices; i++)
                    colors[i] = custom.Values[start.CustomInts + i * stride];
                Batch.Parts.Add(new(_code, start.Pass, start.Lod, start.Page, xyz, uv, index, colors));
            }
        }

        private sealed record PoolStart(MeshData Mesh, EnumChunkRenderPass Pass, int Lod, int Page, int Vertices, int Indices, int CustomInts);
    }
}
