using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ZeEngine.Graphics;

/// <summary>How the fixed "design" resolution is fitted into the real window.</summary>
public enum ScreenScaleMode
{
    /// <summary>No virtual resolution. Scenes draw straight to the window at its real pixel size.</summary>
    None,

    /// <summary>Fill the whole window, even if that distorts the picture.</summary>
    Stretch,

    /// <summary>Scale as large as fits while keeping the aspect ratio. Unused window space becomes black bars.</summary>
    Fit,

    /// <summary>
    /// Like <see cref="Fit"/>, but only whole-number scales (1x, 2x, 3x...), so pixel art is never
    /// blurred or uneven. Falls back to <see cref="Fit"/> when the window is smaller than the design size.
    /// </summary>
    IntegerFit,
}

/// <summary>Where the virtual screen lands inside the window.</summary>
public readonly struct ScreenLayout
{
    /// <summary>The rectangle, in window pixels, that the virtual screen is drawn into.</summary>
    public Rectangle Destination { get; }

    /// <summary>Window pixels per virtual pixel, horizontally.</summary>
    public float ScaleX { get; }

    /// <summary>Window pixels per virtual pixel, vertically.</summary>
    public float ScaleY { get; }

    public ScreenLayout(Rectangle destination, float scaleX, float scaleY)
    {
        Destination = destination;
        ScaleX = scaleX;
        ScaleY = scaleY;
    }
}

/// <summary>
/// Lets the game be written for one fixed resolution (the design size, e.g. 480x270) no matter how big
/// the window is. Scenes draw into an off-screen target of the design size and the engine scales it to
/// the window afterwards, with black bars where the aspect ratio doesn't match.
///
/// While a scene draws, <c>GraphicsDevice.Viewport</c> and <see cref="Bounds"/> are the design size, so
/// existing drawing code "just works". Mouse and touch positions arrive in window pixels; convert them
/// with <see cref="WindowToVirtual(Point)"/> (or use <c>Core.Input.Pointer.VirtualPosition</c>).
///
/// Set it up once, usually in your game's constructor or Initialize:
///   Screen.SetDesignResolution(480, 270, ScreenScaleMode.IntegerFit);
/// </summary>
public sealed class VirtualScreen : IDisposable
{
    private RenderTarget2D _target;
    private ScreenLayout _layout;
    private int _windowWidth = 1;
    private int _windowHeight = 1;

    /// <summary>The width the game is designed for. Zero when <see cref="ScaleMode"/> is None.</summary>
    public int DesignWidth { get; private set; }

    /// <summary>The height the game is designed for. Zero when <see cref="ScaleMode"/> is None.</summary>
    public int DesignHeight { get; private set; }

    /// <summary>How the design size is fitted into the window. Defaults to None (disabled).</summary>
    public ScreenScaleMode ScaleMode { get; set; } = ScreenScaleMode.None;

    /// <summary>
    /// The player's "pixel perfect" preference (an option in the settings screen). When true, a
    /// <see cref="ScreenScaleMode.Fit"/> screen behaves like <see cref="ScreenScaleMode.IntegerFit"/>.
    /// </summary>
    public bool PreferIntegerScaling { get; set; }

    /// <summary>The colour of the bars around the picture.</summary>
    public Color LetterboxColor { get; set; } = Color.Black;

    /// <summary>True when a design resolution is set and scenes render to the off-screen target.</summary>
    public bool IsEnabled => ScaleMode != ScreenScaleMode.None && DesignWidth > 0 && DesignHeight > 0;

    /// <summary>The mode actually used, after applying <see cref="PreferIntegerScaling"/>.</summary>
    public ScreenScaleMode EffectiveScaleMode =>
        ScaleMode == ScreenScaleMode.Fit && PreferIntegerScaling ? ScreenScaleMode.IntegerFit : ScaleMode;

    /// <summary>Width of the space scenes draw in: the design width, or the window width when disabled.</summary>
    public int Width => IsEnabled ? DesignWidth : _windowWidth;

    /// <summary>Height of the space scenes draw in: the design height, or the window height when disabled.</summary>
    public int Height => IsEnabled ? DesignHeight : _windowHeight;

    /// <summary>Width and height of the space scenes draw in.</summary>
    public Point Size => new(Width, Height);

    /// <summary>The whole drawing space, starting at (0, 0). Prefer this over <c>Viewport.Bounds</c>, which is only right during Draw.</summary>
    public Rectangle Bounds => new(0, 0, Width, Height);

    /// <summary>Where the picture lands in the window, in window pixels.</summary>
    public Rectangle Destination => _layout.Destination;

    /// <summary>Window pixels per virtual pixel (the smaller of the two axes when stretched).</summary>
    public float Scale => MathF.Min(_layout.ScaleX, _layout.ScaleY);

    /// <summary>The off-screen target scenes draw into, or null when disabled. Restore it with <see cref="RestoreTarget"/>.</summary>
    public RenderTarget2D Target => IsEnabled ? _target : null;

    /// <summary>
    /// Turns the virtual resolution on. Call once at startup (constructor or Initialize).
    /// </summary>
    /// <param name="width">Design width in pixels.</param>
    /// <param name="height">Design height in pixels.</param>
    /// <param name="mode">How to fit it into the window.</param>
    public void SetDesignResolution(int width, int height, ScreenScaleMode mode = ScreenScaleMode.Fit)
    {
        if (mode == ScreenScaleMode.None)
        {
            Disable();
            return;
        }

        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Design size must be positive.");

        DesignWidth = width;
        DesignHeight = height;
        ScaleMode = mode;
        RecomputeLayout();
    }

