using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Zaldaryon.Pharos.Server;

namespace Zaldaryon.Pharos.Assertions;

public static partial class PharosAssert
{
    private const string MultiblockPartTypeName = "Vintagestory.GameContent.BlockMultiblock";
    private const string MultiblockInteractTypeName = "Vintagestory.GameContent.IMultiBlockInteract";
    private static readonly object s_multiblockForwardGate = new();
    private static readonly Harmony s_multiblockForwardHarmony = new("zaldaryon.pharos.assert.multiblock-forwards");

    [ThreadStatic]
    private static MultiblockForwardObservation? t_multiblockForwardObservation;

    /// <summary>
    /// Asserts that a multiblock part forwards interaction-start to its control block or interaction interface.
    /// The recipient method is observed and skipped, so the assertion does not perform the controller action.
    /// </summary>
    /// <param name="host">The running server containing the multiblock part.</param>
    /// <param name="blockMultiblockPos">The position of the multiblock part clicked by the player.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> or <paramref name="blockMultiblockPos"/> is null.</exception>
    /// <exception cref="PharosAssertException">The part has no valid control block, no connected player exists, or forwarding is absent or incorrect.</exception>
    public static void MultiblockForwards(EmbeddedServerHost host, BlockPos blockMultiblockPos)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(blockMultiblockPos);

