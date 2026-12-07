using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ZeEngine.Graphics;

/// <summary>A closed shape that blocks light. It can move and rotate; the shadow follows.</summary>
public class ShadowCaster
{
    /// <summary>A switched-off caster blocks no light. Cheaper than removing and re-adding it.</summary>
    public bool Enabled = true;

    /// <summary>The position (the center, for the shapes made by the helpers below).</summary>
    public Vector2 Position;

    /// <summary>Rotation around <see cref="Position"/> in radians, the same direction as SpriteBatch rotation.</summary>
    public float Rotation;

    /// <summary>
    /// At least 2 points that form a closed loop. They are relative to <see cref="Position"/> and unrotated.
    /// List them in either direction; the renderer sorts out the winding. Two points make a thin wall that
    /// shadows from both sides.
    /// </summary>
    public List<Vector2> Points = new();

    /// <summary>The world position of one point, with rotation applied.</summary>
    public Vector2 GetWorldPoint(int index)
    {
        Vector2 p = Points[index];
        if (Rotation != 0f)
        {
            float cos = MathF.Cos(Rotation);
            float sin = MathF.Sin(Rotation);
            p = new Vector2(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
        }
        return Position + p;
    }

    /// <summary>A box covering a rectangle.</summary>
    public static ShadowCaster Box(Rectangle rect) =>
        Box(new Vector2(rect.X + rect.Width * 0.5f, rect.Y + rect.Height * 0.5f), rect.Width, rect.Height);

    /// <summary>A box around a center point.</summary>
    public static ShadowCaster Box(Vector2 center, float width, float height)
    {
        float hw = width * 0.5f, hh = height * 0.5f;
        return new ShadowCaster
        {
            Position = center,
            Points = new List<Vector2>(4)
            {
                new(-hw, -hh), new(hw, -hh), new(hw, hh), new(-hw, hh)
            }
        };
    }

    /// <summary>A regular polygon; many sides make a circle.</summary>
    public static ShadowCaster Polygon(Vector2 center, float radius, int sides)
    {
        sides = Math.Max(3, sides);
        var caster = new ShadowCaster { Position = center, Points = new List<Vector2>(sides) };
        for (int i = 0; i < sides; i++)
        {
            float angle = MathHelper.TwoPi * i / sides;
            caster.Points.Add(radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
        }
        return caster;
    }

    [Obsolete("Use Polygon(Vector2, float, int).")]
    public static ShadowCaster SimplePolygon(Point position, float radius, int sides) =>
        Polygon(position.ToVector2(), radius, sides);
}
