using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input.Touch;

namespace ZeEngine.Input;

/// <summary>
/// One "pointer" that is the mouse on desktop and the first free finger on a touch screen. Menus use this so
/// they work with a click or a tap without caring which one it was.
/// Fingers that are busy with the on-screen touch controls (stick, buttons) are ignored.
/// </summary>
public sealed class PointerInfo
{
    private bool _tracking;
    private int _trackedId;

    /// <summary>Position in window pixels.</summary>
    public Vector2 Position { get; private set; }

    /// <summary>Where the pointer was last frame, in window pixels.</summary>
    public Vector2 PreviousPosition { get; private set; }

    /// <summary>How far the pointer moved since last frame, in window pixels.</summary>
    public Vector2 Delta => Position - PreviousPosition;

    /// <summary>Position in virtual-resolution pixels: what scenes should use to hit-test things they draw.</summary>
    public Vector2 VirtualPosition => Core.Screen.WindowToVirtual(Position);

    /// <summary>Movement since last frame in virtual pixels.</summary>
    public Vector2 VirtualDelta => VirtualPosition - Core.Screen.WindowToVirtual(PreviousPosition);

    /// <summary>The button is held or a finger is on the screen.</summary>
    public bool IsDown { get; private set; }

    /// <summary>The button went down or a finger landed this frame (a "click" or "tap" starts here).</summary>
    public bool WasPressed { get; private set; }

    /// <summary>The button came up or the finger lifted this frame.</summary>
    public bool WasReleased { get; private set; }

    /// <summary>True when the current pointer is a finger rather than the mouse.</summary>
    public bool IsTouch { get; private set; }

    /// <summary>Mouse wheel movement this frame (one notch is usually 120). Always 0 for touch.</summary>
    public int ScrollDelta { get; private set; }

    public void Update(MouseInfo mouse, TouchInfo touch, ICollection<int> claimedTouchIds)
    {
        PreviousPosition = Position;
        WasPressed = false;
        WasReleased = false;
        ScrollDelta = mouse.ScrollWheelDelta;

        bool releasedFromTouch = false;
        TouchLocation? found = null;

        if (_tracking)
        {
            foreach (var t in touch.Current)
            {
                if (t.Id == _trackedId && !IsClaimed(claimedTouchIds, t.Id)) { found = t; break; }
            }

            if (found == null)
            {
                // The finger disappeared without a Released event (the app lost focus, say).
                _tracking = false;
                releasedFromTouch = IsDown;
                IsDown = false;
            }
        }

        if (!_tracking)
        {
            foreach (var t in touch.Current)
            {
                if (t.State == TouchLocationState.Pressed && !IsClaimed(claimedTouchIds, t.Id))
                {
                    _tracking = true;
                    _trackedId = t.Id;
                    found = t;
                    break;
                }
            }
        }

        if (_tracking && found is TouchLocation finger)
        {
            IsTouch = true;
            Position = finger.Position;

            switch (finger.State)
            {
                case TouchLocationState.Pressed:
                    WasPressed = true;
                    IsDown = true;
                    break;
                case TouchLocationState.Released:
                    WasReleased = true;
                    IsDown = false;
                    _tracking = false;
                    break;
                default:
                    IsDown = true;
                    break;
            }
            return;
        }

        // No finger: the mouse is the pointer.
        IsTouch = false;
        Position = new Vector2(mouse.X, mouse.Y);
        IsDown = mouse.IsButtonDown(MouseButton.Left);
        WasPressed = mouse.WasButtonJustPressed(MouseButton.Left);
        WasReleased = mouse.WasButtonJustReleased(MouseButton.Left) || releasedFromTouch;
    }

    private static bool IsClaimed(ICollection<int> claimed, int id) => claimed != null && claimed.Contains(id);
}
