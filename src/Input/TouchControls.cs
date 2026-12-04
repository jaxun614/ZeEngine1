using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;

namespace ZeEngine.Input;

/// <summary>Which corner of the window a touch control is measured from.</summary>
public enum ScreenAnchor { BottomLeft, BottomRight, TopLeft, TopRight }

/// <summary>
/// An on-screen virtual stick and buttons for touch devices. They don't read keys: they feed ordinary input
/// actions, so gameplay code that asks <c>Actions.IsDown("Primary")</c> works the same on a phone.
///
/// Layout units: positions and sizes are in "units" where the window's shorter side is 720 units, scaled by
/// the player's Touch Controls Size option. Offsets are measured inward from the chosen corner. The controls
/// are drawn at full window resolution, on top of the virtual screen, so they stay sharp.
///
/// Set up the layout once (see MGLiteGame). Which scenes show them is up to each scene
/// (<see cref="ZeEngine.Scenes.Scene.UsesTouchControls"/>).
/// </summary>
public sealed class TouchControls
{
    private const int NoTouch = int.MinValue;
    private const float StickDeadzone = 0.15f;

    private sealed class Stick
    {
        public string Left, Right, Up, Down;
        public ScreenAnchor Anchor;
        public Vector2 Offset;
        public float Radius;                 // layout units
        public Vector2 Center;               // window pixels
        public float PixelRadius;            // window pixels
        public int TouchId = NoTouch;
        public Vector2 Value;                // -1..1 per axis, y positive is down
    }

    private sealed class Button
    {
        public string Action, Label;
        public ScreenAnchor Anchor;
        public Vector2 Offset;
        public float Radius;
        public Vector2 Center;
        public float PixelRadius;
        public int TouchId = NoTouch;
        public bool Pressed => TouchId != NoTouch;
    }

    private readonly List<Stick> _sticks = new();
    private readonly List<Button> _buttons = new();
    private Texture2D _disc;
    private Texture2D _ring;

    /// <summary>When true the controls respond to touches and are drawn. Core sets this from the scene and the options.</summary>
    public bool Active { get; set; }

    /// <summary>0 to 1: how visible the controls are.</summary>
    public float Opacity { get; set; } = 0.6f;

    /// <summary>Size multiplier (the player's setting).</summary>
    public float Scale { get; set; } = 1f;

    /// <summary>Optional font for button labels. Core.OverlayFont is used when this is null.</summary>
    public SpriteFont Font { get; set; }

    /// <summary>Finger ids currently used by a control. The pointer ignores these so a tap on a button isn't also a menu click.</summary>
    public HashSet<int> ClaimedTouchIds { get; } = new();

    public bool HasControls => _sticks.Count > 0 || _buttons.Count > 0;

    // ------------------------------------------------------------ Layout

    /// <summary>
    /// Adds a virtual stick. Pushing it left/right/up/down raises the matching action from 0 to 1.
    /// </summary>
    public TouchControls AddStick(string left, string right, string up, string down,
        ScreenAnchor anchor, Vector2 offset, float radius = 110f)
    {
        _sticks.Add(new Stick { Left = left, Right = right, Up = up, Down = down, Anchor = anchor, Offset = offset, Radius = radius });
        return this;
    }

    /// <summary>Adds a round button that holds an action down while touched.</summary>
    public TouchControls AddButton(string action, string label, ScreenAnchor anchor, Vector2 offset, float radius = 60f)
    {
        _buttons.Add(new Button { Action = action, Label = label, Anchor = anchor, Offset = offset, Radius = radius });
        return this;
    }

    /// <summary>Removes all controls (to rebuild a different layout for another part of the game).</summary>
    public void Clear()
    {
        _sticks.Clear();
        _buttons.Clear();
        ClaimedTouchIds.Clear();
    }

    // ------------------------------------------------------------ Update

