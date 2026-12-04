using System;
using Microsoft.Xna.Framework;

namespace ZeEngine.Graphics;

/// <summary>
/// A 2D camera. It looks at a point in the world (<see cref="Position"/>) and produces the matrix to hand to
/// <c>SpriteBatch.Begin(transformMatrix: camera.GetViewMatrix())</c>, so everything drawn between Begin and
/// End is in world coordinates.
///
/// Typical use:
///   _camera = new Camera2D();                          // sized to the virtual screen
///   _camera.WorldBounds = new Rectangle(0, 0, 2000, 1200);
///
///   Update:  _camera.Follow(player.Position, dt);  _camera.Update(dt);
///   Draw:    sb.Begin(transformMatrix: _camera.GetViewMatrix(), samplerState: SamplerState.PointClamp);
///   Mouse:   Vector2 world = _camera.ScreenToWorld(Core.Input.Pointer.VirtualPosition);
///
/// The camera works in "view pixels". With a virtual resolution that is the design size; without one it is
/// the window size. Call <see cref="FitToScreen"/> if that size changes.
/// </summary>
public class Camera2D
{
    private float _zoom = 1f;
    private float _trauma;
    private Vector2 _shakeOffset;
    private float _shakeRotation;
    private readonly Random _random = new();

    /// <summary>
    /// Multiplies every camera's shake. The options system sets this from the "Screen shake" settings
    /// (0 when the player turned shake off), so game code can call <see cref="AddTrauma"/> freely.
    /// </summary>
    public static float ShakeMultiplier { get; set; } = 1f;

    /// <summary>The world point shown in the middle of the view.</summary>
    public Vector2 Position { get; set; }

    /// <summary>Size of the view in pixels.</summary>
    public Vector2 ViewSize { get; set; }

    /// <summary>1 is normal size, 2 is twice as big. Clamped to <see cref="MinZoom"/>..<see cref="MaxZoom"/>.</summary>
    public float Zoom
    {
        get => _zoom;
        set => _zoom = Math.Clamp(value, MinZoom, MaxZoom);
    }

    public float MinZoom { get; set; } = 0.25f;
    public float MaxZoom { get; set; } = 8f;

    /// <summary>Rotation of the view in radians.</summary>
    public float Rotation { get; set; }

    /// <summary>
    /// When set, <see cref="Follow"/> and <see cref="ClampToBounds"/> keep the view inside this area of the world
    /// (a view larger than the area is centred on it).
    /// </summary>
    public Rectangle? WorldBounds { get; set; }

    /// <summary>How quickly <see cref="Follow"/> catches up. Bigger is snappier; 0 or less snaps instantly.</summary>
    public float FollowSpeed { get; set; } = 8f;

    /// <summary>When true, the final position is rounded to whole pixels. Stops pixel art from shimmering while the camera moves.</summary>
    public bool PixelSnap { get; set; }

    /// <summary>The largest shake offset in pixels at full trauma.</summary>
    public float MaxShakeOffset { get; set; } = 12f;

    /// <summary>The largest shake rotation in radians at full trauma.</summary>
    public float MaxShakeRotation { get; set; } = 0.04f;

    /// <summary>How fast trauma drains, per second.</summary>
    public float TraumaDecay { get; set; } = 1.6f;

    /// <summary>Current shake strength, 0 to 1.</summary>
    public float Trauma => _trauma;

    /// <summary>Creates a camera the size of the current virtual screen (or window).</summary>
    public Camera2D()
    {
        FitToScreen();
    }

    /// <summary>Creates a camera with an explicit view size.</summary>
    public Camera2D(int viewWidth, int viewHeight)
    {
        ViewSize = new Vector2(viewWidth, viewHeight);
    }

    /// <summary>Resizes the view to the virtual screen (or the window when there is no virtual resolution).</summary>
    public void FitToScreen()
    {
        ViewSize = new Vector2(Core.Screen.Width, Core.Screen.Height);
    }

    // ------------------------------------------------------------ Movement

    /// <summary>Eases toward a world position. Call every frame with the frame time in seconds.</summary>
    public void Follow(Vector2 target, float deltaSeconds)
    {
        if (FollowSpeed <= 0f)
            Position = target;
        else
        {
            // Frame-rate independent smoothing: the same feel at 30, 60 or 144 fps.
            float t = 1f - MathF.Exp(-FollowSpeed * Math.Max(0f, deltaSeconds));
            Position = Vector2.Lerp(Position, target, t);
        }

        ClampToBounds();
    }

    /// <summary>Jumps straight to a position (a level start, a teleport).</summary>
    public void SnapTo(Vector2 target)
    {
        Position = target;
        ClampToBounds();
    }

