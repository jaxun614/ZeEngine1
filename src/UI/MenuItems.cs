using System;
using System.Collections.Generic;
using ZeEngine.Input;

namespace ZeEngine.UI;

/// <summary>
/// One row of a <see cref="Menu"/>. Rows can hide or grey themselves out with <see cref="IsVisible"/> and
/// <see cref="IsEnabled"/>, which are checked every frame (so a row can depend on another setting).
/// The handlers return true when they changed something.
/// </summary>
public abstract class MenuItem
{
    public string Label { get; set; }

    /// <summary>When set and false, the row is greyed out and can't be selected.</summary>
    public Func<bool> IsEnabled { get; set; }

    /// <summary>When set and false, the row isn't shown at all.</summary>
    public Func<bool> IsVisible { get; set; }

    public bool Enabled => IsEnabled?.Invoke() ?? true;
    public bool Visible => IsVisible?.Invoke() ?? true;

    /// <summary>Headers are drawn but never selected.</summary>
    public virtual bool Selectable => true;

    /// <summary>Text shown at the right of the row, or null.</summary>
    public virtual string ValueText => null;

    /// <summary>For sliders: where the knob is, 0 to 1. Null for everything else.</summary>
    public virtual float? SliderFraction => null;

    /// <summary>True for rows that cycle through values; the menu draws arrows around the value.</summary>
    public virtual bool ShowsArrows => false;

    public virtual bool OnLeft() => false;
    public virtual bool OnRight() => false;

    /// <summary>Confirm key, button press or tap.</summary>
    public virtual bool OnActivate() => false;

    /// <summary>A slider dragged or tapped to a position (0 to 1).</summary>
    public virtual bool SetFraction(float fraction) => false;
}

#region Concrete menu item types

/// <summary>A section title. Not selectable.</summary>
public sealed class MenuHeader : MenuItem
{
    public MenuHeader(string label) => Label = label;
    public override bool Selectable => false;
}

/// <summary>A row that does something when chosen.</summary>
public sealed class MenuButton : MenuItem
{
    private readonly Action _pressed;

    public MenuButton(string label, Action pressed)
    {
        Label = label;
        _pressed = pressed;
    }

    public override bool OnActivate()
    {
        _pressed?.Invoke();
        return false;   // a button doesn't change a setting
    }
}

/// <summary>An on/off setting.</summary>
public sealed class MenuToggle : MenuItem
{
    private readonly Func<bool> _get;
    private readonly Action<bool> _set;

    public MenuToggle(string label, Func<bool> get, Action<bool> set)
    {
        Label = label;
        _get = get;
        _set = set;
    }

    public override string ValueText => _get() ? "On" : "Off";

    private bool Flip()
    {
        _set(!_get());
        return true;
    }

    public override bool OnLeft() => Flip();
    public override bool OnRight() => Flip();
    public override bool OnActivate() => Flip();
}

/// <summary>A number between a minimum and maximum, moved in steps or by dragging.</summary>
public sealed class MenuSlider : MenuItem
{
    private readonly float _min, _max, _step;
    private readonly Func<float> _get;
    private readonly Action<float> _set;
    private readonly Func<float, string> _format;

    /// <param name="step">How much one left/right press changes the value.</param>
    /// <param name="format">How to show the value, e.g. <c>v =&gt; $"{v * 100:0}%"</c>.</param>
    public MenuSlider(string label, float min, float max, float step, Func<float> get, Action<float> set, Func<float, string> format = null)
    {
        Label = label;
        _min = min;
        _max = max;
        _step = step;
        _get = get;
        _set = set;
        _format = format ?? (v => v.ToString("0.##"));
    }

    public override string ValueText => _format(_get());
    public override float? SliderFraction => (_get() - _min) / (_max - _min);

    private bool Change(float value)
    {
        value = Math.Clamp(value, _min, _max);

        // Snap to the step grid so repeated presses land on tidy numbers (0.1, 0.2, ...) rather than 0.30000001.
        value = _min + MathF.Round((value - _min) / _step) * _step;
        value = Math.Clamp(value, _min, _max);

        if (MathF.Abs(value - _get()) < 1e-5f) return false;
        _set(value);
        return true;
    }

    public override bool OnLeft() => Change(_get() - _step);
    public override bool OnRight() => Change(_get() + _step);
    public override bool SetFraction(float fraction) => Change(_min + Math.Clamp(fraction, 0f, 1f) * (_max - _min));
}

/// <summary>Picks one value from a list. Left/right cycles; confirm or a tap goes to the next one.</summary>
public sealed class MenuChoice<T> : MenuItem
{
    private readonly IReadOnlyList<T> _options;
    private readonly Func<T> _get;
    private readonly Action<T> _set;
    private readonly Func<T, string> _format;

    public MenuChoice(string label, IReadOnlyList<T> options, Func<T> get, Action<T> set, Func<T, string> format = null)
    {
        Label = label;
        _options = options;
        _get = get;
        _set = set;
        _format = format ?? (v => v?.ToString() ?? "");
    }

    public override bool ShowsArrows => true;

    private int CurrentIndex()
    {
        var current = _get();
        var comparer = EqualityComparer<T>.Default;
        for (int i = 0; i < _options.Count; i++)
            if (comparer.Equals(_options[i], current)) return i;
        return -1;
    }

    public override string ValueText => _format(_get());

    private bool Move(int direction)
    {
        if (_options.Count == 0) return false;

        int index = CurrentIndex();
        int next = index < 0
            ? 0
            : (index + direction + _options.Count) % _options.Count;

        _set(_options[next]);
        return true;
    }

    public override bool OnLeft() => Move(-1);
    public override bool OnRight() => Move(1);
    public override bool OnActivate() => Move(1);
}

/// <summary>
/// Shows which key (or button) an action uses and lets the player change it. Choosing the row starts
/// "press a key" mode, which the <see cref="Menu"/> handles.
/// </summary>
public sealed class MenuKeyBind : MenuItem
{
    private readonly Func<bool> _gamepadSlot;

    /// <summary>The input action this row rebinds.</summary>
    public string ActionName { get; }

    /// <summary>True while the menu is waiting for the player to press something for this row.</summary>
    public bool IsListening { get; internal set; }

    /// <summary>Which device to listen to. Re-evaluated each time, so one row can follow a "Keyboard / Gamepad" switch.</summary>
    public CaptureDevice Device => _gamepadSlot() ? CaptureDevice.GamePad : CaptureDevice.KeyboardAndMouse;

    public MenuKeyBind(string label, string actionName, Func<bool> gamepadSlot)
    {
        Label = label;
        ActionName = actionName;
        _gamepadSlot = gamepadSlot;
    }

    public override string ValueText
    {
        get
        {
            if (IsListening) return Device == CaptureDevice.GamePad ? "Press a button..." : "Press a key...";

            var binding = Core.Input.Actions[ActionName].FirstBinding(_gamepadSlot());
            return binding?.DisplayName ?? "Unbound";
        }
    }

    // Menu starts the listening; nothing to do here.
    public override bool OnActivate() => false;
}



// A menu Item that shows a regtangular box with placeholder text in it. When the user selects it, 
// they can type in text. The text is stored in a string variable that is passed in to the constructor.
public sealed class MenuTextBox : MenuItem
{
    private readonly Func<string> _get; // Function to get the current text value
    private readonly Action<string> _set; // Function to set the new text value

    // 
    public MenuTextBox(string label, Func<string> get, Action<string> set)
    {
        Label = label;
        _get = get;
        _set = set;
    }

    public override string ValueText => _get();

    public void SetText(string text) => _set(text);
}

#endregion