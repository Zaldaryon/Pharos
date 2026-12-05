using System.Collections.Generic;
using System.IO;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace PharosHookMod;

public sealed partial class PharosHookBlockBehavior
{
    public void DisableBlockInteractionsForCoverage() =>
        System.Threading.Interlocked.Exchange(ref _blockInteractionsEnabled, 0);
}

internal sealed class CoverageGeometryTester : IGeometryTester
{
    public BlockEntity GetCurrentBlockEntityOnSide(BlockFacing side) =>
        throw new InvalidOperationException("The isolated hook probe must not query geometry.");

    public BlockEntity GetCurrentBlockEntityOnSide(Vec3iAndFacingFlags vec) =>
        throw new InvalidOperationException("The isolated hook probe must not query geometry.");
}

internal sealed class CoverageAsyncParticleManager(IBlockAccessor blockAccess) : IAsyncParticleManager
{
    public IBlockAccessor BlockAccess { get; } = blockAccess;

    public int Spawn(IParticlePropertiesProvider particleProperties) =>
        throw new InvalidOperationException("The isolated hook probe must not spawn particles.");

    public int ParticlesAlive(EnumParticleModel model) =>
        throw new InvalidOperationException("The isolated hook probe must not inspect particles.");
}

internal sealed class CoverageTextureSource : ITexPositionSource
{
    public TextureAtlasPosition? this[string textureCode] => null;

    public Size2i? AtlasSize => null;
}

internal sealed class CoverageTextureLocationDictionary : ITextureLocationDictionary
{
    private readonly Dictionary<AssetLocationAndSource, int> _textures = [];

    public int this[AssetLocationAndSource textureLoc] => _textures[textureLoc];

    public bool AddTextureLocation(AssetLocationAndSource textureLoc)
    {
        if (_textures.ContainsKey(textureLoc)) return false;
        _textures.Add(textureLoc, _textures.Count);
        return true;
    }

    public int GetOrAddTextureLocation(AssetLocationAndSource textureLoc)
    {
        if (_textures.TryGetValue(textureLoc, out int textureId)) return textureId;
        textureId = _textures.Count;
        _textures.Add(textureLoc, textureId);
        return textureId;
    }

    public bool ContainsKey(AssetLocation loc) =>
        _textures.Keys.Any(texture => texture.Equals(loc));

    public void SetTextureLocation(AssetLocationAndSource assetLocationAndSource) =>
        _ = GetOrAddTextureLocation(assetLocationAndSource);

    public void CollectAndBakeTexturesFromShape(
        Shape compositeShape,
        IDictionary<string, CompositeTexture> targetDict,
        AssetLocation baseLoc)
    {
    }
}

internal sealed class CoverageRecipe : IRecipeBase
{
    public int RecipeId { get; set; }

    public AssetLocation? Name { get; set; }

    public bool Enabled { get; set; }

    public bool AverageDurability { get; set; }

    public string? RequiresTrait { get; set; }

    public bool ShowInCreatedBy { get; set; }

    public IEnumerable<IRecipeIngredient> RecipeIngredients => [];

    public IRecipeOutput RecipeOutput =>
        throw new InvalidOperationException("The isolated hook probe must not inspect recipe output.");

    public bool Resolve(IWorldAccessor world, string sourceForErrorLogging) => false;

    public void OnParsed(IWorldAccessor world)
    {
    }

    public IEnumerable<IRecipeBase> GenerateRecipesForAllIngredientCombinations(IWorldAccessor world) => [];

    public void ToBytes(BinaryWriter writer)
    {
    }

    public void FromBytes(BinaryReader reader, IWorldAccessor resolver)
    {
    }

    public object Clone() => new CoverageRecipe();
}