    /// <summary>Turns the virtual resolution off; scenes draw straight to the window again.</summary>
    public void Disable()
    {
        DesignWidth = 0;
        DesignHeight = 0;
        ScaleMode = ScreenScaleMode.None;
        RecomputeLayout();
    }

    /// <summary>Tells the screen how big the window is. Core calls this every frame; it is cheap.</summary>
    public void Refresh(int windowWidth, int windowHeight)
    {
        _windowWidth = Math.Max(1, windowWidth);
        _windowHeight = Math.Max(1, windowHeight);
        RecomputeLayout();
    }

    private void RecomputeLayout()
    {
        _layout = ComputeLayout(DesignWidth, DesignHeight, _windowWidth, _windowHeight, EffectiveScaleMode);
    }

    /// <summary>
    /// The scaling maths on its own, with no graphics device needed (so it can be unit tested).
    /// </summary>
    public static ScreenLayout ComputeLayout(int designWidth, int designHeight, int windowWidth, int windowHeight, ScreenScaleMode mode)
    {
        windowWidth = Math.Max(1, windowWidth);
        windowHeight = Math.Max(1, windowHeight);

        if (mode == ScreenScaleMode.None || designWidth <= 0 || designHeight <= 0)
            return new ScreenLayout(new Rectangle(0, 0, windowWidth, windowHeight), 1f, 1f);

        if (mode == ScreenScaleMode.Stretch)
        {
            return new ScreenLayout(
                new Rectangle(0, 0, windowWidth, windowHeight),
                windowWidth / (float)designWidth,
                windowHeight / (float)designHeight);
        }

        float scale = MathF.Min(windowWidth / (float)designWidth, windowHeight / (float)designHeight);
        if (mode == ScreenScaleMode.IntegerFit && scale >= 1f)
            scale = MathF.Floor(scale);

        int width = Math.Max(1, (int)MathF.Round(designWidth * scale));
        int height = Math.Max(1, (int)MathF.Round(designHeight * scale));
        var destination = new Rectangle((windowWidth - width) / 2, (windowHeight - height) / 2, width, height);

        return new ScreenLayout(destination, width / (float)designWidth, height / (float)designHeight);
    }

    // ------------------------------------------------------------ Coordinates

    /// <summary>Converts a position in window pixels (mouse, touch) to virtual pixels. May fall outside <see cref="Bounds"/> over the black bars.</summary>
    public Vector2 WindowToVirtual(Vector2 window)
    {
        if (!IsEnabled) return window;
        var d = _layout.Destination;
        return new Vector2((window.X - d.X) / _layout.ScaleX, (window.Y - d.Y) / _layout.ScaleY);
    }

    /// <inheritdoc cref="WindowToVirtual(Vector2)"/>
    public Point WindowToVirtual(Point window)
    {
        Vector2 v = WindowToVirtual(new Vector2(window.X, window.Y));
        return new Point((int)MathF.Floor(v.X), (int)MathF.Floor(v.Y));
    }

    /// <summary>Converts a virtual position to window pixels.</summary>
    public Vector2 VirtualToWindow(Vector2 virtualPosition)
    {
        if (!IsEnabled) return virtualPosition;
        var d = _layout.Destination;
        return new Vector2(d.X + virtualPosition.X * _layout.ScaleX, d.Y + virtualPosition.Y * _layout.ScaleY);
    }

    /// <summary>True if a window position is over the picture rather than the black bars.</summary>
    public bool ContainsWindowPoint(Point window) => !IsEnabled || _layout.Destination.Contains(window);

    // ------------------------------------------------------------ Rendering (Core calls these)

    /// <summary>Starts a frame: scenes draw into the off-screen target from here until <see cref="End"/>.</summary>
    public void Begin(GraphicsDevice device)
    {
        if (!IsEnabled) return;

        if (_target == null || _target.IsDisposed || _target.Width != DesignWidth || _target.Height != DesignHeight)
        {
            _target?.Dispose();

            // PreserveContents: effects like the deferred renderer switch targets mid-frame and come back.
            _target = new RenderTarget2D(device, DesignWidth, DesignHeight, false,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }

        device.SetRenderTarget(_target);
    }

    /// <summary>
    /// Points drawing back at the virtual screen (or the window when disabled). Use this instead of
    /// <c>SetRenderTarget(null)</c> after drawing into your own render targets.
    /// </summary>
    public void RestoreTarget(GraphicsDevice device) => device.SetRenderTarget(Target);

    /// <summary>Finishes the frame: draws the off-screen target onto the window with bars around it.</summary>
    public void End(GraphicsDevice device, SpriteBatch spriteBatch)
    {
        if (!IsEnabled || _target == null) return;

        device.SetRenderTarget(null);
        device.Clear(LetterboxColor);

        // Whole-number scaling must stay crisp; anything else looks better smoothed.
        SamplerState sampler = EffectiveScaleMode == ScreenScaleMode.IntegerFit
            ? SamplerState.PointClamp
            : SamplerState.LinearClamp;

        spriteBatch.Begin(samplerState: sampler, blendState: BlendState.Opaque);
        spriteBatch.Draw(_target, _layout.Destination, Color.White);
        spriteBatch.End();
    }

    public void Dispose()
    {
        _target?.Dispose();
        _target = null;
    }
}