    /// <summary>Reads the touches and sets the actions. Core.Input calls this each frame, before the actions update.</summary>
    public void Update(TouchInfo touch, int windowWidth, int windowHeight, InputMap actions)
    {
        ClaimedTouchIds.Clear();

        float unit = MathF.Min(windowWidth, windowHeight) / 720f * Math.Max(0.25f, Scale);
        foreach (var s in _sticks)
        {
            s.Center = Place(s.Anchor, s.Offset, unit, windowWidth, windowHeight);
            s.PixelRadius = s.Radius * unit;
        }
        foreach (var b in _buttons)
        {
            b.Center = Place(b.Anchor, b.Offset, unit, windowWidth, windowHeight);
            b.PixelRadius = b.Radius * unit;
        }

        if (!Active)
        {
            ReleaseAll();
            return;
        }

        // Fingers already on a control: follow them, or let go when they lift.
        foreach (var s in _sticks)
        {
            if (s.TouchId == NoTouch) continue;
            if (TryFind(touch, s.TouchId, out var t) && t.State != TouchLocationState.Released)
            {
                ClaimedTouchIds.Add(s.TouchId);
                s.Value = StickValue(s, t.Position);
            }
            else
            {
                if (t.Id == s.TouchId) ClaimedTouchIds.Add(s.TouchId);   // the frame it lifted: still not a menu click
                s.TouchId = NoTouch;
                s.Value = Vector2.Zero;
            }
        }
        foreach (var b in _buttons)
        {
            if (b.TouchId == NoTouch) continue;
            if (TryFind(touch, b.TouchId, out var t) && t.State != TouchLocationState.Released)
                ClaimedTouchIds.Add(b.TouchId);
            else
            {
                if (t.Id == b.TouchId) ClaimedTouchIds.Add(b.TouchId);
                b.TouchId = NoTouch;
            }
        }

        // New fingers that land on a control.
        foreach (var t in touch.Current)
        {
            if (t.State != TouchLocationState.Pressed || ClaimedTouchIds.Contains(t.Id)) continue;

            foreach (var s in _sticks)
            {
                if (s.TouchId == NoTouch && Vector2.Distance(t.Position, s.Center) <= s.PixelRadius * 1.4f)
                {
                    s.TouchId = t.Id;
                    s.Value = StickValue(s, t.Position);
                    ClaimedTouchIds.Add(t.Id);
                    break;
                }
            }
            if (ClaimedTouchIds.Contains(t.Id)) continue;

            foreach (var b in _buttons)
            {
                if (b.TouchId == NoTouch && Vector2.Distance(t.Position, b.Center) <= b.PixelRadius * 1.25f)
                {
                    b.TouchId = t.Id;
                    ClaimedTouchIds.Add(t.Id);
                    break;
                }
            }
        }

        // Hand the result to the actions.
        foreach (var s in _sticks)
        {
            Raise(actions, s.Left, MathF.Max(0f, -s.Value.X));
            Raise(actions, s.Right, MathF.Max(0f, s.Value.X));
            Raise(actions, s.Up, MathF.Max(0f, -s.Value.Y));
            Raise(actions, s.Down, MathF.Max(0f, s.Value.Y));
        }
        foreach (var b in _buttons)
            if (b.Pressed) Raise(actions, b.Action, 1f);
    }

    private static void Raise(InputMap actions, string name, float value)
    {
        if (value <= 0f || string.IsNullOrEmpty(name)) return;
        var action = actions[name];
        action.External = MathF.Max(action.External, value);
    }

    private void ReleaseAll()
    {
        foreach (var s in _sticks) { s.TouchId = NoTouch; s.Value = Vector2.Zero; }
        foreach (var b in _buttons) b.TouchId = NoTouch;
    }

    private static bool TryFind(TouchInfo touch, int id, out TouchLocation location)
    {
        foreach (var t in touch.Current)
        {
            if (t.Id == id) { location = t; return true; }
        }
        location = default;
        return false;
    }

    private static Vector2 StickValue(Stick s, Vector2 touchPosition)
    {
        Vector2 v = (touchPosition - s.Center) / Math.Max(1f, s.PixelRadius);
        float length = v.Length();
        if (length > 1f) { v /= length; length = 1f; }
        if (length <= StickDeadzone) return Vector2.Zero;

        // Rescale so the output still reaches 1 at the edge.
        float scaled = (length - StickDeadzone) / (1f - StickDeadzone);
        return v / length * scaled;
    }

