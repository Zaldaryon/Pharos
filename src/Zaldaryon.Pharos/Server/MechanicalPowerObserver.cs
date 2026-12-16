using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.MathTools;

namespace Zaldaryon.Pharos.Server;

internal static class MechanicalPowerObserver
{
    private const string MechanicalNetworkTypeName = "Vintagestory.GameContent.Mechanics.MechanicalNetwork";
    private const string MechanicalPowerModTypeName = "Vintagestory.GameContent.Mechanics.MechanicalPowerMod";
    private const string MechanicalPowerNodeTypeName = "Vintagestory.GameContent.Mechanics.IMechanicalPowerNode";

    private static readonly object s_gate = new();
    private static readonly Harmony s_harmony = new("zaldaryon.pharos.mechanical-power");
    private static readonly ConditionalWeakTable<object, Tracker> s_trackers = new();
    private static readonly Dictionary<object, int> s_systemReferences = new(ReferenceEqualityComparer.Instance);
    private static MethodBase? s_original;
    private static int s_activeReferences;

    public static void Register(object mechanicalPowerMod)
    {
        ArgumentNullException.ThrowIfNull(mechanicalPowerMod);
        lock (s_gate)
        {
            EnsurePatched(mechanicalPowerMod.GetType());
            s_trackers.GetValue(mechanicalPowerMod, static _ => new Tracker());
            s_systemReferences.TryGetValue(mechanicalPowerMod, out int references);
            s_systemReferences[mechanicalPowerMod] = references + 1;
            s_activeReferences++;
        }
    }

    public static void Unregister(object mechanicalPowerMod)
    {
        lock (s_gate)
        {
            if (!s_systemReferences.TryGetValue(mechanicalPowerMod, out int references)) return;
            if (references == 1)
            {
                s_systemReferences.Remove(mechanicalPowerMod);
                s_trackers.Remove(mechanicalPowerMod);
            }
            else
            {
                s_systemReferences[mechanicalPowerMod] = references - 1;
            }

            s_activeReferences--;
            if (s_activeReferences != 0 || s_original == null) return;
            s_harmony.Unpatch(s_original, HarmonyPatchType.All, s_harmony.Id);
            s_original = null;
        }
    }

    public static void Clear(object mechanicalPowerMod)
    {
        if (s_trackers.TryGetValue(mechanicalPowerMod, out Tracker? tracker)) tracker.Clear();
    }

    public static bool TryGetSample(object mechanicalPowerMod, object network, object node, out MechanicalPowerSample sample)
    {
        sample = default;
        return s_trackers.TryGetValue(mechanicalPowerMod, out Tracker? tracker)
            && tracker.TryGet(network, node, out sample);
    }

    public static float ObserveTorque(
        float torque,
        object mechanicalPowerMod,
        object network,
        object node,
        long tick,
        float gearedRatio,
        float resistance)
    {
        if (s_trackers.TryGetValue(mechanicalPowerMod, out Tracker? tracker))
        {
            tracker.Record(network, node, new MechanicalPowerSample(tick, gearedRatio, torque, resistance));
        }

        return torque;
    }

    private static void EnsurePatched(Type powerModType)
    {
        if (!string.Equals(powerModType.FullName, MechanicalPowerModTypeName, StringComparison.Ordinal))
            throw new ArgumentException($"Expected {MechanicalPowerModTypeName}, got {powerModType.FullName}.", nameof(powerModType));

        Type networkType = AccessTools.TypeByName(MechanicalNetworkTypeName)
            ?? throw new InvalidOperationException($"Vintage Story has no {MechanicalNetworkTypeName} type.");
        Type nodeType = AccessTools.TypeByName(MechanicalPowerNodeTypeName)
            ?? throw new InvalidOperationException($"Vintage Story has no {MechanicalPowerNodeTypeName} type.");
        MethodInfo updateNetwork = AccessTools.Method(networkType, "updateNetwork", [typeof(long)])
            ?? throw new InvalidOperationException($"Vintage Story has no {MechanicalNetworkTypeName}.updateNetwork(long) method.");
        MethodInfo gearedRatio = AccessTools.PropertyGetter(nodeType, "GearedRatio")
            ?? throw new InvalidOperationException($"Vintage Story has no {MechanicalPowerNodeTypeName}.GearedRatio getter.");
        MethodInfo getTorque = AccessTools.Method(nodeType, "GetTorque", [typeof(long), typeof(float), typeof(float).MakeByRefType()])
            ?? throw new InvalidOperationException($"Vintage Story has no {MechanicalPowerNodeTypeName}.GetTorque(long, float, out float) method.");
        FieldInfo powerModField = AccessTools.Field(networkType, "mechanicalPowerMod")
            ?? throw new InvalidOperationException($"Vintage Story has no {MechanicalNetworkTypeName}.mechanicalPowerMod field.");
        if (gearedRatio.ReturnType != typeof(float) || getTorque.ReturnType != typeof(float)
            || powerModField.FieldType != powerModType)
            throw new InvalidOperationException("Vintage Story's mechanical power integration contract has an unexpected signature.");
        if (s_original != null)
        {
            if (!ReferenceEquals(s_original, updateNetwork))
                throw new InvalidOperationException("Pharos already observes a different Vintage Story mechanical network assembly.");
            return;
        }

        s_harmony.Patch(updateNetwork, transpiler: new HarmonyMethod(typeof(MechanicalPowerObserver), nameof(CaptureTorqueCalls)));
        s_original = updateNetwork;
    }

