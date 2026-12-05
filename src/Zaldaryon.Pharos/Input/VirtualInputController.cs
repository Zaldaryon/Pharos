using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Zaldaryon.Pharos.Core;

namespace Zaldaryon.Pharos.Input;

/// <summary>
/// Deterministic virtual input controller for headless mouse and keyboard simulation.
/// Thread-safe using lock/snapshot pattern for concurrent access.
/// Input events are tick-aligned and do not leak across frame boundaries.
/// </summary>
public sealed class VirtualInputController
{
    /// <summary>The default delay before a held key begins repeating, in 60 Hz frames.</summary>
    public const int KeyRepeatDelayFrames = 30;

    /// <summary>The interval between repeated key events, in 60 Hz frames.</summary>
    public const int KeyRepeatIntervalFrames = 3;

    private readonly object _lock = new();

    // Current state
    private int _mouseX;
    private int _mouseY;
    private int _scrollDelta;
    private readonly HashSet<VirtualKey> _pressedKeys = new();
    private readonly HashSet<GlKeys> _pressedGlKeys = new();
    private readonly HashSet<VirtualMouseButton> _pressedButtons = new();
    private readonly HashSet<EnumMouseButton> _pressedEngineButtons = new();
    private readonly Dictionary<int, VirtualGamepad> _gamepads = new();
    private HeadlessClient? _owner;

    /// <summary>Pharos-owned clipboard for headless Ctrl+C/Ctrl+V.</summary>
    public ClipboardDriver Clipboard { get; } = new();

    /// <summary>
    /// Where injected input goes besides this controller's own state. An engine-mode client sets
    /// it so every injected event reaches the game the way real input does; without one, the
    /// controller only records state.
    /// </summary>
    internal IVirtualInputSink? Sink { get; set; }

    internal void AttachOwner(HeadlessClient owner) => _owner = owner;

    /// <summary>
    /// Returns a GLFW-visible virtual controller at <paramref name="index"/>. The device is
    /// isolated to this engine-mode client's main thread; unregistered indices report absent
    /// there even if the host machine has a physical controller.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is outside GLFW's 0 to 15 range.</exception>
    /// <exception cref="InvalidOperationException">This input controller is not attached to a client.</exception>
    /// <exception cref="NotSupportedException">The owner is not an engine-mode client.</exception>
    public VirtualGamepad Gamepad(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, 15);
        HeadlessClient owner = EngineOwner();

