using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace ZeEngine.Input;

/// <summary>
/// A named thing the player can do ("Jump", "MoveLeft"), fed by any number of physical inputs. Game code asks
/// about the action and never about keys, so rebinding and gamepad support come for free:
///   if (Core.Input.Actions.WasPressed("Jump")) ...
/// </summary>
public sealed class InputAction
{
    private readonly List<InputBinding> _bindings = new();
    private readonly List<InputBinding> _defaults = new();
    private bool _wasDown;

    /// <summary>The id you use in code, e.g. "MoveLeft".</summary>
    public string Name { get; }

    /// <summary>The text shown in the controls menu, e.g. "Move Left".</summary>
    public string DisplayName { get; }

    /// <summary>False for actions the player can't rebind (the menu navigation actions).</summary>
    public bool Rebindable { get; set; } = true;

    public IReadOnlyList<InputBinding> Bindings => _bindings;
    public IReadOnlyList<InputBinding> Defaults => _defaults;

    /// <summary>How strongly the action is held, 0 to 1. Digital inputs give 0 or 1; sticks and triggers give everything between.</summary>
    public float Value { get; private set; }

    /// <summary>Held down this frame. Analog inputs count once they pass <see cref="Threshold"/>.</summary>
    public bool IsDown => Value >= Threshold;

    /// <summary>Went down this frame.</summary>
    public bool WasPressed { get; private set; }

    /// <summary>Came up this frame.</summary>
    public bool WasReleased { get; private set; }

    /// <summary>How far an analog input must be pushed before the action counts as down.</summary>
    public float Threshold { get; set; } = 0.5f;

    /// <summary>
    /// Strength supplied by something that isn't a binding (the on-screen touch controls). Set it each frame
    /// before <see cref="InputMap.Update"/>; it is read once and cleared.
    /// </summary>
    public float External { get; set; }

    internal InputAction(string name, string displayName, IEnumerable<InputBinding> defaults)
    {
        Name = name;
        DisplayName = displayName;
        _defaults.AddRange(defaults);
        _bindings.AddRange(_defaults);
    }

    internal void SetBindings(IEnumerable<InputBinding> bindings)
    {
        _bindings.Clear();
        _bindings.AddRange(bindings);
    }

    internal void RemoveWhere(Predicate<InputBinding> match) => _bindings.RemoveAll(match);
    internal void AddBinding(InputBinding binding) { if (!_bindings.Contains(binding)) _bindings.Add(binding); }

    /// <summary>The first binding on the keyboard/mouse (<c>gamepad: false</c>) or gamepad (<c>gamepad: true</c>), or null.</summary>
    public InputBinding? FirstBinding(bool gamepad)
    {
        foreach (var b in _bindings)
            if (b.IsGamePad == gamepad) return b;
        return null;
    }

    internal void Evaluate(KeyboardState keyboard, MouseState mouse, ReadOnlySpan<GamePadState> pads, float deadzone)
    {
        float value = Math.Clamp(External, 0f, 1f);
        External = 0f;

        foreach (var binding in _bindings)
            value = MathF.Max(value, Read(binding, keyboard, mouse, pads, deadzone));

        Value = value;

        bool down = IsDown;
        WasPressed = down && !_wasDown;
        WasReleased = !down && _wasDown;
        _wasDown = down;
    }

    private static float Read(InputBinding b, KeyboardState keyboard, MouseState mouse, ReadOnlySpan<GamePadState> pads, float deadzone)
    {
        switch (b.Kind)
        {
            case BindingKind.Key:
                return keyboard.IsKeyDown(b.KeyCode) ? 1f : 0f;

            case BindingKind.MouseButton:
                return IsMouseDown(mouse, b.MouseCode) ? 1f : 0f;

            case BindingKind.GamePadButton:
                foreach (var pad in pads)
                    if (pad.IsConnected && pad.IsButtonDown(b.PadCode)) return 1f;
                return 0f;

            default:
                float best = 0f;
                foreach (var pad in pads)
                    if (pad.IsConnected) best = MathF.Max(best, ReadAxis(pad, b.AxisCode, deadzone));
                return best;
        }
    }

    private static bool IsMouseDown(MouseState m, MouseButton button) => button switch
    {
        MouseButton.Left => m.LeftButton == ButtonState.Pressed,
        MouseButton.Middle => m.MiddleButton == ButtonState.Pressed,
        MouseButton.Right => m.RightButton == ButtonState.Pressed,
        MouseButton.XButton1 => m.XButton1 == ButtonState.Pressed,
        MouseButton.XButton2 => m.XButton2 == ButtonState.Pressed,
        _ => false,
    };

    private static float ReadAxis(GamePadState pad, PadAxis axis, float deadzone)
    {
        float v = axis switch
        {
            PadAxis.LeftStickLeft => -pad.ThumbSticks.Left.X,
            PadAxis.LeftStickRight => pad.ThumbSticks.Left.X,
            PadAxis.LeftStickUp => pad.ThumbSticks.Left.Y,      // MonoGame's stick Y is positive when pushed up
            PadAxis.LeftStickDown => -pad.ThumbSticks.Left.Y,
            PadAxis.RightStickLeft => -pad.ThumbSticks.Right.X,
            PadAxis.RightStickRight => pad.ThumbSticks.Right.X,
            PadAxis.RightStickUp => pad.ThumbSticks.Right.Y,
            PadAxis.RightStickDown => -pad.ThumbSticks.Right.Y,
            PadAxis.LeftTrigger => pad.Triggers.Left,
            _ => pad.Triggers.Right,
        };

        return ApplyDeadzone(v, deadzone);
    }

