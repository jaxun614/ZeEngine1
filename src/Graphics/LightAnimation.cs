using System;
using Microsoft.Xna.Framework;

namespace ZeEngine.Graphics;

/// <summary>
/// Changes a light's brightness over time. Assign one to <see cref="PointLight.Animation"/>;
/// <see cref="LightingSystem.Update"/> advances it, and the light multiplies its
/// <see cref="PointLight.Intensity"/> by <see cref="Multiplier"/>.
/// </summary>
public abstract class LightAnimation
{
    /// <summary>The current brightness factor. 1 leaves the light as it is.</summary>
    public float Multiplier { get; protected set; } = 1f;

    /// <summary>Advances the animation.</summary>
    public abstract void Update(float deltaSeconds);
}

/// <summary>Random, smooth-ish dimming like a torch or a candle.</summary>
public sealed class LightFlicker : LightAnimation
{
    private readonly float _amount;
    private readonly float _speed;
    private readonly float _offset;
    private float _time;

    /// <param name="amount">How deep the dips are, 0 to 1. 0.25 dims the light by up to a quarter.</param>
    /// <param name="speed">How fast it flickers (roughly changes per second).</param>
    /// <param name="seed">Gives each light its own pattern, so two torches don't flicker in sync.</param>
    public LightFlicker(float amount = 0.25f, float speed = 10f, int seed = 0)
    {
        _amount = Math.Clamp(amount, 0f, 1f);
        _speed = speed;
        _offset = Hash(seed) * 500f;
        Update(0f);
    }

    public override void Update(float deltaSeconds)
    {
        _time += Math.Max(0f, deltaSeconds) * _speed;

        // Two layers of noise: a slow wobble plus a quick shimmer.
        float n = 0.65f * Noise(_time + _offset) + 0.35f * Noise(_time * 2.7f + _offset + 13f);
        Multiplier = 1f - _amount * n;
    }

    private static float Noise(float x)
    {
        int i = (int)MathF.Floor(x);
        float f = x - i;
        f = f * f * (3f - 2f * f);
        return MathHelper.Lerp(Hash(i), Hash(i + 1), f);
    }

    private static float Hash(int n)
    {
        unchecked
        {
            uint h = (uint)n * 747796405u + 2891336453u;
            h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u;
            h = (h >> 22) ^ h;
            return (h & 0xFFFF) / 65535f;
        }
    }
}

/// <summary>A smooth breathing glow that follows a sine wave.</summary>
public sealed class LightPulse : LightAnimation
{
    private readonly float _speed;
    private readonly float _min;
    private readonly float _max;
    private readonly float _phase;
    private float _time;

    /// <param name="speed">Pulses per second. 0.35 is one breath every three seconds.</param>
    /// <param name="min">The dimmest brightness factor.</param>
    /// <param name="max">The brightest brightness factor.</param>
    /// <param name="phase">Start offset in radians. Use Pi to pulse opposite to another light.</param>
    public LightPulse(float speed = 1f, float min = 0.5f, float max = 1f, float phase = 0f)
    {
        _speed = speed;
        _min = min;
        _max = max;
        _phase = phase;
        Update(0f);
    }

    public override void Update(float deltaSeconds)
    {
        _time += Math.Max(0f, deltaSeconds);
        float s = 0.5f + 0.5f * MathF.Sin(_time * MathHelper.TwoPi * _speed + _phase);
        Multiplier = MathHelper.Lerp(_min, _max, s);
    }
}
