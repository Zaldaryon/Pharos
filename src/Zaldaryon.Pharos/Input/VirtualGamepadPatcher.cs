using System.Reflection;
using System.Collections.Concurrent;
using HarmonyLib;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Input;

/// <summary>
/// Redirects GLFW joystick queries only while they run on an engine-mode client's thread.
/// </summary>
internal static class VirtualGamepadPatcher
{
    private const string HarmonyId = "zaldaryon.pharos.virtualgamepad";
    private static readonly Harmony s_harmony = new(HarmonyId);
    private static readonly object s_gate = new();
    private static readonly ConcurrentDictionary<int, ConcurrentDictionary<int, VirtualGamepad>> s_clients = new();
    private static bool s_patched;

    public static void Register(HeadlessClient client, VirtualGamepad gamepad)
    {
        int threadId = client.RunOnClientThread(() => Environment.CurrentManagedThreadId);
        lock (s_gate)
        {
            Install();
            ConcurrentDictionary<int, VirtualGamepad> devices = s_clients.GetOrAdd(threadId, static _ => new());
            devices[gamepad.Index] = gamepad;
        }
    }

    public static void UnregisterCurrentThread()
    {
        int threadId = Environment.CurrentManagedThreadId;
        VirtualGamepad[] devices;
        lock (s_gate)
        {
            if (!s_clients.TryRemove(threadId, out ConcurrentDictionary<int, VirtualGamepad>? registered)) return;
            devices = registered.Values.ToArray();
        }

        foreach (VirtualGamepad device in devices) device.Dispose();
    }

    private static void Install()
    {
        if (s_patched) return;

        Patch(nameof(GLFW.JoystickPresent), [typeof(int)], nameof(Prefix_JoystickPresent));
        Patch(nameof(GLFW.JoystickIsGamepad), [typeof(int)], nameof(Prefix_JoystickIsGamepad));
        Patch(nameof(GLFW.GetJoystickName), [typeof(int)], nameof(Prefix_GetJoystickName));
        Patch(nameof(GLFW.GetGamepadName), [typeof(int)], nameof(Prefix_GetGamepadName));
        Patch(nameof(GLFW.GetJoystickAxesRaw), [typeof(int), typeof(int).MakePointerType()], nameof(Prefix_GetJoystickAxesRaw));
        Patch(nameof(GLFW.GetJoystickButtonsRaw), [typeof(int), typeof(int).MakePointerType()], nameof(Prefix_GetJoystickButtonsRaw));
        Patch(nameof(GLFW.GetGamepadState), [typeof(int), typeof(GamepadState).MakeByRefType()], nameof(Prefix_GetGamepadState));
        Patch(nameof(GLFW.GetGamepadStateRaw), [typeof(int), typeof(GamepadState).MakePointerType()], nameof(Prefix_GetGamepadStateRaw));
        s_patched = true;
    }

    private static void Patch(string targetName, Type[] parameters, string prefixName)
    {
        MethodInfo original = AccessTools.Method(typeof(GLFW), targetName, parameters)
            ?? throw new MissingMethodException(typeof(GLFW).FullName, targetName);
        MethodInfo prefix = typeof(VirtualGamepadPatcher).GetMethod(prefixName, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(typeof(VirtualGamepadPatcher).FullName, prefixName);
        s_harmony.Patch(original, prefix: new HarmonyMethod(prefix));
    }

    private static bool TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)
    {
        if (s_clients.TryGetValue(Environment.CurrentManagedThreadId, out ConcurrentDictionary<int, VirtualGamepad>? registered))
        {
            devices = registered;
            return true;
        }

        devices = null!;
        return false;
    }

    private static bool Prefix_JoystickPresent(int __0, ref bool __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        __result = devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.IsConnected;
        return false;
    }

    private static bool Prefix_JoystickIsGamepad(int __0, ref bool __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        __result = devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.IsConnected;
        return false;
    }

    private static bool Prefix_GetJoystickName(int __0, ref string __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        __result = devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.IsConnected
            ? "Pharos Virtual Xbox Gamepad"
            : null!;
        return false;
    }

    private static bool Prefix_GetGamepadName(int __0, ref string __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        __result = devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.IsConnected
            ? "Pharos Virtual Xbox Gamepad"
            : null!;
        return false;
    }

    private static unsafe bool Prefix_GetJoystickAxesRaw(int __0, int* __1, ref float* __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        if (devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.TryGetAxes(out float* axes, out int count))
        {
            if (__1 != null) *__1 = count;
            __result = axes;
        }
        else
        {
            if (__1 != null) *__1 = 0;
            __result = null;
        }
        return false;
    }

    private static unsafe bool Prefix_GetJoystickButtonsRaw(int __0, int* __1, ref JoystickInputAction* __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        if (devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.TryGetButtons(out JoystickInputAction* buttons, out int count))
        {
            if (__1 != null) *__1 = count;
            __result = buttons;
        }
        else
        {
            if (__1 != null) *__1 = 0;
            __result = null;
        }
        return false;
    }

    private static bool Prefix_GetGamepadState(int __0, ref GamepadState __1, ref bool __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        __result = devices.TryGetValue(__0, out VirtualGamepad? gamepad) && gamepad.TryCopyState(ref __1);
        return false;
    }

    private static unsafe bool Prefix_GetGamepadStateRaw(int __0, GamepadState* __1, ref bool __result)
    {
        if (!TryGetClientDevices(out ConcurrentDictionary<int, VirtualGamepad> devices)) return true;
        __result = __1 != null && devices.TryGetValue(__0, out VirtualGamepad? gamepad)
            && gamepad.TryCopyState(ref *__1);
        return false;
    }
}
