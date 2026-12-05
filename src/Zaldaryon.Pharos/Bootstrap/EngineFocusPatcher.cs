using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OpenTK.Windowing.Common;
using Vintagestory.Client.NoObf;

namespace Zaldaryon.Pharos.Bootstrap;

/// <summary>
/// Makes an engine-mode client's window count as focused.
/// </summary>
/// <remarks>
/// The game ignores the mouse while its window is not focused: the running game screen drops
/// mouse buttons, the mouse is never grabbed, so mouse look does nothing. A headless window is
/// hidden and never gets the focus, so for the platforms of engine-mode clients, and only those,
/// <c>ClientPlatformWindows.IsFocused</c> answers true.
/// </remarks>
internal static class EngineFocusPatcher
{
    private const string HarmonyId = "zaldaryon.pharos.enginefocus";
    private static readonly Harmony s_harmony = new(HarmonyId);
    private static readonly ConditionalWeakTable<ClientPlatformWindows, FocusState> s_focused = new();
    private static readonly MethodInfo s_focusChanged = typeof(ClientPlatformWindows).GetMethod(
        "window_FocusChanged", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(typeof(ClientPlatformWindows).FullName, "window_FocusChanged");
    private static readonly FieldInfo s_focusChangedDelegates = typeof(ClientPlatformWindows).GetField(
        "focusChangedDelegates", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(ClientPlatformWindows).FullName, "focusChangedDelegates");
    private static readonly object s_lock = new();
    private static bool s_patched;

    public static void Register(ClientPlatformWindows platform)
    {
        lock (s_lock)
        {
            if (!s_patched)
            {
                MethodInfo getter = typeof(ClientPlatformWindows).GetProperty(nameof(ClientPlatformWindows.IsFocused))?.GetGetMethod()
                    ?? throw new MissingMethodException(nameof(ClientPlatformWindows), "get_IsFocused");
                s_harmony.Patch(getter, prefix: new HarmonyMethod(typeof(EngineFocusPatcher), nameof(Prefix_IsFocused)));
                s_harmony.Patch(s_focusChanged, prefix: new HarmonyMethod(typeof(EngineFocusPatcher), nameof(Prefix_FocusChanged)));
                s_patched = true;
            }

            s_focused.AddOrUpdate(platform, new FocusState(isFocused: true));
        }
    }

    public static bool IsFocused(ClientPlatformWindows platform) =>
        s_focused.TryGetValue(platform, out FocusState? state) && state.IsFocused;

    public static void RaiseFocusChanged(ClientPlatformWindows platform, bool isFocused)
    {
        if (!s_focused.TryGetValue(platform, out FocusState? state))
            throw new InvalidOperationException("The engine-mode platform was not registered for virtual focus events.");

        state.IsFocused = isFocused;
        s_focusChanged.Invoke(platform, [new FocusedChangedEventArgs(isFocused)]);
    }

    private static bool Prefix_IsFocused(ClientPlatformWindows __instance, ref bool __result)
    {
        if (!s_focused.TryGetValue(__instance, out FocusState? state)) return true;

        __result = state.IsFocused;
        return false;
    }

    private static bool Prefix_FocusChanged(ClientPlatformWindows __instance, FocusedChangedEventArgs __0)
    {
        if (!s_focused.TryGetValue(__instance, out FocusState? state)) return true;

        // Vanilla reads NativeWindow.IsFocused instead of the event argument. The hidden window's
        // native focus does not change, so forward the event's logical state to registered callbacks.
        state.IsFocused = __0.IsFocused;
        if (s_focusChangedDelegates.GetValue(__instance) is List<ClientPlatformAbstract.OnFocusChanged> callbacks)
        {
            foreach (ClientPlatformAbstract.OnFocusChanged callback in callbacks.ToArray()) callback(state.IsFocused);
        }

        return false;
    }

    private sealed class FocusState(bool isFocused)
    {
        public volatile bool IsFocused = isFocused;
    }
}
