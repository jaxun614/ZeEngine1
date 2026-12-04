using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace ZeEngine.Input;

/// <summary>
/// The touch screen. Positions are in window pixels (use <c>Core.Screen.WindowToVirtual</c> to convert).
/// Each finger has an id that stays the same from the moment it touches until it lifts.
/// </summary>
public sealed class TouchInfo
{
    private readonly List<TouchLocation> _scratch = new();

    /// <summary>
    /// Pretend the left mouse button is a finger. Handy for trying the on-screen touch controls on a desktop
    /// without a phone. Only used when there are no real touches.
    /// </summary>
    public bool EmulateWithMouse { get; set; }

    /// <summary>This frame's touches. Each is Pressed (just landed), Moved, or Released (just lifted).</summary>
    public TouchCollection Current { get; private set; }

    /// <summary>The previous frame's touches.</summary>
    public TouchCollection Previous { get; private set; }

    /// <summary>True if the device reports a touch screen (always true on Android and iOS).</summary>
    public bool IsAvailable { get; private set; }

    /// <summary>The number of fingers in this frame's collection (includes ones that just lifted).</summary>
    public int Count => Current.Count;

    public void Update(MouseInfo mouse)
    {
        Previous = Current;

        TouchCollection real = TouchPanel.GetState();
        IsAvailable = OperatingSystemIsMobile() || real.IsConnected;

        if (real.Count > 0 || !EmulateWithMouse)
        {
            Current = real;
            return;
        }

        _scratch.Clear();
        bool down = mouse.IsButtonDown(MouseButton.Left);
        bool pressed = mouse.WasButtonJustPressed(MouseButton.Left);
        bool released = mouse.WasButtonJustReleased(MouseButton.Left);

        if (pressed || down || released)
        {
            var state = pressed ? TouchLocationState.Pressed : released ? TouchLocationState.Released : TouchLocationState.Moved;
            _scratch.Add(new TouchLocation(-1, state, new Vector2(mouse.X, mouse.Y)));
        }

        Current = new TouchCollection(_scratch.ToArray());
    }

    /// <summary>Replaces this frame's touches. Used by tests (and could drive a replay system).</summary>
    internal void SetTouches(params TouchLocation[] touches)
    {
        Previous = Current;
        Current = new TouchCollection(touches);
    }

    private static bool OperatingSystemIsMobile() => System.OperatingSystem.IsAndroid() || System.OperatingSystem.IsIOS();
}
