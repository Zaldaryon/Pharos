using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace Zaldaryon.Pharos.Visual;

/// <summary>Scoped seams around the vanilla platform calls made by the screenshot and video systems.</summary>
internal static class VanillaCapturePatches
{
    private const string HarmonyId = "zaldaryon.pharos.visual-capture";
    private static readonly object s_gate = new();
    private static readonly SemaphoreSlim s_systemScope = new(1, 1);
    private static readonly ConcurrentDictionary<ClientPlatformWindows, Func<IAviWriter>> s_writers = new();
    private static readonly ConcurrentDictionary<ClientPlatformWindows, Action<string>> s_screenshots = new();
    private static readonly ConcurrentDictionary<SystemCinematicCamera, Action> s_cameraRollSync = new();
    private static Harmony? s_harmony;

    internal static async Task<IDisposable> AcquireSystemScopeAsync(CancellationToken ct)
    {
        await s_systemScope.WaitAsync(ct).ConfigureAwait(false);
        return new Registration(() => s_systemScope.Release());
    }

    internal static IDisposable UseAviWriter(ClientPlatformWindows platform, Func<IAviWriter> factory)
    {
        EnsurePatched();
        if (!s_writers.TryAdd(platform, factory))
            throw new InvalidOperationException("This client already has an active stub video encoder.");
        return new Registration(() => s_writers.TryRemove(platform, out _));
    }

    internal static IDisposable CaptureScreenshotPath(ClientPlatformWindows platform, Action<string> received)
    {
        EnsurePatched();
        if (!s_screenshots.TryAdd(platform, received))
            throw new InvalidOperationException("This client already has an active screenshot capture.");
        return new Registration(() => s_screenshots.TryRemove(platform, out _));
    }

    internal static IDisposable SyncCameraRoll(SystemCinematicCamera system, Action synchronize)
    {
        EnsurePatched();
        if (!s_cameraRollSync.TryAdd(system, synchronize))
            throw new InvalidOperationException("This client already has an active camera roll synchronizer.");
        return new Registration(() => s_cameraRollSync.TryRemove(system, out _));
    }

    private static void EnsurePatched()
    {
        if (s_harmony != null) return;
        lock (s_gate)
        {
            if (s_harmony != null) return;
            Harmony harmony = new(HarmonyId);
            MethodInfo createAviWriter = AccessTools.Method(typeof(ClientPlatformWindows), nameof(ClientPlatformWindows.CreateAviWriter), [typeof(float), typeof(string)])
                ?? throw new MissingMethodException(typeof(ClientPlatformWindows).FullName, nameof(ClientPlatformWindows.CreateAviWriter));
            MethodInfo saveScreenshot = AccessTools.Method(typeof(ClientPlatformWindows), nameof(ClientPlatformWindows.SaveScreenshot),
                [typeof(string), typeof(string), typeof(bool), typeof(bool), typeof(string)])
                ?? throw new MissingMethodException(typeof(ClientPlatformWindows).FullName, nameof(ClientPlatformWindows.SaveScreenshot));
            MethodInfo advanceCamera = AccessTools.Method(typeof(SystemCinematicCamera), "AdvanceTo", [typeof(double)])
                ?? throw new MissingMethodException(typeof(SystemCinematicCamera).FullName, "AdvanceTo");
            harmony.Patch(createAviWriter, prefix: new HarmonyMethod(typeof(VanillaCapturePatches), nameof(PrefixCreateAviWriter)));
            harmony.Patch(saveScreenshot, postfix: new HarmonyMethod(typeof(VanillaCapturePatches), nameof(PostfixSaveScreenshot)));
            harmony.Patch(advanceCamera, postfix: new HarmonyMethod(typeof(VanillaCapturePatches), nameof(PostfixAdvanceCamera)));
            s_harmony = harmony;
        }
    }

    private static bool PrefixCreateAviWriter(ClientPlatformWindows __instance, ref IAviWriter __result)
    {
        if (!s_writers.TryGetValue(__instance, out Func<IAviWriter>? factory)) return true;
        __result = factory();
        return false;
    }

    private static void PostfixSaveScreenshot(ClientPlatformWindows __instance, string __result)
    {
        if (__result is { Length: > 0 } && s_screenshots.TryGetValue(__instance, out Action<string>? received))
            received(__result);
    }

    private static void PostfixAdvanceCamera(SystemCinematicCamera __instance)
    {
        if (s_cameraRollSync.TryGetValue(__instance, out Action? synchronize)) synchronize();
    }

    private sealed class Registration(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