        host.RunOnGameThread(() => AssertMultiblockForwardsOnGameThread(host, blockMultiblockPos.Copy()));
    }

    private static void AssertMultiblockForwardsOnGameThread(EmbeddedServerHost host, BlockPos partPos) => host.RunOnGameThread(() =>
    {
        lock (s_multiblockForwardGate)
        {
            if (t_multiblockForwardObservation != null)
                throw new PharosAssertException("MultiblockForwards cannot be nested on the game thread.");

            IWorldAccessor world = host.Api.World;
            if (world.BlockAccessor.GetChunkAtBlockPos(partPos) == null)
                throw new PharosAssertException($"Cannot inspect multiblock part at {partPos}: its chunk is not loaded.");

            Block part = world.BlockAccessor.GetBlock(partPos);
            if (part.GetType().FullName != MultiblockPartTypeName)
                throw new PharosAssertException($"Expected a {MultiblockPartTypeName} at {partPos}, found {part.Code} ({part.GetType().FullName}).");

            Vec3i offset = (Vec3i)GameMembers.Get(part, "OffsetInv")!;
            BlockPos controlPos = partPos.AddCopy(offset);
            if (controlPos.Equals(partPos))
                throw new PharosAssertException($"The multiblock part at {partPos} has a zero control offset.");
            if (world.BlockAccessor.GetChunkAtBlockPos(controlPos) == null)
                throw new PharosAssertException($"Cannot inspect multiblock control position {controlPos}: its chunk is not loaded.");

            Block control = world.BlockAccessor.GetBlock(controlPos);
            if (control.Id == 0 || control.GetType().FullName == MultiblockPartTypeName)
                throw new PharosAssertException($"The multiblock part at {partPos} has no usable control block at {controlPos} (found {control.Code}).");

            IPlayer? player = host.AllOnlinePlayers
                .OrderBy(candidate => candidate.PlayerUID, StringComparer.Ordinal)
                .FirstOrDefault();
            if (player == null)
                throw new PharosAssertException($"Cannot test the multiblock part at {partPos}: create a connected test player first.");

            Type interactionType = AccessTools.TypeByName(MultiblockInteractTypeName)
                ?? throw new InvalidOperationException($"Vintage Story has no {MultiblockInteractTypeName} interface.");
            object? receiver = ResolveInterfaceReceiver(control, interactionType, world, controlPos);
            bool usesInterface = receiver != null;
            receiver ??= control;
            MethodInfo target = usesInterface
                ? ResolveInterfaceMethod(receiver, interactionType)
                : AccessTools.Method(control.GetType(), nameof(Block.OnBlockInteractStart), [typeof(IWorldAccessor), typeof(IPlayer), typeof(BlockSelection)])
                    ?? throw new InvalidOperationException($"The control block {control.Code} has no interaction-start method.");
            ValidateTarget(target, usesInterface);

            BlockSelection selection = new(partPos.Copy(), BlockFacing.UP, part)
            {
                HitPosition = new Vec3d(0.5, 0.5, 0.5),
            };
            MultiblockForwardObservation observation = new(
                receiver,
                world,
                player,
                partPos.Copy(),
                controlPos.Copy(),
                new Vec3i(offset.X, offset.Y, offset.Z),
                selection.Face?.Code,
                new Vec3d(selection.HitPosition.X, selection.HitPosition.Y, selection.HitPosition.Z),
                usesInterface);

            HarmonyMethod prefix = new(typeof(PharosAssert), nameof(ObserveMultiblockForward))
            {
                priority = Priority.First,
            };
            bool patched = false;
            t_multiblockForwardObservation = observation;
            try
            {
                s_multiblockForwardHarmony.Patch(target, prefix: prefix);
                patched = true;
                _ = part.OnBlockInteractStart(world, player, selection);
            }
            catch (Exception ex)
            {
                throw new PharosAssertException(
                    $"Calling the multiblock part at {partPos} failed before forwarding to {control.Code} at {controlPos}: {ex.GetType().Name}: {ex.Message}",
                    ex);
            }
            finally
            {
                t_multiblockForwardObservation = null;
                if (patched)
                    s_multiblockForwardHarmony.Unpatch(target, HarmonyPatchType.All, s_multiblockForwardHarmony.Id);
            }

            if (observation.Calls != 1)
            {
                throw new PharosAssertException(
                    $"Expected one interaction-start call from multiblock part {part.Code} at {partPos} to " +
                    $"{control.Code} at {controlPos}, observed {observation.Calls}.");
            }

            if (observation.Mismatch != null)
            {
                throw new PharosAssertException(
                    $"Multiblock part {part.Code} at {partPos} forwarded interaction-start to {control.Code} at {controlPos} " +
                    $"with incorrect arguments: {observation.Mismatch}.");
            }
        }
    });

    private static object? ResolveInterfaceReceiver(Block control, Type interfaceType, IWorldAccessor world, BlockPos controlPos)
    {
        if (interfaceType.IsInstanceOfType(control)) return control;

        MethodInfo getInterface = typeof(Block).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(method => method.Name == "GetInterface" && method.IsGenericMethodDefinition
                && method.GetParameters() is [ParameterInfo worldParameter, ParameterInfo positionParameter]
                && worldParameter.ParameterType == typeof(IWorldAccessor)
                && positionParameter.ParameterType == typeof(BlockPos));
        try
        {
            return getInterface.MakeGenericMethod(interfaceType).Invoke(control, [world, controlPos]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static MethodInfo ResolveInterfaceMethod(object receiver, Type interfaceType)
    {
        MethodInfo interfaceMethod = interfaceType.GetMethod("MBOnBlockInteractStart", [
            typeof(IWorldAccessor), typeof(IPlayer), typeof(BlockSelection), typeof(Vec3i),
        ]) ?? throw new InvalidOperationException($"{interfaceType.FullName} has no MBOnBlockInteractStart contract.");
        InterfaceMapping map = receiver.GetType().GetInterfaceMap(interfaceType);
        for (int index = 0; index < map.InterfaceMethods.Length; index++)
        {
            if (map.InterfaceMethods[index] == interfaceMethod)
                return map.TargetMethods[index];
        }

        throw new InvalidOperationException($"{receiver.GetType().FullName} does not implement {interfaceType.FullName}.");
    }

    private static void ValidateTarget(MethodInfo target, bool usesInterface)
    {
        ParameterInfo[] parameters = target.GetParameters();
        bool valid = target.ReturnType == typeof(bool)
            && (usesInterface
                ? parameters.Select(parameter => parameter.ParameterType).SequenceEqual([
                    typeof(IWorldAccessor), typeof(IPlayer), typeof(BlockSelection), typeof(Vec3i),
                ])
                : parameters.Select(parameter => parameter.ParameterType).SequenceEqual([
                    typeof(IWorldAccessor), typeof(IPlayer), typeof(BlockSelection),
                ]));
        if (!valid)
            throw new InvalidOperationException($"Unexpected multiblock interaction target signature: {target.DeclaringType?.FullName}.{target.Name}.");
    }

    private static bool ObserveMultiblockForward(object __instance, object[] __args, ref bool __result)
    {
        MultiblockForwardObservation? observation = t_multiblockForwardObservation;
        if (observation == null || !ReferenceEquals(observation.Receiver, __instance)) return true;

        observation.Calls++;
        observation.Mismatch = DescribeForwardMismatch(observation, __args);
        __result = false;
        return false;
    }

    private static string? DescribeForwardMismatch(MultiblockForwardObservation observation, object[] args)
    {
        int expectedCount = observation.UsesInterface ? 4 : 3;
        if (args.Length != expectedCount) return $"expected {expectedCount} arguments, received {args.Length}";
        if (!ReferenceEquals(args[0], observation.World)) return "world instance differs";
        if (!ReferenceEquals(args[1], observation.Player)) return "player instance differs";
        if (args[2] is not BlockSelection selection) return "block selection is missing";

        BlockPos expectedPosition = observation.UsesInterface ? observation.PartPos : observation.ControlPos;
        if (!SamePosition(selection.Position, expectedPosition))
            return $"selection position was {selection.Position}, expected {expectedPosition}";
        if (selection.Face?.Code != observation.FaceCode) return $"selection face was {selection.Face?.Code}, expected {observation.FaceCode}";
        if (!SameHit(selection.HitPosition, observation.HitPosition)) return "selection hit position differs";

        if (observation.UsesInterface)
        {
            if (args[3] is not Vec3i forwardedOffset) return "interface offset is missing";
            if (forwardedOffset.X != observation.Offset.X || forwardedOffset.Y != observation.Offset.Y || forwardedOffset.Z != observation.Offset.Z)
                return $"interface offset was {forwardedOffset}, expected {observation.Offset}";
            if (!SamePosition(selection.Position.AddCopy(forwardedOffset), observation.ControlPos))
                return "interface selection and offset do not resolve to the control position";
        }

        return null;
    }

    private static bool SamePosition(BlockPos? left, BlockPos? right) => left != null && right != null
        && left.X == right.X && left.Y == right.Y && left.Z == right.Z && left.dimension == right.dimension;

    private static bool SameHit(Vec3d? left, Vec3d? right) => left != null && right != null
        && left.X == right.X && left.Y == right.Y && left.Z == right.Z;

    private sealed class MultiblockForwardObservation(
        object receiver,
        IWorldAccessor world,
        IPlayer player,
        BlockPos partPos,
        BlockPos controlPos,
        Vec3i offset,
        string? faceCode,
        Vec3d hitPosition,
        bool usesInterface)
    {
        public object Receiver { get; } = receiver;
        public IWorldAccessor World { get; } = world;
        public IPlayer Player { get; } = player;
        public BlockPos PartPos { get; } = partPos;
        public BlockPos ControlPos { get; } = controlPos;
        public Vec3i Offset { get; } = offset;
        public string? FaceCode { get; } = faceCode;
        public Vec3d HitPosition { get; } = hitPosition;
        public bool UsesInterface { get; } = usesInterface;
        public int Calls { get; set; }
        public string? Mismatch { get; set; }
    }
}
