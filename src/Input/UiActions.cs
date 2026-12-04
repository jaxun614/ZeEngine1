using Microsoft.Xna.Framework.Input;

namespace ZeEngine.Input;

/// <summary>
/// The actions menus use to navigate. They are separate from your gameplay actions on purpose: they are fixed
/// (the player can't rebind them away and lock themselves out of the menus) and every menu in the game, yours
/// included, can rely on them.
/// </summary>
public static class UiActions
{
    public const string Up = "UI.Up";
    public const string Down = "UI.Down";
    public const string Left = "UI.Left";
    public const string Right = "UI.Right";
    public const string Confirm = "UI.Confirm";
    public const string Cancel = "UI.Cancel";

    /// <summary>Registers the menu actions. Core.Input does this for you at startup.</summary>
    public static void Register(InputMap map)
    {
        Define(map, Up, "Menu Up", InputBinding.Key(Keys.Up), InputBinding.Key(Keys.W),
            InputBinding.Pad(Buttons.DPadUp), InputBinding.Axis(PadAxis.LeftStickUp));
        Define(map, Down, "Menu Down", InputBinding.Key(Keys.Down), InputBinding.Key(Keys.S),
            InputBinding.Pad(Buttons.DPadDown), InputBinding.Axis(PadAxis.LeftStickDown));
        Define(map, Left, "Menu Left", InputBinding.Key(Keys.Left), InputBinding.Key(Keys.A),
            InputBinding.Pad(Buttons.DPadLeft), InputBinding.Axis(PadAxis.LeftStickLeft));
        Define(map, Right, "Menu Right", InputBinding.Key(Keys.Right), InputBinding.Key(Keys.D),
            InputBinding.Pad(Buttons.DPadRight), InputBinding.Axis(PadAxis.LeftStickRight));
        Define(map, Confirm, "Confirm", InputBinding.Key(Keys.Enter), InputBinding.Key(Keys.Space),
            InputBinding.Pad(Buttons.A));
        Define(map, Cancel, "Cancel", InputBinding.Key(Keys.Escape),
            InputBinding.Pad(Buttons.B), InputBinding.Pad(Buttons.Back));
    }

    private static void Define(InputMap map, string name, string display, params InputBinding[] bindings)
        => map.Define(name, display, bindings).Rebindable = false;
}
