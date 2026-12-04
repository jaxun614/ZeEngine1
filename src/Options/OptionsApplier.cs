using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ZeEngine.Graphics;

namespace ZeEngine;

/// <summary>
/// Makes the options do something. Core hooks this up at startup, so it runs once with the saved options and
/// again whenever <see cref="OptionsService.OptionsChanged"/> fires.
///
/// What each group does:
///   Graphics  vsync, frame cap, window mode and size (desktop), pixel-perfect scaling, FPS counter
///   Audio     master/music/sfx volume
///   Controls  mouse sensitivity, invert Y, rumble, stick deadzone, touch control size and opacity, rebound keys
///   Gameplay  game speed (Core.TimeScale) and screen shake strength
/// The remaining gameplay options (difficulty, auto pickup...) are yours to read from Core.Options.
/// </summary>
public static class OptionsApplier
{
    // The window settings that were last pushed to the graphics device. Used so that changing, say, the VSync
    // option doesn't snap a window the player has resized by hand back to the saved size.
    private static bool s_hasApplied;
    private static bool s_appliedVSync;
    private static WindowMode s_appliedMode;
    private static int s_appliedWidth;
    private static int s_appliedHeight;

    public static void Apply(GameOptions o)
    {
        if (o == null) return;

        ApplyAudio(o);
        ApplyInput(o);
        ApplyGameplay(o);
        ApplyGraphics(o);
    }

    // ------------------------------------------------------------ Audio

    public static void ApplyAudio(GameOptions o)
    {
        if (Core.Audio == null) return;

        // Master scales both. (While the game is muted the controller ignores these; Core re-applies on unmute.)
        Core.Audio.SongVolume = o.MasterVolume * o.MusicVolume;
        Core.Audio.SoundEffectVolume = o.MasterVolume * o.SfxVolume;
    }

    // ------------------------------------------------------------ Input

    public static void ApplyInput(GameOptions o)
    {
        var input = Core.Input;
        if (input == null) return;

        input.MouseSensitivity = o.MouseSensitivity;
        input.InvertY = o.InvertY;
        input.VibrationEnabled = o.ControllerVibration;
        input.Actions.GamepadDeadzone = o.GamepadDeadzone;
        input.Actions.ApplyOverrides(o.Bindings);

        input.TouchControls.Opacity = o.TouchControlsOpacity;
        input.TouchControls.Scale = o.TouchControlsScale;
    }

    // ------------------------------------------------------------ Gameplay

    public static void ApplyGameplay(GameOptions o)
    {
        Core.TimeScale = o.PlayRate;
        Camera2D.ShakeMultiplier = o.ScreenShake ? o.ScreenShakeIntensity : 0f;
    }

    // ------------------------------------------------------------ Graphics

    public static void ApplyGraphics(GameOptions o)
    {
        var core = Core.Instance;
        var graphics = Core.Graphics;
        if (core == null || graphics == null) return;

        core.IsFixedTimeStep = o.FrameRateCap > 0;
        if (o.FrameRateCap > 0)
            core.TargetElapsedTime = TimeSpan.FromSeconds(1.0 / o.FrameRateCap);

        Core.Screen.PreferIntegerScaling = o.IntegerScaling;
        Core.ShowFps = o.ShowFps;

        // Window mode and size only mean something on desktop; phones are always full screen.
        bool windowChanged = !s_hasApplied
            || s_appliedMode != o.WindowMode
            || s_appliedWidth != o.ResolutionWidth
            || s_appliedHeight != o.ResolutionHeight;

        bool vsyncChanged = !s_hasApplied || s_appliedVSync != o.VSync;

        graphics.SynchronizeWithVerticalRetrace = o.VSync;

        if (!Core.IsMobile && windowChanged)
            ApplyWindow(core, graphics, o);

        s_hasApplied = true;
        s_appliedVSync = o.VSync;
        s_appliedMode = o.WindowMode;
        s_appliedWidth = o.ResolutionWidth;
        s_appliedHeight = o.ResolutionHeight;

        // ApplyChanges can reset the graphics device, so only do it when a graphics setting really changed
        // (not for every volume slider tick).
        if (vsyncChanged || (!Core.IsMobile && windowChanged))
            graphics.ApplyChanges();
    }

    private static void ApplyWindow(Core core, GraphicsDeviceManager graphics, GameOptions o)
    {
        switch (o.WindowMode)
        {
            case WindowMode.Windowed:
                graphics.IsFullScreen = false;
                core.Window.IsBorderless = false;
                graphics.PreferredBackBufferWidth = Math.Max(Core.MinWidth, o.ResolutionWidth);
                graphics.PreferredBackBufferHeight = Math.Max(Core.MinHeight, o.ResolutionHeight);
                break;

            case WindowMode.Borderless:
            {
                // Borderless fullscreen always matches the desktop, so the resolution option is ignored.
                var desktop = GraphicsAdapter.DefaultAdapter.CurrentDisplayMode;
                graphics.HardwareModeSwitch = false;
                graphics.PreferredBackBufferWidth = desktop.Width;
                graphics.PreferredBackBufferHeight = desktop.Height;
                graphics.IsFullScreen = true;
                break;
            }

            case WindowMode.Fullscreen:
                graphics.HardwareModeSwitch = true;
                graphics.PreferredBackBufferWidth = o.ResolutionWidth;
                graphics.PreferredBackBufferHeight = o.ResolutionHeight;
                graphics.IsFullScreen = true;
                break;
        }
    }

    /// <summary>
    /// Called by Core when the player drags the window to a new size, so the options screen shows the real size
    /// and later option changes don't resize the window back.
    /// </summary>
    internal static void NotifyWindowResized(int width, int height)
    {
        if (!s_hasApplied || s_appliedMode != WindowMode.Windowed) return;

        var current = OptionsService.Instance.Current;
        current.ResolutionWidth = width;
        current.ResolutionHeight = height;
        s_appliedWidth = width;
        s_appliedHeight = height;
    }

    /// <summary>
    /// The sizes the display supports (and the game can use), largest last, for a resolution picker.
    /// Always includes the current size.
    /// </summary>
    public static System.Collections.Generic.List<Point> GetResolutionChoices()
    {
        var sizes = new System.Collections.Generic.SortedSet<(int W, int H)>();

        foreach (var mode in GraphicsAdapter.DefaultAdapter.SupportedDisplayModes)
            if (mode.Width >= Core.MinWidth && mode.Height >= Core.MinHeight)
                sizes.Add((mode.Width, mode.Height));

        var current = OptionsService.Instance.Current;
        sizes.Add((current.ResolutionWidth, current.ResolutionHeight));

        var result = new System.Collections.Generic.List<Point>();
        foreach (var (w, h) in sizes) result.Add(new Point(w, h));
        return result;
    }
}
