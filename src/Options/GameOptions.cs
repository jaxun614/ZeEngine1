using System;
using System.Collections.Generic;

namespace ZeEngine;

public enum WindowMode { Windowed, Fullscreen, Borderless }
public enum Difficulty { Easy, Normal, Hard }
public enum PlayerMode { God, Softcore, Mediumcore, Hardcore }

/// <summary>
/// Everything the player can change in the options screen. Saved as options.json in the game's save folder.
/// Add your own settings here; <see cref="OptionsApplier"/> turns the engine's settings into effects, and your
/// game reads the gameplay ones through <c>Core.Options</c>.
/// </summary>
public class GameOptions
{
    // ------ Graphics ------
    public int ResolutionWidth { get; set; } = 1280;
    public int ResolutionHeight { get; set; } = 720;
    public WindowMode WindowMode { get; set; } = WindowMode.Windowed;
    public bool VSync { get; set; } = true;
    public int FrameRateCap { get; set; } = 60; // 0 = uncapped

    /// <summary>Whole-number scaling of the virtual screen, so pixel art stays sharp (adds black bars).</summary>
    public bool IntegerScaling { get; set; } = false;
    public bool ShowFps { get; set; } = false;

    // ------ Audio ------
    public float MasterVolume { get; set; } = 1f;
    public float MusicVolume { get; set; } = 1f;
    public float SfxVolume { get; set; } = 1f;
    public bool MuteOnFocusLost { get; set; } = true;

    // ------ Controls ------
    public float MouseSensitivity { get; set; } = 1f;
    public bool InvertY { get; set; } = false;
    public bool ControllerVibration { get; set; } = true;
    public float GamepadDeadzone { get; set; } = 0.2f;

    /// <summary>Show the on-screen stick and buttons on touch devices.</summary>
    public bool ShowTouchControls { get; set; } = true;
    public float TouchControlsOpacity { get; set; } = 0.6f;
    public float TouchControlsScale { get; set; } = 1f;

    /// <summary>
    /// Key bindings the player changed, by action name (only the changed actions are stored). Written by
    /// <see cref="OptionsService.CaptureBindings"/>; read back by <see cref="OptionsApplier"/>.
    /// </summary>
    public Dictionary<string, string[]> Bindings { get; set; } = new();

    // ------ Gameplay ------
    // world
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;

    /// <summary>Game speed. Multiply your frame time by <c>Core.TimeScale</c> to honour it.</summary>
    public float PlayRate { get; set; } = 1f;

    // player
    public bool AutoPickup { get; set; } = true;
    public bool AutoJump { get; set; } = false;

    // visual
    public bool ScreenShake { get; set; } = true;
    public float ScreenShakeIntensity { get; set; } = 1f;
    public bool ShowDamageNumbers { get; set; } = true;
    public bool ShowHitBoxes { get; set; } = false;
    public bool ShowEntityShadow { get; set; } = true;

    // accessibility
    public bool Subtitles { get; set; } = false;

    // multiplayer
    public bool Connected { get; set; } = false;
    public bool SplitScreen { get; set; } = false;

    /// <summary>A copy that can be edited without touching the original (the bindings are copied too).</summary>
    public GameOptions Clone()
    {
        var copy = (GameOptions)MemberwiseClone();
        copy.Bindings = new Dictionary<string, string[]>();
        if (Bindings != null)
            foreach (var pair in Bindings)
                copy.Bindings[pair.Key] = pair.Value == null ? null : (string[])pair.Value.Clone();
        return copy;
    }

    /// <summary>Pulls hand-edited or old values back into a sane range so a bad options.json can't break the game.</summary>
    public void Validate()
    {
        ResolutionWidth = Math.Clamp(ResolutionWidth, 320, 16384);
        ResolutionHeight = Math.Clamp(ResolutionHeight, 240, 16384);
        if (!Enum.IsDefined(WindowMode)) WindowMode = WindowMode.Windowed;
        FrameRateCap = FrameRateCap <= 0 ? 0 : Math.Clamp(FrameRateCap, 15, 1000);

        MasterVolume = Math.Clamp(MasterVolume, 0f, 1f);
        MusicVolume = Math.Clamp(MusicVolume, 0f, 1f);
        SfxVolume = Math.Clamp(SfxVolume, 0f, 1f);

        MouseSensitivity = Math.Clamp(MouseSensitivity, 0.1f, 5f);
        GamepadDeadzone = Math.Clamp(GamepadDeadzone, 0f, 0.9f);
        TouchControlsOpacity = Math.Clamp(TouchControlsOpacity, 0.1f, 1f);
        TouchControlsScale = Math.Clamp(TouchControlsScale, 0.5f, 2f);
        Bindings ??= new Dictionary<string, string[]>();

        if (!Enum.IsDefined(Difficulty)) Difficulty = Difficulty.Normal;
        PlayRate = Math.Clamp(PlayRate, 0.25f, 3f);
        ScreenShakeIntensity = Math.Clamp(ScreenShakeIntensity, 0f, 2f);
    }
}