    private static IEnumerable<CodeInstruction> CaptureTorqueCalls(
        IEnumerable<CodeInstruction> instructions,
        ILGenerator generator,
        MethodBase original)
    {
        Type nodeType = AccessTools.TypeByName(MechanicalPowerNodeTypeName)!;
        MethodInfo gearedRatioGetter = AccessTools.PropertyGetter(nodeType, "GearedRatio")!;
        MethodInfo getTorque = AccessTools.Method(nodeType, "GetTorque", [typeof(long), typeof(float), typeof(float).MakeByRefType()])!;
        FieldInfo powerModField = AccessTools.Field(original.DeclaringType, "mechanicalPowerMod")!;
        List<CodeInstruction> source = instructions.ToList();
        int[] ratioCalls = source.Select((instruction, index) => (instruction, index))
            .Where(item => item.instruction.Calls(gearedRatioGetter)).Select(item => item.index).ToArray();
        int[] torqueCalls = source.Select((instruction, index) => (instruction, index))
            .Where(item => item.instruction.Calls(getTorque)).Select(item => item.index).ToArray();
        if (ratioCalls.Length != 1 || torqueCalls.Length != 1 || ratioCalls[0] >= torqueCalls[0])
        {
            throw new InvalidOperationException(
                $"Unexpected {original.DeclaringType!.FullName}.{original.Name} layout: expected one geared-ratio and one torque call in order.");
        }

        int resistanceLoad = torqueCalls[0] - 1;
        while (resistanceLoad >= ratioCalls[0] && source[resistanceLoad].opcode != OpCodes.Ldloca && source[resistanceLoad].opcode != OpCodes.Ldloca_S)
        {
            resistanceLoad--;
        }
        if (resistanceLoad < ratioCalls[0] || source[resistanceLoad].operand is not LocalBuilder resistanceLocal)
        {
            throw new InvalidOperationException(
                $"Unexpected {original.DeclaringType!.FullName}.{original.Name} layout: GetTorque has no local resistance output.");
        }

        LocalBuilder nodeLocal = generator.DeclareLocal(typeof(object));
        LocalBuilder ratioLocal = generator.DeclareLocal(typeof(float));
        LocalBuilder torqueLocal = generator.DeclareLocal(typeof(float));
        MethodInfo observer = AccessTools.Method(typeof(MechanicalPowerObserver), nameof(ObserveTorque))!;
        List<CodeInstruction> patched = [];

        for (int index = 0; index < source.Count; index++)
        {
            CodeInstruction instruction = source[index];
            if (index == ratioCalls[0])
            {
                CodeInstruction captureNode = new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                instruction.labels.Clear();
                instruction.blocks.Clear();
                patched.Add(captureNode);
                patched.Add(new CodeInstruction(OpCodes.Stloc, nodeLocal));
            }

            patched.Add(instruction);
            if (index == ratioCalls[0])
            {
                patched.Add(new CodeInstruction(OpCodes.Dup));
                patched.Add(new CodeInstruction(OpCodes.Stloc, ratioLocal));
            }

            if (index == torqueCalls[0])
            {
                CodeInstruction captureResult = new(OpCodes.Stloc, torqueLocal);
                if (index + 1 < source.Count)
                {
                    captureResult.MoveLabelsFrom(source[index + 1]).MoveBlocksFrom(source[index + 1]);
                    source[index + 1].labels.Clear();
                    source[index + 1].blocks.Clear();
                }
                patched.Add(captureResult);
                patched.Add(new CodeInstruction(OpCodes.Ldloc, torqueLocal));
                patched.Add(new CodeInstruction(OpCodes.Ldarg_0));
                patched.Add(new CodeInstruction(OpCodes.Ldfld, powerModField));
                patched.Add(new CodeInstruction(OpCodes.Ldarg_0));
                patched.Add(new CodeInstruction(OpCodes.Ldloc, nodeLocal));
                patched.Add(new CodeInstruction(OpCodes.Ldarg_1));
                patched.Add(new CodeInstruction(OpCodes.Ldloc, ratioLocal));
                patched.Add(new CodeInstruction(OpCodes.Ldloc, resistanceLocal));
                patched.Add(new CodeInstruction(OpCodes.Call, observer));
            }
        }

        return patched;
    }

    private sealed class Tracker
    {
        private ConditionalWeakTable<object, NetworkSamples> _networks = new();

        public void Record(object network, object node, MechanicalPowerSample sample)
        {
            NetworkSamples samples = _networks.GetValue(network, static _ => new NetworkSamples());
            samples.Record(node, sample);
        }

        public bool TryGet(object network, object node, out MechanicalPowerSample sample)
        {
            sample = default;
            return _networks.TryGetValue(network, out NetworkSamples? samples) && samples.TryGet(node, out sample);
        }

        public void Clear() => Interlocked.Exchange(ref _networks, new ConditionalWeakTable<object, NetworkSamples>());
    }

    private sealed class NetworkSamples
    {
        private readonly Dictionary<object, MechanicalPowerSample> _nodes = new(ReferenceEqualityComparer.Instance);

        public void Record(object node, MechanicalPowerSample sample) => _nodes[node] = sample;

        public bool TryGet(object node, out MechanicalPowerSample sample) => _nodes.TryGetValue(node, out sample);
    }
}

internal readonly record struct MechanicalPowerSample(long Tick, float GearedRatio, float Torque, float Resistance);