    private static Vector2 Place(ScreenAnchor anchor, Vector2 offset, float unit, int width, int height)
    {
        bool left = anchor is ScreenAnchor.BottomLeft or ScreenAnchor.TopLeft;
        bool top = anchor is ScreenAnchor.TopLeft or ScreenAnchor.TopRight;
        float x = left ? offset.X * unit : width - offset.X * unit;
        float y = top ? offset.Y * unit : height - offset.Y * unit;
        return new Vector2(x, y);
    }

    // ------------------------------------------------------------ Draw

    /// <summary>Draws the controls over the whole window. Core calls this after the virtual screen is drawn.</summary>
    public void Draw(SpriteBatch spriteBatch)
    {
        if (!Active || !HasControls) return;

        EnsureTextures(spriteBatch.GraphicsDevice);
        SpriteFont font = Font ?? Core.OverlayFont;
        float opacity = Math.Clamp(Opacity, 0f, 1f);

        spriteBatch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);

        foreach (var s in _sticks)
        {
            DrawDisc(spriteBatch, _disc, s.Center, s.PixelRadius, Color.White * (opacity * 0.22f));
            DrawDisc(spriteBatch, _ring, s.Center, s.PixelRadius, Color.White * (opacity * 0.6f));

            Vector2 knob = s.Center + s.Value * s.PixelRadius * 0.7f;
            DrawDisc(spriteBatch, _disc, knob, s.PixelRadius * 0.42f, Color.White * (opacity * 0.55f));
        }

        foreach (var b in _buttons)
        {
            float fill = b.Pressed ? 0.55f : 0.22f;
            DrawDisc(spriteBatch, _disc, b.Center, b.PixelRadius, Color.White * (opacity * fill));
            DrawDisc(spriteBatch, _ring, b.Center, b.PixelRadius, Color.White * (opacity * 0.6f));

            if (font != null && !string.IsNullOrEmpty(b.Label))
            {
                Vector2 size = font.MeasureString(b.Label);
                float scale = MathF.Min(1f, b.PixelRadius * 1.1f / MathF.Max(size.X, size.Y));
                Vector2 position = b.Center - size * scale * 0.5f;
                spriteBatch.DrawString(font, b.Label, new Vector2(MathF.Round(position.X), MathF.Round(position.Y)),
                    Color.White * MathF.Min(1f, opacity + 0.25f), 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
        }

        spriteBatch.End();
    }

    private static void DrawDisc(SpriteBatch sb, Texture2D texture, Vector2 center, float radius, Color color)
    {
        int diameter = Math.Max(1, (int)MathF.Round(radius * 2f));
        sb.Draw(texture, new Rectangle((int)MathF.Round(center.X - radius), (int)MathF.Round(center.Y - radius), diameter, diameter), color);
    }

    private void EnsureTextures(GraphicsDevice device)
    {
        if (_disc != null && !_disc.IsDisposed) return;

        const int size = 128;
        var disc = new Color[size * size];
        var ring = new Color[size * size];
        float r = size / 2f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = MathF.Sqrt((x + 0.5f - r) * (x + 0.5f - r) + (y + 0.5f - r) * (y + 0.5f - r));

                // Soft one-pixel edge. Colours are premultiplied, which is what SpriteBatch's AlphaBlend expects.
                float discAlpha = Math.Clamp(r - d, 0f, 1f);
                float ringAlpha = Math.Clamp(1.5f - MathF.Abs(d - (r - 3f)), 0f, 1f);

                disc[y * size + x] = new Color(discAlpha, discAlpha, discAlpha, discAlpha);
                ring[y * size + x] = new Color(ringAlpha, ringAlpha, ringAlpha, ringAlpha);
            }
        }

        _disc = new Texture2D(device, size, size);
        _disc.SetData(disc);
        _ring = new Texture2D(device, size, size);
        _ring.SetData(ring);
    }
}
