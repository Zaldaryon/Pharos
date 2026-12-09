using System.Globalization;
using OpenTK.Windowing.GraphicsLibraryFramework;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace Zaldaryon.Pharos.Core;

/// <summary>
/// Reads and changes a headless client's settings while it runs, as the settings menu does.
/// </summary>
/// <remarks>
/// Settings are process-wide in the game, like the rest of <c>clientsettings.json</c>. Changing
/// one notifies the systems that watch it: view distance reloads chunks, the GUI scale relayouts
/// the dialogs, and so on. When a graphics setting changes, the frame buffers are rebuilt and the
/// shaders reloaded, as the graphics menu does. <see cref="Apply"/> returns a handle that puts the
/// previous values back, so a test leaves the client as it found it.
/// </remarks>
public sealed class ClientSettingsDriver
{
    // Settings the shaders or frame buffers are built from.
    private static readonly HashSet<string> s_graphicsSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        "smoothShadows", "fxaa", "ssaoquality", "wavingStuff", "liquidFoamAndShinyEffect", "bloom",
        "godRays", "shadowMapQuality", "ssaa", "maxDynamicLights", "hdrMode", "instancedGrass", "transparentRenderPass",
    };

    private readonly HeadlessClient _client;
    private readonly List<RestoreHandle> _restoreStack = [];

    internal ClientSettingsDriver(HeadlessClient client)
    {
        _client = client;
    }

    /// <summary>The value of the setting <paramref name="key"/>, or null when the game has no such setting.</summary>
    [TimeDomain(TimeDomain.None)]
    public object? Get(string key) => _client.RunOnClientThread(() => Read(key));

    /// <summary>Changes the setting <paramref name="key"/>.</summary>
    /// <exception cref="ArgumentException">The value cannot be converted to the setting's type.</exception>
    [TimeDomain(TimeDomain.None)]
    public void Set(string key, object value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _client.RunOnClientThread(() => Write(new Dictionary<string, object?> { [key] = value }));
    }

    /// <summary>Changes a setting and advances the client or loopback frames needed for its effects to run.</summary>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task SetAsync(string key, object value, CancellationToken ct = default)
    {
        // Drain any setting update queued during scenario setup before issuing this one. In a
        // loopback session, the server can still be sending the previous view distance at join.
        await _client.StepAsync(ct).ConfigureAwait(false);
        Set(key, value);
        await _client.StepAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Uses one of the game's three color presets until the returned handle is disposed. The
    /// preset IDs are 1, 2, and 3; the game does not expose semantic names for them.
    /// </summary>
    [TimeDomain(TimeDomain.Ticks)]
    public async Task<IAsyncDisposable> UseColorPresetAsync(int presetId, CancellationToken ct = default)
    {
        if (presetId is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(presetId), "The game supports color preset IDs 1, 2, and 3.");

        IDisposable restore = Apply(ClientSettingsProfile.Of($"color preset {presetId}", ("guiColorsPreset", presetId)));
        try
        {
            await _client.StepAsync(ct).ConfigureAwait(false);
            return new AsyncRestore(_client, restore);
        }
        catch (Exception applyException)
        {
            try
            {
                restore.Dispose();
            }
            catch (Exception restoreException)
            {
                throw new AggregateException("Applying a color preset failed, and its previous setting could not be restored.", applyException, restoreException);
            }

            throw;
        }
    }

    /// <summary>
    /// Changes every setting in <paramref name="profile"/>. Dispose the result to put the previous
    /// values back. Dispose handles in reverse application order; an out-of-order restore throws
    /// and leaves the handle active so it can be disposed after the more recent handles.
    /// </summary>
    [TimeDomain(TimeDomain.None)]
    public IDisposable Apply(ClientSettingsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        RestoreHandle snapshot = _client.RunOnClientThread(() =>
        {
            Dictionary<string, object?> before = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Type> added = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string key, object value) in profile.Values)
            {
                Type? type = ClientSettings.Inst.GetSettingType(key);
                before.Add(key, Read(key));
                if (value != null)
                {
                    Type writeType = type ?? value.GetType();
                    if (!Supported(writeType)) throw new ArgumentException($"Setting '{key}' has an unsupported type {writeType.Name}.", nameof(profile));
                    if (type == null) added.Add(key, writeType);
                }
            }

            try
            {
                Write(profile.Values.ToDictionary(v => v.Key, v => (object?)v.Value, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception applyException)
            {
                try
                {
                    RestoreSnapshot(before, added);
                }
                catch (Exception restoreException)
                {
                    throw new AggregateException("Applying the client settings profile failed, and its partial changes could not be fully restored.", applyException, restoreException);
                }

                throw;
            }

            RestoreHandle restore = new(this, before, added);
            _restoreStack.Add(restore);
            return restore;
        });
        return snapshot;
    }

    private static object? Read(string key)
    {
        ClientSettings settings = ClientSettings.Inst;
        if (key.Equals("directMouseMode", StringComparison.OrdinalIgnoreCase)) return ClientSettings.DirectMouseMode;

        Type? type = settings.GetSettingType(key);
        if (type == typeof(int)) return settings.GetIntSetting(key);
        if (type == typeof(float)) return settings.GetFloatSetting(key);
        if (type == typeof(bool)) return settings.GetBoolSetting(key);
        if (type == typeof(string)) return settings.GetStringSetting(key);
        return null;
    }

    private static bool Supported(Type type) =>
        type == typeof(int) || type == typeof(float) || type == typeof(bool) || type == typeof(string);

    private void Write(IReadOnlyDictionary<string, object?> values)
    {
        ClientSettings settings = ClientSettings.Inst;
        bool graphics = false;
        bool colorPreset = false;
        bool directMouseMode = false;

        ShaderRegistry.SupressShaderAndBufferReloads = true;
        try
        {
            foreach ((string key, object? value) in values)
            {
                if (value == null) continue;

                Type type = settings.GetSettingType(key) ?? value.GetType();
                try
                {
                    if (type == typeof(int)) Set((SettingsClass<int>)settings.Int, key, Convert.ToInt32(value, CultureInfo.InvariantCulture));
                    else if (type == typeof(float)) Set((SettingsClass<float>)settings.Float, key, Convert.ToSingle(value, CultureInfo.InvariantCulture));
                    else if (type == typeof(bool)) Set((SettingsClass<bool>)settings.Bool, key, Convert.ToBoolean(value, CultureInfo.InvariantCulture));
                    else if (type == typeof(string)) Set((SettingsClass<string>)settings.String, key, Convert.ToString(value, CultureInfo.InvariantCulture)!);
                    else throw new ArgumentException($"Setting '{key}' has an unsupported type {type.Name}.");
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    throw new ArgumentException($"Setting '{key}' is {type.Name}; '{value}' does not convert to it.", ex);
                }

                graphics |= s_graphicsSettings.Contains(key);
                colorPreset |= key.Equals("guiColorsPreset", StringComparison.OrdinalIgnoreCase);
                directMouseMode |= key.Equals("directMouseMode", StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            ShaderRegistry.SupressShaderAndBufferReloads = false;
            if (colorPreset) _client.Client.api.ColorPreset.OnUpdateSetting();
        }

        if (directMouseMode && _client.IsEngineMode && GLFW.RawMouseMotionSupported())
        {
            _client.Platform.SetDirectMouseMode(ClientSettings.DirectMouseMode);
        }

        if (graphics && _client.IsEngineMode)
        {
            ScreenManager.Platform.RebuildFrameBuffers();
            ShaderRegistry.ReloadShaders();
            _client.Client.eventManager?.TriggerReloadShaders();
        }
    }

    private static void RemoveNewSetting(string key, Type type)
    {
        ClientSettings settings = ClientSettings.Inst;
        if (type == typeof(int)) Remove((SettingsClass<int>)settings.Int, key);
        else if (type == typeof(float)) Remove((SettingsClass<float>)settings.Float, key);
        else if (type == typeof(bool)) Remove((SettingsClass<bool>)settings.Bool, key);
        else if (type == typeof(string)) Remove((SettingsClass<string>)settings.String, key);
    }

    private static void Set<T>(SettingsClass<T> settings, string key, T value) =>
        settings.Set(key, value, shouldTriggerWatchers: true);

    private static void Remove<T>(SettingsClass<T> settings, string key)
    {
        if (!settings.values.ContainsKey(key)) return;

        // Notify setting watchers of the default before removing a key that did not exist when
        // Apply began. The default remains what reads return after the entry is gone.
        settings.Set(key, settings.defaultValue, shouldTriggerWatchers: true);
        settings.values.Remove(key);
    }

    private void RestoreSnapshot(Dictionary<string, object?> previous, Dictionary<string, Type> added)
    {
        try
        {
            Write(previous);
        }
        finally
        {
            foreach ((string key, Type type) in added) RemoveNewSetting(key, type);
        }
    }

    private void Release(RestoreHandle restore)
    {
        _client.RunOnClientThread(() =>
        {
            if (_restoreStack.Count == 0 || !ReferenceEquals(_restoreStack[^1], restore))
            {
                throw new InvalidOperationException("Client settings restore handles must be disposed in reverse application order.");
            }

            RestoreSnapshot(restore.Previous, restore.Added);
            _restoreStack.RemoveAt(_restoreStack.Count - 1);
        });
    }

    private sealed class RestoreHandle(
        ClientSettingsDriver driver,
        Dictionary<string, object?> previous,
        Dictionary<string, Type> added) : IDisposable
    {
        private int _disposing;

        public Dictionary<string, object?> Previous { get; } = previous;
        public Dictionary<string, Type> Added { get; } = added;

        [TimeDomain(TimeDomain.None)]
        public void Dispose()
        {
            if (driver._client.IsDisposed || Interlocked.Exchange(ref _disposing, 1) != 0) return;
            try
            {
                driver.Release(this);
            }
            catch
            {
                Volatile.Write(ref _disposing, 0);
                throw;
            }
        }
    }

    private sealed class AsyncRestore(HeadlessClient client, IDisposable restore) : IAsyncDisposable
    {
        private bool _disposed;
        private bool _settingRestored;

        [TimeDomain(TimeDomain.Ticks)]
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            if (!_settingRestored)
            {
                restore.Dispose();
                _settingRestored = true;
            }

            if (!client.IsDisposed) await client.StepAsync(CancellationToken.None).ConfigureAwait(false);
            _disposed = true;
        }
    }
}
