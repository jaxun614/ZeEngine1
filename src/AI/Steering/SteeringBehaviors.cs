using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ZeEngine.AI.Steering;

/// <summary>
/// Small, pure helpers for moving characters in a natural way. Each "desired velocity" function answers
/// "which way, and how fast, would I like to be moving right now?"; <see cref="Accelerate"/> then eases the
/// real velocity toward that so characters turn and speed up smoothly instead of snapping.
/// </summary>
public static class SteeringBehaviors
{
    /// <summary>Head straight for the target at full speed. Zero if you are already there.</summary>
    public static Vector2 Seek(Vector2 position, Vector2 target, float maxSpeed)
        => WithLength(target - position, maxSpeed);

    /// <summary>Head directly away from a threat at full speed.</summary>
    public static Vector2 Flee(Vector2 position, Vector2 threat, float maxSpeed)
        => WithLength(position - threat, maxSpeed);

    /// <summary>
    /// Like <see cref="Seek"/>, but slows down inside <paramref name="slowRadius"/> so the character
    /// settles on the target instead of overshooting it. Inside <paramref name="stopDistance"/> it stops.
    /// </summary>
    public static Vector2 Arrive(Vector2 position, Vector2 target, float maxSpeed, float slowRadius, float stopDistance = 0f)
    {
        Vector2 toTarget = target - position;
        float distance = toTarget.Length();

        if (distance <= stopDistance || distance == 0f) return Vector2.Zero;

        float speed = maxSpeed;
        if (slowRadius > stopDistance && distance < slowRadius)
            speed = maxSpeed * (distance - stopDistance) / (slowRadius - stopDistance);

        return toTarget / distance * speed;
    }

    /// <summary>
    /// A push away from neighbors that are too close, to stop a crowd bunching into one spot. Each neighbor
    /// within <paramref name="radius"/> pushes harder the closer it is (up to a length of 1 each); the
    /// pushes are added together. Scale the result by whatever speed you like. Neighbors exactly on top
    /// of you are pushed apart along the X axis so you never get stuck.
    /// </summary>
    public static Vector2 Separation(Vector2 position, IReadOnlyList<Vector2> neighbors, float radius)
    {
        if (neighbors == null) throw new ArgumentNullException(nameof(neighbors));
        if (!(radius > 0f)) return Vector2.Zero;

        Vector2 push = Vector2.Zero;

        for (int i = 0; i < neighbors.Count; i++)
        {
            Vector2 away = position - neighbors[i];
            float distance = away.Length();
            if (distance >= radius) continue;

            Vector2 direction = distance > 1e-6f ? away / distance : Vector2.UnitX;
            push += direction * (1f - distance / radius);
        }

        return push;
    }

    /// <summary>Shortens a vector to at most <paramref name="max"/> long, keeping its direction.</summary>
    public static Vector2 Truncate(Vector2 vector, float max)
    {
        float lengthSquared = vector.LengthSquared();
        if (lengthSquared <= max * max) return vector;

        return vector / MathF.Sqrt(lengthSquared) * max;
    }

    /// <summary>
    /// Moves <paramref name="current"/> toward <paramref name="desired"/> by at most
    /// <paramref name="maxChange"/> (a speed change, i.e. acceleration times the frame time).
    /// </summary>
    public static Vector2 Accelerate(Vector2 current, Vector2 desired, float maxChange)
    {
        Vector2 change = desired - current;
        return current + Truncate(change, maxChange);
    }

    private static Vector2 WithLength(Vector2 vector, float length)
    {
        float distance = vector.Length();
        return distance > 1e-6f ? vector / distance * length : Vector2.Zero;
    }
}