    /// <summary>Ignores small values and rescales the rest so the output still reaches 1.</summary>
    public static float ApplyDeadzone(float value, float deadzone)
    {
        if (value <= deadzone) return 0f;
        if (deadzone >= 1f) return 0f;
        return Math.Min(1f, (value - deadzone) / (1f - deadzone));
    }
}

/// <summary>
/// The set of actions in the game and the bindings that drive them. Define your actions once at startup
/// (see GameActions in MGLite.Core); the options screen reads this list to build the controls menu, and saves
/// only what the player changed.
/// </summary>
public sealed class InputMap
{
    private readonly Dictionary<string, InputAction> _byName = new(StringComparer.Ordinal);
    private readonly List<InputAction> _ordered = new();

    /// <summary>Gamepad sticks and triggers below this are ignored (0 to 0.9).</summary>
    public float GamepadDeadzone { get; set; } = 0.2f;

    /// <summary>All actions, in the order they were defined.</summary>
    public IReadOnlyList<InputAction> Actions => _ordered;

    /// <summary>Adds an action with its default bindings. Defining the same name twice returns the existing action.</summary>
    public InputAction Define(string name, string displayName, params InputBinding[] defaults)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("An action needs a name.", nameof(name));
        if (_byName.TryGetValue(name, out var existing)) return existing;

        var action = new InputAction(name, displayName, defaults);
        _byName[name] = action;
        _ordered.Add(action);
        return action;
    }

    public bool Contains(string name) => _byName.ContainsKey(name);

    /// <summary>Gets an action by name. Throws a clear error for a name that was never defined (usually a typo).</summary>
    public InputAction this[string name] =>
        _byName.TryGetValue(name, out var action)
            ? action
            : throw new KeyNotFoundException($"No input action named '{name}'. Define it with Core.Input.Actions.Define(...).");

    public bool IsDown(string name) => this[name].IsDown;
    public bool WasPressed(string name) => this[name].WasPressed;
    public bool WasReleased(string name) => this[name].WasReleased;
    public float Value(string name) => this[name].Value;

    /// <summary>
    /// Combines four actions into a direction (x: right minus left, y: down minus up, screen coordinates).
    /// The length never exceeds 1, so moving diagonally with the keyboard isn't faster; stick values stay analog.
    /// </summary>
    public Vector2 GetVector(string left, string right, string up, string down)
    {
        var v = new Vector2(Value(right) - Value(left), Value(down) - Value(up));
        float length = v.Length();
        return length > 1f ? v / length : v;
    }

    /// <summary>Reads the devices and updates every action. Core.Input calls this once per frame.</summary>
    public void Update(KeyboardState keyboard, MouseState mouse, ReadOnlySpan<GamePadState> pads)
    {
        foreach (var action in _ordered)
            action.Evaluate(keyboard, mouse, pads, GamepadDeadzone);
    }

    // ------------------------------------------------------------ Rebinding

    /// <summary>
    /// Makes <paramref name="binding"/> the one binding of <paramref name="actionName"/> for that device group
    /// (keyboard/mouse or gamepad). Other actions that used the same input in the same group lose it, so one
    /// key never triggers two things by accident.
    /// </summary>
    public void Rebind(string actionName, InputBinding binding)
    {
        var action = this[actionName];
        if (!action.Rebindable) return;

        bool gamepad = binding.IsGamePad;

        foreach (var other in _ordered)
        {
            if (other == action || !other.Rebindable) continue;
            other.RemoveWhere(b => b == binding);
        }

        action.RemoveWhere(b => b.IsGamePad == gamepad);
        action.AddBinding(binding);
    }

    /// <summary>Puts one action back to its defaults.</summary>
    public void ResetAction(string actionName)
    {
        var action = this[actionName];
        action.SetBindings(action.Defaults);
    }

    /// <summary>Puts every rebindable action back to its defaults.</summary>
    public void ResetToDefaults()
    {
        foreach (var action in _ordered)
            if (action.Rebindable) action.SetBindings(action.Defaults);
    }

    // ------------------------------------------------------------ Saving

    /// <summary>
    /// The bindings that differ from the defaults, as text, ready to store in the options file. Actions the
    /// player never touched are left out, so changing a default in a later version still reaches them.
    /// </summary>
    public Dictionary<string, string[]> ExportOverrides()
    {
        var result = new Dictionary<string, string[]>();
        foreach (var action in _ordered)
        {
            if (!action.Rebindable) continue;
            if (action.Bindings.SequenceEqual(action.Defaults)) continue;
            result[action.Name] = action.Bindings.Select(b => b.ToString()).ToArray();
        }
        return result;
    }

    /// <summary>
    /// Restores defaults and then applies saved overrides. Unknown actions and unreadable entries are skipped,
    /// so an old or edited options file can never break startup.
    /// </summary>
    public void ApplyOverrides(IReadOnlyDictionary<string, string[]> overrides)
    {
        ResetToDefaults();
        if (overrides == null) return;

        foreach (var pair in overrides)
        {
            if (!_byName.TryGetValue(pair.Key, out var action) || !action.Rebindable || pair.Value == null) continue;

            var parsed = new List<InputBinding>();
            foreach (string text in pair.Value)
                if (InputBinding.TryParse(text, out var binding)) parsed.Add(binding);

            if (parsed.Count > 0) action.SetBindings(parsed);
        }
    }
}