        lock (_lock)
        {
            if (_gamepads.TryGetValue(index, out VirtualGamepad? existing)) return existing;

            VirtualGamepad gamepad = new(index);
            try
            {
                VirtualGamepadPatcher.Register(owner, gamepad);
                _gamepads.Add(index, gamepad);
                return gamepad;
            }
            catch
            {
                gamepad.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Injects a relative mouse movement and advances one client frame so the engine applies its
    /// current sensitivity, smoothing, inversion, and mouse-mode settings.
    /// </summary>
    /// <exception cref="InvalidOperationException">This input controller is not attached to a client.</exception>
    /// <exception cref="NotSupportedException">The owner is not an engine-mode client.</exception>
    public async Task MoveMouseAsync(int deltaX, int deltaY, CancellationToken ct = default)
    {
        HeadlessClient owner = EngineOwner();
        InjectMouseDelta(deltaX, deltaY);
        await owner.FrameAsync(ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Holds a key for the requested number of client frames. When <paramref name="repeat"/> is
    /// true, key-down and printable-character events repeat after <see cref="KeyRepeatDelayFrames"/>
    /// and every <see cref="KeyRepeatIntervalFrames"/> frames.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frames"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">This input controller is not attached to a client.</exception>
    /// <exception cref="NotSupportedException">The owner is not an engine-mode client.</exception>
    public async Task HoldKeyAsync(GlKeys key, int frames, bool repeat = false, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
        HeadlessClient owner = EngineOwner();
        InjectKey(key, pressed: true);
        try
        {
            for (int frame = 1; frame <= frames; frame++)
            {
                ct.ThrowIfCancellationRequested();
                if (repeat && frame >= KeyRepeatDelayFrames
                    && (frame - KeyRepeatDelayFrames) % KeyRepeatIntervalFrames == 0)
                {
                    SendKey(key, pressed: true);
                }

                await owner.FrameAsync(ct: ct).ConfigureAwait(false);
            }
        }
        finally
        {
            InjectKey(key, pressed: false);
        }
    }

    /// <summary>
    /// Injects a mouse move event to the specified position.
    /// </summary>
    /// <param name="x">Target X coordinate.</param>
    /// <param name="y">Target Y coordinate.</param>
    public void InjectMouseMove(int x, int y)
    {
        int deltaX, deltaY;
        lock (_lock)
        {
            deltaX = x - _mouseX;
            deltaY = y - _mouseY;
            _mouseX = x;
            _mouseY = y;
        }

        Sink?.MouseMove(x, y, deltaX, deltaY);
    }

    /// <summary>
    /// Moves the mouse by a relative amount, the way a grabbed mouse turns the camera in game.
    /// </summary>
    /// <param name="deltaX">Horizontal movement in pixels; positive turns right.</param>
    /// <param name="deltaY">Vertical movement in pixels; positive looks down.</param>
    public void InjectMouseDelta(int deltaX, int deltaY)
    {
        int x, y;
        lock (_lock)
        {
            x = _mouseX;
            y = _mouseY;
        }

        Sink?.MouseMove(x, y, deltaX, deltaY);
    }

    /// <summary>
    /// Injects a mouse button press or release event.
    /// </summary>
    /// <param name="button">The mouse button.</param>
    /// <param name="pressed">True to press, false to release.</param>
    public void InjectMouseButton(VirtualMouseButton button, bool pressed)
    {
        lock (_lock)
        {
            if (pressed)
            {
                _pressedButtons.Add(button);
                _pressedEngineButtons.Add(ToEngineButton(button));
            }
            else
            {
                _pressedButtons.Remove(button);
                _pressedEngineButtons.Remove(ToEngineButton(button));
            }
        }

        (int x, int y) = GetMousePosition();
        Sink?.MouseButton(ToEngineButton(button), pressed, x, y, Modifiers());
    }

    /// <summary>
    /// Injects a press or release of any mouse button the engine knows, the side buttons included.
    /// Held Shift, Ctrl and Alt keys go with it, as for a real click.
    /// </summary>
    /// <param name="button">The engine's mouse button.</param>
    /// <param name="pressed">True to press, false to release.</param>
    public void InjectMouseButton(EnumMouseButton button, bool pressed)
    {
        VirtualMouseButton? virtualButton = button switch
        {
            EnumMouseButton.Left => VirtualMouseButton.Left,
            EnumMouseButton.Middle => VirtualMouseButton.Middle,
            EnumMouseButton.Right => VirtualMouseButton.Right,
            _ => null,
        };

        if (virtualButton is { } tracked)
        {
            InjectMouseButton(tracked, pressed);
            return;
        }

        lock (_lock)
        {
            if (pressed) _pressedEngineButtons.Add(button);
            else _pressedEngineButtons.Remove(button);
        }

        (int x, int y) = GetMousePosition();
        Sink?.MouseButton(button, pressed, x, y, Modifiers());
    }

    // The engine's modifier bits on a mouse event: 1 Shift, 2 Ctrl, 4 Alt.
    private int Modifiers()
    {
        (bool shift, bool ctrl, bool alt) = HeldModifiers();
        return (shift ? 1 : 0) | (ctrl ? 2 : 0) | (alt ? 4 : 0);
    }

    private (bool Shift, bool Ctrl, bool Alt) HeldModifiers(GlKeys? except = null)
    {
        lock (_lock)
        {
            bool Held(GlKeys key) => key != except && _pressedGlKeys.Contains(key);
            return (
                (_pressedKeys.Contains(VirtualKey.Shift) && except is not (GlKeys.LShift or GlKeys.RShift)) || Held(GlKeys.LShift) || Held(GlKeys.RShift),
                (_pressedKeys.Contains(VirtualKey.Control) && except is not (GlKeys.LControl or GlKeys.RControl)) || Held(GlKeys.LControl) || Held(GlKeys.RControl),
                (_pressedKeys.Contains(VirtualKey.Alt) && except is not (GlKeys.LAlt or GlKeys.RAlt)) || Held(GlKeys.LAlt) || Held(GlKeys.RAlt));
        }
    }

    /// <summary>
    /// Moves the mouse to (<paramref name="x"/>, <paramref name="y"/>) and presses and releases
    /// <paramref name="button"/> there.
    /// </summary>
    public void Click(int x, int y, VirtualMouseButton button = VirtualMouseButton.Left)
    {
        InjectMouseMove(x, y);
        InjectMouseButton(button, pressed: true);
        InjectMouseButton(button, pressed: false);
    }

    /// <summary>
    /// Injects a keyboard key press or release event.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="pressed">True to press, false to release.</param>
    public void InjectKey(VirtualKey key, bool pressed)
    {
        lock (_lock)
        {
            if (pressed)
            {
                _pressedKeys.Add(key);
            }
            else
            {
                _pressedKeys.Remove(key);
            }
        }

        SendKey(ToGlKey(key), pressed);
    }

    /// <summary>
    /// Injects a press or release of any key, by its engine key code.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="pressed">True to press, false to release.</param>
    public void InjectKey(GlKeys key, bool pressed)
    {
        lock (_lock)
        {
            if (pressed) _pressedGlKeys.Add(key);
            else _pressedGlKeys.Remove(key);
        }

        SendKey(key, pressed);
    }

    /// <summary>
    /// Presses and releases <paramref name="key"/>.
    /// </summary>
    public void PressKey(GlKeys key)
    {
        InjectKey(key, pressed: true);
        InjectKey(key, pressed: false);
    }

    /// <summary>
    /// Types <paramref name="text"/> as text input into whatever has the keyboard focus, a chat line
    /// or a text field. <see cref="TextInputMode.PerCodePoint"/> sends one key press per code unit,
    /// as a keyboard does; <see cref="TextInputMode.ImeCommit"/> commits the whole string at once,
    /// as an input method does.
    /// </summary>
    public void TypeText(string text, TextInputMode mode = TextInputMode.PerCodePoint)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (mode == TextInputMode.ImeCommit)
        {
            foreach (char c in text)
            {
                Sink?.KeyPress(c);
            }
            return;
        }

        foreach (char c in text)
        {
            Sink?.KeyPress(c);
        }
    }

    /// <summary>
    /// Checks if the specified key is currently pressed.
    /// </summary>
    public bool IsKeyDown(GlKeys key)
    {
        lock (_lock)
        {
            return _pressedGlKeys.Contains(key);
        }
    }

    private void SendKey(GlKeys key, bool pressed)
    {
        IVirtualInputSink? sink = Sink;
        if (sink == null) return;

        // A modifier key's own press does not count as that modifier being held, as on a real
        // keyboard: Ctrl then LShift is a press of LShift with Ctrl held, not with Shift.
        (bool shift, bool ctrl, bool alt) = HeldModifiers(except: key);

        if (pressed)
        {
            sink.KeyDown(key, shift, ctrl, alt);

            // A real keyboard reports a printable key twice: as the key going down, and as the
            // character it types. Hotkeys use the first, text fields the second, and the game
            // relies on both arriving: the chat hotkey swallows the character of its own key.
            if (!ctrl && !alt && ToCharacter(key, shift) is char character)
            {
                sink.KeyPress(character);
            }
        }
        else
        {
            sink.KeyUp(key, shift, ctrl, alt);
        }
    }

    internal static char? ToCharacter(GlKeys key, bool shift)
    {
        if (key >= GlKeys.A && key <= GlKeys.Z)
        {
            char letter = (char)('a' + (key - GlKeys.A));
            return shift ? char.ToUpperInvariant(letter) : letter;
        }

        if (key >= GlKeys.Number0 && key <= GlKeys.Number9 && !shift)
        {
            return (char)('0' + (key - GlKeys.Number0));
        }

        return key == GlKeys.Space ? ' ' : null;
    }

    private static GlKeys ToGlKey(VirtualKey key) => key switch
    {
        VirtualKey.W => GlKeys.W,
        VirtualKey.A => GlKeys.A,
        VirtualKey.S => GlKeys.S,
        VirtualKey.D => GlKeys.D,
        VirtualKey.Space => GlKeys.Space,
        VirtualKey.Shift => GlKeys.LShift,
        VirtualKey.Control => GlKeys.LControl,
        VirtualKey.Alt => GlKeys.LAlt,
        VirtualKey.E => GlKeys.E,
        VirtualKey.F => GlKeys.F,
        VirtualKey.Tab => GlKeys.Tab,
        VirtualKey.Escape => GlKeys.Escape,
        VirtualKey.Enter => GlKeys.Enter,
        _ => GlKeys.Unknown,
    };

    private static EnumMouseButton ToEngineButton(VirtualMouseButton button) => button switch
    {
        VirtualMouseButton.Right => EnumMouseButton.Right,
        VirtualMouseButton.Middle => EnumMouseButton.Middle,
        _ => EnumMouseButton.Left,
    };

    /// <summary>
    /// Injects a scroll wheel event.
    /// </summary>
    /// <param name="delta">Scroll delta (positive = up, negative = down).</param>
    public void InjectScroll(int delta)
    {
        lock (_lock)
        {
            _scrollDelta += delta;
        }

        Sink?.MouseWheel(delta);
    }

    /// <summary>
    /// Gets the current mouse position as a tuple.
    /// </summary>
    /// <returns>Tuple of (X, Y) coordinates.</returns>
    public (int X, int Y) GetMousePosition()
    {
        lock (_lock)
        {
            return (_mouseX, _mouseY);
        }
    }

    /// <summary>
    /// Checks if the specified key is currently pressed.
    /// </summary>
    /// <param name="key">The key to check.</param>
    /// <returns>True if the key is held down.</returns>
    public bool IsKeyDown(VirtualKey key)
    {
        lock (_lock)
        {
            return _pressedKeys.Contains(key);
        }
    }

    /// <summary>
    /// Checks if the specified mouse button is currently pressed.
    /// </summary>
    /// <param name="button">The button to check.</param>
    /// <returns>True if the button is held down.</returns>
    public bool IsMouseButtonDown(VirtualMouseButton button)
    {
        lock (_lock)
        {
            return _pressedButtons.Contains(button);
        }
    }

    /// <summary>
    /// Gets all currently pressed mouse buttons.
    /// </summary>
    /// <returns>Read-only list of active mouse buttons.</returns>
    public IReadOnlyList<VirtualMouseButton> GetActiveButtons()
    {
        lock (_lock)
        {
            return _pressedButtons.Count == 0
                ? Array.Empty<VirtualMouseButton>()
                : _pressedButtons.ToArray();
        }
    }

    /// <summary>
    /// Gets all currently pressed keys.
    /// </summary>
    /// <returns>Read-only list of active keys.</returns>
    public IReadOnlyList<VirtualKey> GetActiveKeys()
    {
        lock (_lock)
        {
            return _pressedKeys.Count == 0
                ? Array.Empty<VirtualKey>()
                : _pressedKeys.ToArray();
        }
    }

    /// <summary>
    /// Gets the accumulated scroll delta since last reset.
    /// </summary>
    /// <returns>Scroll delta value.</returns>
    public int GetScrollDelta()
    {
        lock (_lock)
        {
            return _scrollDelta;
        }
    }

    /// <summary>
    /// Captures an immutable snapshot of the current input state.
    /// Thread-safe and deterministic.
    /// </summary>
    /// <returns>Immutable input snapshot.</returns>
    public InputSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new InputSnapshot(
                _mouseX,
                _mouseY,
                _pressedKeys.Count == 0 ? Array.Empty<VirtualKey>() : _pressedKeys.ToArray(),
                _pressedButtons.Count == 0 ? Array.Empty<VirtualMouseButton>() : _pressedButtons.ToArray(),
                _scrollDelta);
        }
    }

    /// <summary>
    /// Resets the scroll delta accumulator to zero.
    /// Call after processing scroll input each frame.
    /// </summary>
    public void ResetScrollDelta()
    {
        lock (_lock)
        {
            _scrollDelta = 0;
        }
    }

    /// <summary>
    /// Releases all pressed keys and mouse buttons, resets mouse position and scroll.
    /// </summary>
    public void Reset()
    {
        ReleaseHeldInput();
        lock (_lock)
        {
            _mouseX = 0;
            _mouseY = 0;
            _scrollDelta = 0;
            _pressedKeys.Clear();
            _pressedGlKeys.Clear();
            _pressedButtons.Clear();
            _pressedEngineButtons.Clear();
        }
    }

    /// <summary>Releases held keyboard and mouse state, as the platform does when its window loses focus.</summary>
    internal void ReleaseHeldInput()
    {
        GlKeys[] keys;
        EnumMouseButton[] buttons;
        int x;
        int y;
        lock (_lock)
        {
            keys = _pressedGlKeys
                .Concat(_pressedKeys.Select(ToGlKey))
                .Where(key => key != GlKeys.Unknown)
                .Distinct()
                .OrderBy(key => key)
                .ToArray();
            buttons = _pressedEngineButtons.ToArray();
            x = _mouseX;
            y = _mouseY;
            _pressedKeys.Clear();
            _pressedGlKeys.Clear();
            _pressedButtons.Clear();
            _pressedEngineButtons.Clear();
            _scrollDelta = 0;
        }

        IVirtualInputSink? sink = Sink;
        if (sink == null) return;
        foreach (GlKeys key in keys) sink.KeyUp(key, shift: false, ctrl: false, alt: false);
        foreach (EnumMouseButton button in buttons) sink.MouseButton(button, pressed: false, x, y, modifiers: 0);
    }

    internal void DisposeOnClientThread()
    {
        bool hadGamepads;
        try
        {
            ReleaseHeldInput();
        }
        finally
        {
            lock (_lock)
            {
                _mouseX = 0;
                _mouseY = 0;
                _scrollDelta = 0;
                hadGamepads = _gamepads.Count > 0;
                foreach (VirtualGamepad gamepad in _gamepads.Values) gamepad.Dispose();
                _gamepads.Clear();
            }

            if (hadGamepads) VirtualGamepadPatcher.UnregisterCurrentThread();
        }
    }

    private HeadlessClient EngineOwner()
    {
        HeadlessClient owner = _owner ?? throw new InvalidOperationException("This input controller is not attached to a client.");
        ObjectDisposedException.ThrowIf(owner.IsDisposed, owner);
        if (!owner.IsEngineMode) throw new NotSupportedException("Frame-driven mouse and key input and virtual gamepads require an engine-mode client.");
        return owner;
    }
}