    /// <summary>Keeps the view inside <see cref="WorldBounds"/>, if set.</summary>
    public void ClampToBounds()
    {
        if (WorldBounds is not Rectangle bounds) return;

        // Use the unrotated half-size of the view in world units. Rotation is normally small or zero.
        float halfWidth = ViewSize.X / (2f * Zoom);
        float halfHeight = ViewSize.Y / (2f * Zoom);

        Position = new Vector2(
            ClampAxis(Position.X, bounds.Left + halfWidth, bounds.Right - halfWidth, bounds.Center.X),
            ClampAxis(Position.Y, bounds.Top + halfHeight, bounds.Bottom - halfHeight, bounds.Center.Y));
    }

    private static float ClampAxis(float value, float min, float max, float center) =>
        min > max ? center : Math.Clamp(value, min, max);

    /// <summary>Zooms while keeping the world point under a screen position where it is (zoom toward the cursor).</summary>
    public void ZoomAt(Vector2 screenPoint, float newZoom)
    {
        Vector2 before = ScreenToWorld(screenPoint);
        Zoom = newZoom;
        Vector2 after = ScreenToWorld(screenPoint);
        Position += before - after;
        ClampToBounds();
    }

    // ------------------------------------------------------------ Shake

    /// <summary>
    /// Adds shake. Trauma stacks up to 1 and drains over time; the visible shake grows with the square of the
    /// trauma, so small bumps are subtle and big hits are violent. Typical values: 0.2 small, 0.5 medium, 1 huge.
    /// </summary>
    public void AddTrauma(float amount) => _trauma = Math.Clamp(_trauma + amount, 0f, 1f);

    /// <summary>Advances the shake. Call once per frame.</summary>
    public void Update(float deltaSeconds)
    {
        _trauma = Math.Max(0f, _trauma - TraumaDecay * Math.Max(0f, deltaSeconds));

        float strength = _trauma * _trauma * Math.Max(0f, ShakeMultiplier);
        if (strength <= 0f)
        {
            _shakeOffset = Vector2.Zero;
            _shakeRotation = 0f;
            return;
        }

        _shakeOffset = new Vector2(Next(), Next()) * MaxShakeOffset * strength;
        _shakeRotation = Next() * MaxShakeRotation * strength;
    }

    private float Next() => (float)(_random.NextDouble() * 2.0 - 1.0);

    // ------------------------------------------------------------ Matrices and conversion

    private Vector2 EffectivePosition
    {
        get
        {
            Vector2 p = Position + _shakeOffset;
            return PixelSnap ? new Vector2(MathF.Round(p.X), MathF.Round(p.Y)) : p;
        }
    }

    private float EffectiveRotation => Rotation + _shakeRotation;

    /// <summary>The matrix for <c>SpriteBatch.Begin(transformMatrix: ...)</c>. It turns world coordinates into view pixels.</summary>
    public Matrix GetViewMatrix()
    {
        Vector2 p = EffectivePosition;
        return Matrix.CreateTranslation(-p.X, -p.Y, 0f)
             * Matrix.CreateRotationZ(EffectiveRotation)
             * Matrix.CreateScale(Zoom, Zoom, 1f)
             * Matrix.CreateTranslation(ViewSize.X * 0.5f, ViewSize.Y * 0.5f, 0f);
    }

    /// <summary>Converts a world position to a position in the view (virtual pixels).</summary>
    public Vector2 WorldToScreen(Vector2 world)
    {
        Vector2 p = world - EffectivePosition;
        p = Rotate(p, EffectiveRotation) * Zoom;
        return p + ViewSize * 0.5f;
    }

    /// <summary>Converts a position in the view (virtual pixels) to a world position.</summary>
    public Vector2 ScreenToWorld(Vector2 screen)
    {
        Vector2 p = (screen - ViewSize * 0.5f) / Zoom;
        p = Rotate(p, -EffectiveRotation);
        return p + EffectivePosition;
    }

    /// <summary>Converts a raw window position (mouse, touch) straight to a world position, accounting for the virtual resolution.</summary>
    public Vector2 WindowToWorld(Point windowPosition) =>
        ScreenToWorld(Core.Screen.WindowToVirtual(new Vector2(windowPosition.X, windowPosition.Y)));

    /// <summary>The smallest world rectangle that covers everything the camera can see. Use it to skip drawing off-screen objects.</summary>
    public Rectangle VisibleArea
    {
        get
        {
            Vector2 a = ScreenToWorld(Vector2.Zero);
            Vector2 b = ScreenToWorld(new Vector2(ViewSize.X, 0f));
            Vector2 c = ScreenToWorld(new Vector2(0f, ViewSize.Y));
            Vector2 d = ScreenToWorld(ViewSize);

            float left = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X));
            float top = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
            float right = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
            float bottom = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));

            return new Rectangle(
                (int)MathF.Floor(left), (int)MathF.Floor(top),
                (int)MathF.Ceiling(right - left), (int)MathF.Ceiling(bottom - top));
        }
    }

    // Matches Matrix.CreateRotationZ for row vectors: (x, y) turned by `radians`.
    private static Vector2 Rotate(Vector2 v, float radians)
    {
        float cos = MathF.Cos(radians);
        float sin = MathF.Sin(radians);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }
}
