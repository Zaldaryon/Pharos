using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Inspection;

/// <summary>A live block decal, copied from the engine's render system.</summary>
/// <param name="Id">The engine's decal identifier.</param>
/// <param name="Position">The block position carrying the decal.</param>
/// <param name="Stage">The block-breaking stage, from 0 to 9.</param>
/// <param name="Texture">The vanilla destroy-stage texture name, or null when custom rendering prevents reliable inference.</param>
/// <param name="Face">Null because the engine stores the decal against a block shape, not one face.</param>
/// <param name="AgeMilliseconds">How long ago the engine last created or advanced the decal.</param>
/// <param name="LifetimeMilliseconds">Null because block decals are removed by block lifecycle events, not a timer.</param>
/// <param name="Mod">The block code domain at the decal position, when the block can be read.</param>
public sealed record ClientDecalSnapshot(
    int Id,
    BlockPos Position,
    int Stage,
    string? Texture,
    string? Face,
    long AgeMilliseconds,
    long? LifetimeMilliseconds,
    string? Mod);

/// <summary>Reads the active block-breaking decals the game currently renders.</summary>
/// <remarks>
/// Vintage Story 1.22.7 stores active block decals as a position, animation stage and last-change
/// time. It does not store a single face, expiry time or creator mod. The default crack texture
/// can be inferred only when the block uses vanilla decal hooks; custom hooks and per-vertex stages
/// have no reliably identifiable single texture.
/// </remarks>
public sealed class DecalInspector
{
    private static readonly FieldInfo s_decals = typeof(SystemRenderDecals).GetField("decals", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(SystemRenderDecals).FullName, "decals");
    private static readonly Type s_decalType = typeof(SystemRenderDecals).Assembly.GetType("Vintagestory.Client.NoObf.BlockDecal")
        ?? throw new TypeLoadException("Vintage Story's BlockDecal type was not found.");
    private static readonly FieldInfo s_id = Field("DecalId");
    private static readonly FieldInfo s_position = Field("pos");
    private static readonly FieldInfo s_stage = Field("AnimationStage");
    private static readonly FieldInfo s_modified = Field("LastModifiedMilliseconds");
    private static readonly ConcurrentDictionary<Type, bool> s_usesDefaultCracks = new();

    private readonly HeadlessClient _client;

    internal DecalInspector(HeadlessClient client)
    {
        _client = client;
    }

    /// <summary>Active block decals, ordered by their engine identifier.</summary>
    public IReadOnlyList<ClientDecalSnapshot> Active => _client.RunOnClientThread(() =>
    {
        ClientMain game = ClientGame.Require(_client);
        IDictionary? decals = s_decals.GetValue(game.decalSystem) as IDictionary;
        if (decals == null) return Array.Empty<ClientDecalSnapshot>();

        List<ClientDecalSnapshot> result = new(decals.Count);
        foreach (DictionaryEntry entry in decals)
        {
            if (entry.Value is not { } decal || s_position.GetValue(decal) is not BlockPos pos) continue;
            int stage = (int)(s_stage.GetValue(decal) ?? 0);
            long modified = (long)(s_modified.GetValue(decal) ?? 0L);
            Block block = game.WorldMap.RelaxedBlockAccess.GetBlock(pos);
            bool defaultCracks = block is not IMultiStageDecals && s_usesDefaultCracks.GetOrAdd(block.GetType(), UsesDefaultCrackRendering);
            string? texture = defaultCracks ? $"destroy_stage_{stage}.png" : null;
            string? mod = block.Code?.Domain;

            result.Add(new ClientDecalSnapshot(
                (int)(s_id.GetValue(decal) ?? entry.Key),
                pos.Copy(),
                stage,
                texture,
                Face: null,
                AgeMilliseconds: Math.Max(0, game.ElapsedMilliseconds - modified),
                LifetimeMilliseconds: null,
                Mod: mod));
        }

        return result.OrderBy(decal => decal.Id).ToArray();
    });

    /// <summary>
    /// Advances frames until a decal appears at <paramref name="pos"/>.
    /// </summary>
    /// <param name="pos">The block position to observe.</param>
    /// <param name="maxFrames">How many client frames to wait.</param>
    /// <param name="ct">The cancellation token.</param>
    public Task WaitForDecalAsync(BlockPos pos, int maxFrames = 600, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pos);
        BlockPos target = pos.Copy();
        int session = _client.SessionNumber;
        return _client.WaitForAsync(() =>
        {
            if (_client.SessionNumber != session)
            {
                throw new InvalidOperationException("The client reconnected while waiting for a decal.");
            }

            return Active.Any(decal => decal.Position.Equals(target));
        }, maxFrames, ct: ct);
    }

    private static FieldInfo Field(string engineName) =>
        s_decalType.GetField(engineName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(s_decalType.FullName, engineName);

    private static bool UsesDefaultCrackRendering(Type blockType)
    {
        MethodInfo? mesh = blockType.GetMethod(nameof(Block.GetDecal), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo? tesselation = blockType.GetMethod(nameof(Block.OnDecalTesselation), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return mesh?.DeclaringType == typeof(Block) && tesselation?.DeclaringType == typeof(Block);
    }
}
