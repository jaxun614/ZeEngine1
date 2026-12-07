#region Includes
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ZeEngine.Achievements;
#endregion

/// <summary>
/// The "Achievement unlocked" popup. It slides in at the bottom right, stays a few seconds, slides out, and
/// the next one in line follows. Core draws it on top of everything, at the real window resolution. It needs
/// <see cref="Core.OverlayFont"/>; without one it stays silent.
/// </summary>
public sealed class AchievementToasts
{
    private const double SlideSeconds = 0.35;
    private const double HoldSeconds = 4.0;

    private readonly Queue<AchievementDef> _queue = new();
    private AchievementDef _current;
    private double _time;

    /// <summary>Turn the popups off (a platform such as Steam shows its own, if you prefer those).</summary>
    public bool Enabled { get; set; } = true;

    public void Enqueue(AchievementDef def)
    {
        if (Enabled && def != null) _queue.Enqueue(def);
    }

    public void Update(double elapsedSeconds)
    {
        if (_current == null)
        {
            if (_queue.Count == 0) return;
            _current = _queue.Dequeue();
            _time = 0;
            return;
        }

        _time += elapsedSeconds;
        if (_time >= SlideSeconds * 2 + HoldSeconds) _current = null;
    }

    /// <summary>How far in the popup is: 0 off-screen, 1 fully shown.</summary>
    internal static float Visibility(double time)
    {
        double total = SlideSeconds * 2 + HoldSeconds;
        double t = Math.Clamp(time, 0, total);

        double amount = t < SlideSeconds ? t / SlideSeconds
            : t > total - SlideSeconds ? (total - t) / SlideSeconds
            : 1.0;

        // Ease out, so it settles gently.
        return (float)(1.0 - Math.Pow(1.0 - amount, 3));
    }

    public void Draw(SpriteBatch spriteBatch, SpriteFont font, Texture2D pixel, int windowWidth, int windowHeight)
    {
        if (_current == null || font == null || pixel == null) return;

        const int margin = 12, padding = 10;
        int width = Math.Min(windowWidth - margin * 2, 440);
        int height = 72;
        if (width < 120) return;

        float visible = Visibility(_time);
        int x = windowWidth - width - margin + (int)((1f - visible) * (width + margin));
        int y = windowHeight - height - margin;

        var gold = new Color(255, 200, 60);
        var panel = new Rectangle(x, y, width, height);

        spriteBatch.Begin(samplerState: SamplerState.PointClamp);

        spriteBatch.Draw(pixel, panel, new Color(18, 18, 26) * 0.94f);
        spriteBatch.Draw(pixel, new Rectangle(panel.X, panel.Y, panel.Width, 2), gold);
        spriteBatch.Draw(pixel, new Rectangle(panel.X, panel.Bottom - 2, panel.Width, 2), gold);
        spriteBatch.Draw(pixel, new Rectangle(panel.X, panel.Y, 2, panel.Height), gold);
        spriteBatch.Draw(pixel, new Rectangle(panel.Right - 2, panel.Y, 2, panel.Height), gold);

        // A small badge on the left.
        var badge = new Rectangle(panel.X + padding + 2, panel.Y + padding + 2, height - padding * 2 - 4, height - padding * 2 - 4);
        spriteBatch.Draw(pixel, badge, gold);
        spriteBatch.Draw(pixel, new Rectangle(badge.X + badge.Width / 4, badge.Y + badge.Height / 4, badge.Width / 2, badge.Height / 2), new Color(18, 18, 26));

        float textX = badge.Right + padding;
        float textWidth = panel.Right - padding - textX;

        DrawFitted(spriteBatch, font, "ACHIEVEMENT UNLOCKED", new Vector2(textX, panel.Y + 8), gold, 0.3f, textWidth);
        DrawFitted(spriteBatch, font, _current.Title, new Vector2(textX, panel.Y + 24), Color.White, 0.5f, textWidth);
        DrawFitted(spriteBatch, font, _current.Description, new Vector2(textX, panel.Y + 46), new Color(190, 190, 200), 0.35f, textWidth);

        spriteBatch.End();
    }

    // Draws text at the given scale, or smaller when it would not fit the width.
    private static void DrawFitted(SpriteBatch spriteBatch, SpriteFont font, string text, Vector2 position, Color color, float scale, float maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return;

        float width = font.MeasureString(text).X * scale;
        if (width > maxWidth) scale *= maxWidth / width;

        spriteBatch.DrawString(font, text, position + new Vector2(1, 1), Color.Black * 0.6f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        spriteBatch.DrawString(font, text, position, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }
}
