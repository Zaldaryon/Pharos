using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Zaldaryon.Pharos.XUnit;

/// <summary>
/// Represents a test player connected to an embedded server for scenario testing.
/// </summary>
/// <remarks>
/// This interface provides a controlled abstraction over <see cref="IServerPlayer"/>
/// for test scenarios, including privilege management, teleportation, and inventory operations.
/// </remarks>
public interface IServerTestPlayer
{
    /// <summary>
    /// Gets the underlying server player instance.
    /// May be null if the player is not connected to an active server.
    /// </summary>
    IServerPlayer? Player { get; }

    /// <summary>
    /// Gets the player's entity in the world.
    /// May be null if the player is not spawned or not connected.
    /// </summary>
    EntityPlayer? Entity { get; }

    /// <summary>
    /// Gets the player's position in absolute world coordinates.
    /// </summary>
    Vec3d Position => Entity?.Pos.XYZ ?? new Vec3d();

    /// <summary>Gets the client-packet driver for this player when it is joined headlessly.</summary>
    HeadlessPlayerBot Bot { get; }

    /// <summary>
    /// Gets the seat this player is mounted on, or null when the player is not mounted.
    /// </summary>
    IMountableSeat? MountedOn { get; }

    /// <summary>
    /// Gets the unique player identifier.
    /// </summary>
    string PlayerUID { get; }

    /// <summary>
    /// Gets or sets the player's role code (e.g., "admin", "suplayer").
    /// </summary>
    string RoleCode { get; set; }

    /// <summary>
    /// Grants the specified privileges to this player.
    /// </summary>
    /// <param name="privileges">One or more privilege codes to grant.</param>
    void GrantPrivilege(params string[] privileges);

    /// <summary>
    /// Revokes the specified privileges from this player.
    /// </summary>
    /// <param name="privileges">One or more privilege codes to revoke.</param>
    void RevokePrivilege(params string[] privileges);

    /// <summary>
    /// Teleports the player to the specified world coordinates.
    /// </summary>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    /// <param name="z">The Z coordinate.</param>
    /// <returns>A task that completes when the teleport is finished.</returns>
    Task TeleportToAsync(double x, double y, double z);

    /// <summary>
    /// Teleports the player to the specified world coordinates.
    /// </summary>
    [Obsolete("Use TeleportToAsync instead. Removed in Pharos 1.0.", DiagnosticId = "PHAROSOBS061", UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}")]
    Task TeleportTo(double x, double y, double z);

    /// <summary>Mounts the first available seat on an entity through the game's mount system.</summary>
    Task<bool> MountAsync(Entity mountable);

    /// <summary>Mounts the seat supplied by a block entity at <paramref name="seatBlockPos"/>.</summary>
    Task<bool> MountAsync(BlockPos seatBlockPos);

    /// <summary>Unmounts the player through the game's mount system.</summary>
    Task<bool> UnmountAsync();

    /// <summary>
    /// Uses a bed through the block's real interaction handler. The game decides whether the
    /// player is allowed to sleep, including tiredness, claims, and temporal storms.
    /// </summary>
    Task<bool> SleepAsync(BlockPos bedPos, int maxTicks = 20, CancellationToken ct = default);

    /// <summary>
    /// Gives the player an item with the specified code.
    /// </summary>
    /// <param name="itemCode">The item code (e.g., "game:sword-iron").</param>
    /// <param name="quantity">The quantity to give. Default is 1.</param>
    void GiveItem(string itemCode, int quantity = 1);

    /// <summary>The gear the player wears, and the stats the worn items give.</summary>
    Zaldaryon.Pharos.Items.GearDriver Gear { get; }

    /// <summary>
    /// Checks whether the player has at least the specified quantity of an item.
    /// </summary>
    /// <param name="itemCode">The item code to check for.</param>
    /// <param name="quantity">The minimum quantity required. Default is 1.</param>
    /// <returns>True if the player has the item in sufficient quantity.</returns>
    bool HasItem(string itemCode, int quantity = 1);
}
