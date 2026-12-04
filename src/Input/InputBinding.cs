using System;
using System.Text;
using Microsoft.Xna.Framework.Input;

namespace ZeEngine.Input;

public enum BindingKind { Key, MouseButton, GamePadButton, GamePadAxis }

/// <summary>An analog gamepad input that can drive an action: a stick pushed in one direction, or a trigger.</summary>
public enum PadAxis
{
    LeftStickLeft, LeftStickRight, LeftStickUp, LeftStickDown,
    RightStickLeft, RightStickRight, RightStickUp, RightStickDown,
    LeftTrigger, RightTrigger,
}

/// <summary>
/// One physical input: a key, a mouse button, a gamepad button, or a gamepad stick/trigger direction.
/// Bindings turn into text like "Key:W" or "Pad:A" so they can be saved in the options file.
/// </summary>
public readonly struct InputBinding : IEquatable<InputBinding>
{
    public BindingKind Kind { get; }
    private readonly int _code;

    private InputBinding(BindingKind kind, int code)
    {
        Kind = kind;
        _code = code;
    }

    public static InputBinding Key(Keys key) => new(BindingKind.Key, (int)key);
    public static InputBinding Mouse(MouseButton button) => new(BindingKind.MouseButton, (int)button);
    public static InputBinding Pad(Buttons button) => new(BindingKind.GamePadButton, (int)button);
    public static InputBinding Axis(PadAxis axis) => new(BindingKind.GamePadAxis, (int)axis);

    public Keys KeyCode => (Keys)_code;
    public MouseButton MouseCode => (MouseButton)_code;
    public Buttons PadCode => (Buttons)_code;
    public PadAxis AxisCode => (PadAxis)_code;

    /// <summary>True for gamepad buttons and axes. Keys and mouse buttons are the "keyboard and mouse" slot.</summary>
    public bool IsGamePad => Kind is BindingKind.GamePadButton or BindingKind.GamePadAxis;

    // ------------------------------------------------------------ Text form (for saving)

    public override string ToString() => Kind switch
    {
        BindingKind.Key => $"Key:{KeyCode}",
        BindingKind.MouseButton => $"Mouse:{MouseCode}",
        BindingKind.GamePadButton => $"Pad:{PadCode}",
        _ => $"Axis:{AxisCode}",
    };

    /// <summary>Reads text produced by <see cref="ToString"/>. Returns false for anything it doesn't understand.</summary>
    public static bool TryParse(string text, out InputBinding binding)
    {
        binding = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        int colon = text.IndexOf(':');
        if (colon <= 0) return false;

        string kind = text.Substring(0, colon);
        string name = text.Substring(colon + 1);

        switch (kind)
        {
            case "Key" when Enum.TryParse(name, out Keys k):
                binding = Key(k);
                return true;
            case "Mouse" when Enum.TryParse(name, out MouseButton m):
                binding = Mouse(m);
                return true;
            case "Pad" when Enum.TryParse(name, out Buttons b):
                binding = Pad(b);
                return true;
            case "Axis" when Enum.TryParse(name, out PadAxis a):
                binding = Axis(a);
                return true;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------ Display

    /// <summary>A short, readable name for menus: "W", "Left Arrow", "Left Mouse", "A", "Left Stick Up".</summary>
    public string DisplayName => Kind switch
    {
        BindingKind.Key => KeyName(KeyCode),
        BindingKind.MouseButton => MouseCode switch
        {
            MouseButton.Left => "Left Mouse",
            MouseButton.Right => "Right Mouse",
            MouseButton.Middle => "Middle Mouse",
            MouseButton.XButton1 => "Mouse 4",
            _ => "Mouse 5",
        },
        BindingKind.GamePadButton => Spaced(PadCode.ToString()),
        _ => Spaced(AxisCode.ToString()),
    };

    private static string KeyName(Keys key) => key switch
    {
        Keys.Escape => "Esc",
        Keys.LeftShift => "Left Shift",
        Keys.RightShift => "Right Shift",
        Keys.LeftControl => "Left Ctrl",
        Keys.RightControl => "Right Ctrl",
        Keys.LeftAlt => "Left Alt",
        Keys.RightAlt => "Right Alt",
        >= Keys.D0 and <= Keys.D9 => ((int)key - (int)Keys.D0).ToString(),
        _ => Spaced(key.ToString()),
    };

    // "DPadUp" -> "D Pad Up" is ugly, so keep the common acronym together: "DPad Up".
    private static string Spaced(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 4);
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            bool startsWord = i > 0 && char.IsUpper(c) && !(pascal[i - 1] == 'D' && i == 1 && c == 'P');
            if (startsWord) sb.Append(' ');
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------ Equality

    public bool Equals(InputBinding other) => Kind == other.Kind && _code == other._code;
    public override bool Equals(object obj) => obj is InputBinding other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Kind, _code);
    public static bool operator ==(InputBinding a, InputBinding b) => a.Equals(b);
    public static bool operator !=(InputBinding a, InputBinding b) => !a.Equals(b);
}
