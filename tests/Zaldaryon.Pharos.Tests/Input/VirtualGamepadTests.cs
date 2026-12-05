using OpenTK.Windowing.GraphicsLibraryFramework;
using Xunit;
using Zaldaryon.Pharos.Input;

namespace Zaldaryon.Pharos.Tests.Input;

public sealed class VirtualGamepadTests
{
    [Fact]
    public void Connect_UsesTheStandardGlfwLayout()
    {
        VirtualGamepad gamepad = new(2);
        try
        {
            gamepad.Connect(GamepadLayout.Xbox);

            (float[] axes, JoystickInputAction[] buttons) = gamepad.Snapshot();
            Assert.True(gamepad.IsConnected);
            Assert.Equal(2, gamepad.Index);
            Assert.Equal(new[] { 0f, 0f, 0f, 0f, -1f, -1f }, axes);
            Assert.All(buttons, button => Assert.Equal(JoystickInputAction.Release, button));
        }
        finally
        {
            gamepad.Dispose();
        }
    }

    [Fact]
    public void SetAxisAndButton_UpdateTheGlfwState()
    {
        VirtualGamepad gamepad = new(0);
        try
        {
            gamepad.Connect();
            gamepad.SetAxis(GamepadAxis.LeftY, -0.75f);
            gamepad.SetAxis(GamepadAxis.RightTrigger, 1f);
            gamepad.Press(GamepadButton.A);
            gamepad.Press(GamepadButton.DpadRight);

            (float[] axes, JoystickInputAction[] buttons) = gamepad.Snapshot();
            Assert.Equal(-0.75f, axes[(int)GamepadAxis.LeftY]);
            Assert.Equal(1f, axes[(int)GamepadAxis.RightTrigger]);
            Assert.Equal(JoystickInputAction.Press, buttons[(int)GamepadButton.A]);
            Assert.Equal(JoystickInputAction.Press, buttons[(int)GamepadButton.DpadRight]);

            gamepad.Release(GamepadButton.A);
            Assert.Equal(JoystickInputAction.Release, gamepad.Snapshot().Buttons[(int)GamepadButton.A]);
        }
        finally
        {
            gamepad.Dispose();
        }
    }

    [Fact]
    public void Disconnect_ClearsStateAndRequiresReconnect()
    {
        VirtualGamepad gamepad = new(0);
        try
        {
            gamepad.Connect();
            gamepad.SetAxis(GamepadAxis.LeftX, 0.5f);
            gamepad.Press(GamepadButton.B);

            gamepad.Disconnect();

            (float[] axes, JoystickInputAction[] buttons) = gamepad.Snapshot();
            Assert.False(gamepad.IsConnected);
            Assert.Equal(0f, axes[(int)GamepadAxis.LeftX]);
            Assert.Equal(-1f, axes[(int)GamepadAxis.LeftTrigger]);
            Assert.All(buttons, button => Assert.Equal(JoystickInputAction.Release, button));
            Assert.Throws<InvalidOperationException>(() => gamepad.Press(GamepadButton.A));
        }
        finally
        {
            gamepad.Dispose();
        }
    }

    [Fact]
    public void SetAxis_RejectsValuesOutsideGlfwRange()
    {
        VirtualGamepad gamepad = new(0);
        try
        {
            gamepad.Connect();

            Assert.Throws<ArgumentOutOfRangeException>(() => gamepad.SetAxis(GamepadAxis.LeftX, float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => gamepad.SetAxis(GamepadAxis.LeftX, 1.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => gamepad.SetAxis((GamepadAxis)99, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => gamepad.Press((GamepadButton)99));
            Assert.Throws<ArgumentOutOfRangeException>(() => gamepad.Connect((GamepadLayout)99));
        }
        finally
        {
            gamepad.Dispose();
        }
    }
}
