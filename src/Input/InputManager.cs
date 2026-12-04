using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace ZeEngine.Input;

/// <summary>Which kind of device <see cref="InputManager.TryCaptureBinding"/> listens to.</summary>
public enum CaptureDevice { KeyboardAndMouse, GamePad }

public class InputManager
{
    private readonly GamePadState[] _padStates = new GamePadState[4];
    private bool _vibrationEnabled = true;

    /// <summary>
    /// Gets the state information of keyboard input.
    /// </summary>
    public KeyboardInfo Keyboard { get; private set; }

    /// <summary>
    /// Gets the state information of mouse input.
    /// </summary>
    public MouseInfo Mouse { get; private set; }

    /// <summary>
    /// Gets the state information of a gamepad.
    /// </summary>
    public GamePadInfo[] GamePads { get; private set; }

    /// <summary>The touch screen (fingers, in window pixels).</summary>
    public TouchInfo Touch { get; private set; }

    /// <summary>The mouse on desktop, the first free finger on a touch screen. Use this for clicking and tapping.</summary>
    public PointerInfo Pointer { get; private set; }

    /// <summary>
    /// The game's actions ("MoveLeft", "Jump"...) and their keyboard, mouse, gamepad and touch bindings.
    /// Ask this instead of asking about keys.
    /// </summary>
    public InputMap Actions { get; private set; }

    /// <summary>On-screen stick and buttons for touch devices. Configure the layout once at startup.</summary>
    public TouchControls TouchControls { get; private set; }

    /// <summary>The player's mouse sensitivity setting. Used by <see cref="MouseLookDelta"/>.</summary>
    public float MouseSensitivity { get; set; } = 1f;

    /// <summary>The player's invert-Y setting. Used by <see cref="MouseLookDelta"/>.</summary>
    public bool InvertY { get; set; }

    /// <summary>
    /// Mouse movement this frame with the player's sensitivity and invert-Y settings applied. Use it for
    /// aiming and camera look, so those options do something.
    /// </summary>
    public Vector2 MouseLookDelta => new(
        Mouse.XDelta * MouseSensitivity,
        Mouse.YDelta * MouseSensitivity * (InvertY ? -1f : 1f));

    /// <summary>The player's rumble setting. When false, <see cref="GamePadInfo.SetVibration"/> does nothing.</summary>
    public bool VibrationEnabled
    {
        get => _vibrationEnabled;
        set
        {
            _vibrationEnabled = value;
            foreach (var pad in GamePads)
            {
                pad.VibrationEnabled = value;
                if (!value) pad.StopVibration();
            }
        }
    }

    /// <summary>
    /// Creates a new InputManager.
    /// </summary>
    public InputManager()
    {
        Keyboard = new KeyboardInfo();
        Mouse = new MouseInfo();

        GamePads = new GamePadInfo[4];
        for (int i = 0; i < 4; i++)
        {
            GamePads[i] = new GamePadInfo((PlayerIndex)i);
        }

        Touch = new TouchInfo();
        Pointer = new PointerInfo();
        Actions = new InputMap();
        TouchControls = new TouchControls();

        UiActions.Register(Actions);
    }

    /// <summary>
    /// Updates the state information for the keyboard, mouse, touch and gamepad inputs, then the actions.
    /// </summary>
    /// <param name="gameTime">A snapshot of the timing values for the current frame.</param>
    public void Update(GameTime gameTime)
    {
        Keyboard.Update();
        Mouse.Update();

        for (int i = 0; i < 4; i++)
        {
            GamePads[i].Update(gameTime);
            _padStates[i] = GamePads[i].CurrentState;
        }

        Touch.Update(Mouse);

        // Order matters: touch controls claim fingers and raise actions, then the pointer takes what is left,
        // then the actions read every device (including what the touch controls just raised).
        TouchControls.Update(Touch, Core.WindowWidth, Core.WindowHeight, Actions);
        Pointer.Update(Mouse, Touch, TouchControls.ClaimedTouchIds);
        Actions.Update(Keyboard.CurrentState, Mouse.CurrentState, _padStates);
    }

    /// <summary>
    /// Listens for the next thing the player presses, for a "press a key to rebind" prompt. Call it once per
    /// frame while waiting. Escape is never captured (the prompt should treat it as cancel), and a button that
    /// was already held when you started listening is ignored until it is released and pressed again.
    /// </summary>
    public bool TryCaptureBinding(CaptureDevice device, out InputBinding binding)
    {
        binding = default;

        if (device == CaptureDevice.KeyboardAndMouse)
        {
            foreach (Keys key in Keyboard.CurrentState.GetPressedKeys())
            {
                if (key == Keys.Escape) continue;
                if (Keyboard.PreviousState.IsKeyUp(key))
                {
                    binding = InputBinding.Key(key);
                    return true;
                }
            }

            foreach (MouseButton button in Enum.GetValues<MouseButton>())
            {
                if (Mouse.WasButtonJustPressed(button))
                {
                    binding = InputBinding.Mouse(button);
                    return true;
                }
            }

            return false;
        }

        foreach (var pad in GamePads)
        {
            if (!pad.IsConnected) continue;

            foreach (Buttons button in CapturableButtons)
            {
                if (pad.WasButtonJustPressed(button))
                {
                    binding = InputBinding.Pad(button);
                    return true;
                }
            }
        }

        return false;
    }

    // Everything except the "stick pushed in a direction" pseudo-buttons, which would fire the moment the player nudges the stick.
    private static readonly Buttons[] CapturableButtons = BuildCapturableButtons();

    private static Buttons[] BuildCapturableButtons()
    {
        var list = new List<Buttons>();
        foreach (Buttons button in Enum.GetValues<Buttons>())
        {
            string name = button.ToString();
            if (name.StartsWith("LeftThumbstick", StringComparison.Ordinal) ||
                name.StartsWith("RightThumbstick", StringComparison.Ordinal) ||
                name == "BigButton")
                continue;
            list.Add(button);
        }
        return list.ToArray();
    }
}
