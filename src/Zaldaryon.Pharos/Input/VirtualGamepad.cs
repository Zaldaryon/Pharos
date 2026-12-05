using System.Runtime.InteropServices;
using OpenTK.Windowing.GraphicsLibraryFramework;

namespace Zaldaryon.Pharos.Input;

/// <summary>The standard GLFW controller layout exposed by a virtual gamepad.</summary>
public enum GamepadLayout
{
    /// <summary>The standard 15-button, 6-axis Xbox-compatible GLFW layout.</summary>
    Xbox,
}

/// <summary>The six axes in GLFW's standard gamepad state.</summary>
public enum GamepadAxis
{
    /// <summary>Left stick horizontal axis.</summary>
    LeftX,
    /// <summary>Left stick vertical axis.</summary>
    LeftY,
    /// <summary>Right stick horizontal axis.</summary>
    RightX,
    /// <summary>Right stick vertical axis.</summary>
    RightY,
    /// <summary>Left trigger axis, from -1 when released to 1 when fully pressed.</summary>
    LeftTrigger,
    /// <summary>Right trigger axis, from -1 when released to 1 when fully pressed.</summary>
    RightTrigger,
}

/// <summary>The buttons in GLFW's standard gamepad state.</summary>
public enum GamepadButton
{
    /// <summary>South face button (A on an Xbox controller).</summary>
    A,
    /// <summary>East face button (B on an Xbox controller).</summary>
    B,
    /// <summary>West face button (X on an Xbox controller).</summary>
    X,
    /// <summary>North face button (Y on an Xbox controller).</summary>
    Y,
    /// <summary>Left shoulder button.</summary>
    LeftBumper,
    /// <summary>Right shoulder button.</summary>
    RightBumper,
    /// <summary>Back or view button.</summary>
    Back,
    /// <summary>Start or menu button.</summary>
    Start,
    /// <summary>Guide button.</summary>
    Guide,
    /// <summary>Left stick button.</summary>
    LeftStick,
    /// <summary>Right stick button.</summary>
    RightStick,
    /// <summary>D-pad up.</summary>
    DpadUp,
    /// <summary>D-pad right.</summary>
    DpadRight,
    /// <summary>D-pad down.</summary>
    DpadDown,
    /// <summary>D-pad left.</summary>
    DpadLeft,
}

/// <summary>
/// A controller whose state is returned by GLFW joystick and gamepad queries on its owning
/// engine-mode client's thread.
/// </summary>
public sealed unsafe class VirtualGamepad
{
    internal const int AxisCount = 6;
    internal const int ButtonCount = 15;
    private readonly object _gate = new();
    private readonly float[] _axes = new float[AxisCount];
    private readonly JoystickInputAction[] _buttons = new JoystickInputAction[ButtonCount];
    private readonly GCHandle _axesPin;
    private readonly GCHandle _buttonsPin;
    private bool _connected;
    private bool _disposed;

    internal VirtualGamepad(int index)
    {
        Index = index;
        _axesPin = GCHandle.Alloc(_axes, GCHandleType.Pinned);
        _buttonsPin = GCHandle.Alloc(_buttons, GCHandleType.Pinned);
        ResetState();
    }

    /// <summary>The GLFW joystick index assigned to this virtual controller.</summary>
    public int Index { get; }

    /// <summary>Whether this controller currently appears connected to GLFW.</summary>
    public bool IsConnected
    {
        get
        {
            lock (_gate) return _connected;
        }
    }

    /// <summary>Connects the controller and clears any state left by a previous connection.</summary>
    public void Connect(GamepadLayout layout = GamepadLayout.Xbox)
    {
        if (layout != GamepadLayout.Xbox) throw new ArgumentOutOfRangeException(nameof(layout));
        lock (_gate)
        {
            ThrowIfDisposed();
            ResetState();
            _connected = true;
        }
    }

    /// <summary>Disconnects the controller and clears all axes and buttons.</summary>
    public void Disconnect()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _connected = false;
            ResetState();
        }
    }

    /// <summary>Sets a standard GLFW gamepad axis. Values must be finite and between -1 and 1.</summary>
    public void SetAxis(GamepadAxis axis, float value)
    {
        if (!Enum.IsDefined(axis)) throw new ArgumentOutOfRangeException(nameof(axis));
        if (!float.IsFinite(value) || value is < -1 or > 1) throw new ArgumentOutOfRangeException(nameof(value));
        lock (_gate)
        {
            ThrowIfDisconnected();
            _axes[(int)axis] = value;
        }
    }

    /// <summary>Presses a standard GLFW gamepad button.</summary>
    public void Press(GamepadButton button)
    {
        if (!Enum.IsDefined(button)) throw new ArgumentOutOfRangeException(nameof(button));
        lock (_gate)
        {
            ThrowIfDisconnected();
            _buttons[(int)button] = JoystickInputAction.Press;
        }
    }

    /// <summary>Releases a standard GLFW gamepad button.</summary>
    public void Release(GamepadButton button)
    {
        if (!Enum.IsDefined(button)) throw new ArgumentOutOfRangeException(nameof(button));
        lock (_gate)
        {
            ThrowIfDisconnected();
            _buttons[(int)button] = JoystickInputAction.Release;
        }
    }

    internal unsafe float* AxesPointer => (float*)_axesPin.AddrOfPinnedObject();
    internal unsafe JoystickInputAction* ButtonsPointer => (JoystickInputAction*)_buttonsPin.AddrOfPinnedObject();

    internal bool TryGetAxes(out float* axes, out int count)
    {
        lock (_gate)
        {
            if (_disposed || !_connected)
            {
                axes = null;
                count = 0;
                return false;
            }

            axes = AxesPointer;
            count = AxisCount;
            return true;
        }
    }

    internal bool TryGetButtons(out JoystickInputAction* buttons, out int count)
    {
        lock (_gate)
        {
            if (_disposed || !_connected)
            {
                buttons = null;
                count = 0;
                return false;
            }

            buttons = ButtonsPointer;
            count = ButtonCount;
            return true;
        }
    }

    internal unsafe bool TryCopyState(ref GamepadState state)
    {
        lock (_gate)
        {
            state = default;
            if (_disposed || !_connected) return false;

            fixed (float* axes = state.Axes)
            fixed (byte* buttons = state.Buttons)
            {
                for (int i = 0; i < AxisCount; i++) axes[i] = _axes[i];
                for (int i = 0; i < ButtonCount; i++) buttons[i] = (byte)_buttons[i];
            }

            return true;
        }
    }

    internal (float[] Axes, JoystickInputAction[] Buttons) Snapshot()
    {
        lock (_gate) return ((float[])_axes.Clone(), (JoystickInputAction[])_buttons.Clone());
    }

    private void ThrowIfDisconnected()
    {
        ThrowIfDisposed();
        if (!_connected) throw new InvalidOperationException("Connect the virtual gamepad before changing its state.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private void ResetState()
    {
        Array.Clear(_axes);
        Array.Clear(_buttons);
        _axes[(int)GamepadAxis.LeftTrigger] = -1;
        _axes[(int)GamepadAxis.RightTrigger] = -1;
    }

    internal void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _connected = false;
            _disposed = true;
            _axesPin.Free();
            _buttonsPin.Free();
        }
    }
}
