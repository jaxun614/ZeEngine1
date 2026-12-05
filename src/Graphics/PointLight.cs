using System;
using Microsoft.Xna.Framework;

namespace ZeEngine.Graphics;

/// <summary>
/// A round light. Shadows are handled by <see cref="DeferredRenderer"/> with the stencil buffer, so a light
/// is just data: it owns no render targets and is cheap to create and throw away.
/// </summary>
public class PointLight
{
    /// <summary>The position of the light in world space.</summary>
    public Vector2 Position { get; set; }

    /// <summary>The color tint of the light.</summary>
    public Color Color { get; set; } = Color.White;

    /// <summary>The radius of the light in world pixels.</summary>
    public int Radius { get; set; } = 250;

    /// <summary>Brightness. 1 is normal; above 1 is brighter than the color alone.</summary>
    public float Intensity { get; set; } = 1f;

    /// <summary>
    /// How far the light floats above the surface, in world pixels. Low values make normal maps pop
    /// (strong side lighting); high values light everything more evenly.
    /// </summary>
    public float Height { get; set; } = 40f;

    /// <summary>A switched-off light is skipped entirely.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>When false this light ignores every shadow caster.</summary>
    public bool CastShadows { get; set; } = true;

    /// <summary>Optional flicker or pulse. Advanced by <see cref="Update"/>.</summary>
    public LightAnimation Animation { get; set; }

    /// <summary><see cref="Intensity"/> with the animation applied. This is what gets drawn.</summary>
    public float EffectiveIntensity => Intensity * (Animation?.Multiplier ?? 1f);

    /// <summary>Advances the animation. <see cref="LightingSystem.Update"/> calls this for you.</summary>
    public virtual void Update(float deltaSeconds) => Animation?.Update(deltaSeconds);

    /// <summary>
    /// Hands this light's values to the light shader. Positions and sizes are already in screen pixels.
    /// Spot lights override this to add their cone.
    /// </summary>
    /// <param name="material">The point light material.</param>
    /// <param name="screenPosition">The light's position on the screen.</param>
    /// <param name="screenRadius">The light's radius on the screen (radius times zoom).</param>
    /// <param name="zoom">Camera zoom.</param>
    /// <param name="view">The camera's view matrix.</param>
    /// <param name="intensity">The brightness to draw with (already divided between soft-shadow passes).</param>
    public virtual void SetShaderParameters(Material material, Vector2 screenPosition, float screenRadius, float zoom, Matrix view, float intensity)
    {
        material.SetParameter("LightPosition", screenPosition);
        material.SetParameter("LightRadius", screenRadius);
        material.SetParameter("LightIntensity", intensity);
        material.SetParameter("LightHeight", Height * zoom);

        // A cos below -1 means "no cone": the shader skips the cone math and lights all around.
        material.SetParameter("ConeCosOuter", -2f);
        material.SetParameter("ConeCosInner", -2f);
        material.SetParameter("ConeDirection", Vector2.UnitX);
    }

    /// <summary>
    /// Packs a vector with components in [-1, 1] into the four bytes of a <see cref="Color"/>
    /// (16 bits per component). The shadow hull shader unpacks it again.
    /// </summary>
    public static Color PackVector2_SNorm(Vector2 vec)
    {
        vec = Vector2.Clamp(vec, new Vector2(-1f), new Vector2(1f - 1f / 32768f));

        short xInt = (short)(vec.X * 32767f);
        short yInt = (short)(vec.Y * 32767f);

        byte r = (byte)((xInt >> 8) & 0xFF);
        byte g = (byte)(xInt & 0xFF);
        byte b = (byte)((yInt >> 8) & 0xFF);
        byte a = (byte)(yInt & 0xFF);

        return new Color(r, g, b, a);
    }
}

/// <summary>A light that shines in a cone, like a flashlight or a searchlight.</summary>
public class SpotLight : PointLight
{
    /// <summary>The direction the cone points in, in radians. 0 is right, Pi/2 is down.</summary>
    public float Angle { get; set; }

    /// <summary>The full width of the cone in radians.</summary>
    public float ConeAngle { get; set; } = MathHelper.PiOver2;

    /// <summary>How much of the cone's edge fades out, 0 (hard edge) to 1 (fades from the center).</summary>
    public float Softness { get; set; } = 0.3f;

    /// <summary>Turns the cone toward a world position.</summary>
    public void PointAt(Vector2 target)
    {
        Vector2 d = target - Position;
        if (d.LengthSquared() > 0.0001f)
            Angle = MathF.Atan2(d.Y, d.X);
    }

    public override void SetShaderParameters(Material material, Vector2 screenPosition, float screenRadius, float zoom, Matrix view, float intensity)
    {
        base.SetShaderParameters(material, screenPosition, screenRadius, zoom, view, intensity);

        float half = Math.Clamp(ConeAngle, 0.01f, MathHelper.TwoPi - 0.01f) * 0.5f;
        float outer = MathF.Cos(half);
        float inner = MathF.Cos(half * (1f - Math.Clamp(Softness, 0f, 1f)));
        inner = Math.Min(1f, Math.Max(inner, outer + 0.0005f));   // the shader smoothsteps between them

        // The cone direction goes through the camera too, so a rotating camera turns the light with the world.
        Vector2 dir = Vector2.TransformNormal(new Vector2(MathF.Cos(Angle), MathF.Sin(Angle)), view);
        if (dir.LengthSquared() > 0.0001f) dir.Normalize(); else dir = Vector2.UnitX;

        material.SetParameter("ConeCosOuter", outer);
        material.SetParameter("ConeCosInner", inner);
        material.SetParameter("ConeDirection", dir);
    }
}
