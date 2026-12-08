using System.Globalization;
using System.Reflection;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Visual;

/// <summary>Invokes the actual game screenshot hotkey and returns the path saved by vanilla.</summary>
public sealed class ScreenshotDriver
{
    private static readonly FieldInfo? s_nextScreenshotDelay = typeof(SystemScreenshot).GetField("nextScreenshotdelay", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo s_takeScreenshot = typeof(SystemScreenshot).GetField("takeScreenshot", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(SystemScreenshot).FullName, "takeScreenshot");
    private readonly HeadlessClient _client;

    internal ScreenshotDriver(HeadlessClient client) => _client = client;

    /// <summary>Runs the game's <c>screenshot</c> hotkey and returns its saved image file.</summary>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task<string> TakeAsync(bool scale = false, int maxFrames = 120, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);
        if (!_client.IsEngineMode)
            throw new InvalidOperationException("The vanilla screenshot system requires an engine-mode client.");

        using IDisposable systemScope = await VanillaCapturePatches.AcquireSystemScopeAsync(ct).ConfigureAwait(false);

        SystemScreenshot system = _client.RunOnClientThread(() =>
            _client.Client.clientSystems?.OfType<SystemScreenshot>().FirstOrDefault()
            ?? throw new InvalidOperationException("Vintage Story did not load its SystemScreenshot for this client."));
        TaskCompletionSource<string> path = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable capture = VanillaCapturePatches.CaptureScreenshotPath(_client.Platform, value => path.TrySetResult(value));
        (bool Scale, object? Cooldown, bool PendingScreenshot) previous = _client.RunOnClientThread(() =>
            (ClientSettings.ScaleScreenshot, s_nextScreenshotDelay?.GetValue(system), (bool)(s_takeScreenshot.GetValue(system) ?? false)));
        bool screenshotSaved = false;
        try
        {
            _client.RunOnClientThread(() =>
            {
                ClientSettings.ScaleScreenshot = scale;
                // The vanilla hotkey has a one-second wall-clock throttle. Clear it for this scoped
                // test call; SystemScreenshot still runs normally and sets its next deadline itself.
                if (s_nextScreenshotDelay != null)
                    s_nextScreenshotDelay.SetValue(system, Convert.ChangeType(0, s_nextScreenshotDelay.FieldType, CultureInfo.InvariantCulture));
            });

            await _client.Hotkeys.TriggerAsync("screenshot", ct).ConfigureAwait(false);
            for (int frame = 0; frame < maxFrames && !path.Task.IsCompleted; frame++)
                await _client.FrameAsync(1f / 60f, ct).ConfigureAwait(false);

            if (!path.Task.IsCompleted)
                throw new TimeoutException($"SystemScreenshot did not save an image after {maxFrames} deterministic frames.");
            string saved = await path.Task.ConfigureAwait(false);
            screenshotSaved = true;
            if (!Path.IsPathRooted(saved)) saved = Path.GetFullPath(Path.Combine(GamePaths.Screenshots, saved));
            if (!File.Exists(saved))
                throw new IOException($"SystemScreenshot reported '{saved}', but that file does not exist.");
            return saved;
        }
        finally
        {
            try
            {
                _client.RunOnClientThreadForCleanup(() =>
                {
                    ClientSettings.ScaleScreenshot = previous.Scale;
                    if (!screenshotSaved)
                    {
                        s_takeScreenshot.SetValue(system, previous.PendingScreenshot);
                        if (s_nextScreenshotDelay != null)
                            s_nextScreenshotDelay.SetValue(system, previous.Cooldown);
                    }
                });
            }
            catch (Exception) when (_client.IsDisposed)
            {
                ClientSettings.ScaleScreenshot = previous.Scale;
            }
        }
    }
}
