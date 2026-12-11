# Chiseling and microblocks

A chiseled block is a block entity that holds up to 16 × 16 × 16 voxels and the materials they are
made of. `Server.Chisel` converts blocks, carves and adds voxels with the packets a player's chisel
sends, and reads the result back.

## Convert and read

`Make(pos, block)` places a block and turns it into a chiseled block as a chisel does. The game must
allow chiseling the material, so a test of a mod's own block proves it is chiselable. No player is
involved, so claims and the off-hand hammer are not checked.

```csharp
ChiselState made = Server.Chisel.Make(pos, "game:rock-granite");
Assert.Equal(4096, made.Voxels.Count);

ChiselMaterial granite = made.Materials.Single();
Assert.Equal(4096, granite.Available);
```

`Read(pos)` returns the voxels with the material of each, the block's materials with the voxels
available and used, and the block's name.

## Voxel shapes

A `VoxelShape` is a set of voxels inside one block. ASCII layers use the layout of the scene builder:
layers go up, columns map to X, rows to increasing Z, `#` is a voxel and `.` is none. What is left
out is empty.

```csharp
VoxelShape trench = VoxelShape.Layers(
    ["################", "#..............#", "################"]);
VoxelShape corner = VoxelShape.Box(8, 8, 8, 15, 15, 15);
VoxelShape both = trench.Union(corner);
VoxelShape rest = VoxelShape.Full.Except(both);
```

## Carve and add

`CarveAsync` and `AddAsync` send one packet per cube of the chisel's tool mode, so the server checks
access, reach, the tool mode and the material quantities. The player needs a chisel in the active
hotbar slot, a hammer in the off hand outside creative mode, an empty cursor, and the block within
reach.

```csharp
ChiselState carved = await Server.Chisel.CarveAsync(player, pos, VoxelShape.Box(0, 12, 0, 3, 15, 3), size: 4);
PharosAssert.SameVoxels(VoxelShape.Full.Except(VoxelShape.Box(0, 12, 0, 3, 15, 3)), carved.Voxels);

ChiselState restored = await Server.Chisel.AddAsync(player, pos, VoxelShape.Box(0, 12, 0, 1, 13, 1), "game:rock-granite", size: 2);
```

- `size` is 1, 2, 4 or 8. The shape must be made of whole cubes aligned to it.
- Voxels already in the wanted state are skipped.
- An add is refused before anything is sent when the block has not enough of the material left.
- A tool that breaks stops the edit, and the edits made before stay.
- Removing the last voxel removes the block.

The server's packet handler does not look at what the player holds, nor at block reinforcement, which
a real client checks before sending. The driver checks the chisel and the hammer, not reinforcement.

## Add a material

`AddMaterialAsync` takes one block from the hotbar onto the cursor and picks it in the chisel's tool
mode dialog, as a player does. The server takes the block outside creative mode, unless the chiseled
block is already full of that material. A block that is not taken goes back to its slot.

```csharp
ChiselState withBasalt = await Server.Chisel.AddMaterialAsync(player, pos, "game:rock-basalt");
await Server.Chisel.AddAsync(player, pos, VoxelShape.Box(0, 15, 0, 3, 15, 3), "game:rock-basalt");
```

## Rotate

`RotateAsync(pos, quarterTurns)` rotates the block through the game's `OnTransformed`, as a rotated
schematic does, including materials that have rotated variants. `VoxelShape.Rotate` gives the voxels
to expect. Turns are clockwise seen from above.

```csharp
ChiselState before = Server.Chisel.Read(pos);
ChiselState turned = await Server.Chisel.RotateAsync(pos, 1);
PharosAssert.SameVoxels(VoxelShape.Rotate(before.Voxels, 1), turned.Voxels);
```

`SameVoxels` compares materials only on voxels where both shapes name one, so a shape written in a
test can be compared with a shape read from a block.

## Not covered

The driver does not check how the client renders a chiseled block, and does not drive the chisel's
rotate, flip and rename tool modes, decor, or the microblock commands.
