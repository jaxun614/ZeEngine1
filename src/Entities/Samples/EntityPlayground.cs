using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ZeEngine.Spatial;

namespace ZeEngine.Entities.Samples;

// Components: small structs that only hold data. An entity is whatever mix of them it has.

/// <summary>Where the entity is.</summary>
public struct Position
{
    public Vector2 Value;
}

/// <summary>How fast it is moving, in units per second.</summary>
public struct Velocity
{
    public Vector2 Value;
}

/// <summary>How big it is and which palette color to draw it in.</summary>
public struct Body
{
    public float Radius;
    public int ColorIndex;
}

/// <summary>Present only on entities that expire. Seconds left until the entity destroys itself.</summary>
public struct Lifetime
{
    public float Remaining;
}

/// <summary>
/// A small, complete example of the entity system: lots of bouncing bodies in a rectangle, some of
/// which expire, with a <see cref="SpatialHash{T}"/> kept in step so you can ask what is near a point.
/// It has no MonoGame in it, so it is fully unit-tested; the demo scene only draws it.
///
/// Read this file as a template for how to structure game logic on <see cref="EntityWorld"/>:
///  - components are plain data (above),
///  - behaviour lives in systems that query the world (below),
///  - anything else that needs to track entities (the hash here) is kept in step in one place.
/// </summary>
public sealed class EntityPlayground
{
    public const float CellSize = 32f;
    public const int ColorCount = 8;

    private readonly Random _random;
    private readonly SystemGroup _systems = new();

    public EntityPlayground(float width, float height, int seed = 0)
    {
        _random = new Random(seed);
        SetBounds(width, height);

        // The order matters: expire first, then move, then tell the hash where things ended up.
        _systems.Add(new LifetimeSystem(this))
                .Add(new MovementSystem(this))
                .Add(new HashSyncSystem(this));
    }

    public EntityWorld World { get; } = new();

    /// <summary>Answers "what is near here?" for every entity in the world.</summary>
    public SpatialHash<Entity> Hash { get; } = new(CellSize);

    public float Width { get; private set; }
    public float Height { get; private set; }

    /// <summary>How many entities exist.</summary>
    public int Count => World.Count;

    /// <summary>Changes the size of the play area. Bodies outside it are pulled back in on the next update.</summary>
    public void SetBounds(float width, float height)
    {
        if (!(width > 0f) || !(height > 0f) || !float.IsFinite(width) || !float.IsFinite(height))
            throw new ArgumentOutOfRangeException(nameof(width), "The play area needs a positive width and height.");

        Width = width;
        Height = height;
    }

    // ------------------------------------------------------------------ creating and destroying

    /// <summary>Creates a body. Give <paramref name="lifetimeSeconds"/> to make it expire.</summary>
    public Entity Spawn(Vector2 position, Vector2 velocity, float radius, int colorIndex, float? lifetimeSeconds = null)
    {
        if (!(radius > 0f)) throw new ArgumentOutOfRangeException(nameof(radius), "A body needs a positive radius.");

        Entity e = World.Create();
        World.Set(e, new Position { Value = position });
        World.Set(e, new Velocity { Value = velocity });
        World.Set(e, new Body { Radius = radius, ColorIndex = ((colorIndex % ColorCount) + ColorCount) % ColorCount });
        if (lifetimeSeconds.HasValue) World.Set(e, new Lifetime { Remaining = lifetimeSeconds.Value });

        try
        {
            Hash.Insert(e, position, radius);   // refuses NaN or infinite positions
        }
        catch
        {
            World.Destroy(e);                   // do not leave a half-built entity behind
            throw;
        }

        return e;
    }

    /// <summary>Spawns <paramref name="count"/> bodies at a point, flying off in random directions.</summary>
    public void SpawnBurst(Vector2 at, int count, bool mortal)
    {
        for (int i = 0; i < count; i++)
        {
            double angle = _random.NextDouble() * Math.PI * 2.0;
            float speed = 40f + (float)_random.NextDouble() * 120f;
            var velocity = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * speed;

            float radius = 4f + (float)_random.NextDouble() * 8f;
            float? life = mortal ? 3f + (float)_random.NextDouble() * 5f : null;
            Spawn(at, velocity, radius, _random.Next(ColorCount), life);
        }
    }

    /// <summary>Destroys an entity and takes it out of the hash. Safe to call from inside a query.</summary>
    public bool Destroy(Entity entity)
    {
        if (!World.Destroy(entity)) return false;

        Hash.Remove(entity);
        return true;
    }

    /// <summary>Destroys every body that touches the circle. Returns how many.</summary>
    public int DestroyNear(Vector2 center, float radius)
    {
        var found = new List<Entity>();
        Hash.QueryCircle(center, radius, found);

        int destroyed = 0;
        foreach (Entity e in found)
            if (Destroy(e)) destroyed++;

        return destroyed;
    }

    public void Clear()
    {
        World.Clear();
        Hash.Clear();
    }

    /// <summary>Adds every body that touches the circle to the list (the list is not cleared first).</summary>
    public void QueryNear(Vector2 center, float radius, List<Entity> results) => Hash.QueryCircle(center, radius, results);

    // ------------------------------------------------------------------ running it

    public void Update(float deltaSeconds)
    {
        if (!(deltaSeconds >= 0f) || !float.IsFinite(deltaSeconds)) return;

        // A long frame (a hitch, or a debugger break) would fling everything through the walls.
        _systems.Update(World, Math.Min(deltaSeconds, 0.1f));
    }

    // ------------------------------------------------------------------ systems

    /// <summary>Counts down expiring bodies and destroys the ones that run out. Shows destroying inside a query.</summary>
    private sealed class LifetimeSystem : ISystem
    {
        private readonly EntityPlayground _owner;

        public LifetimeSystem(EntityPlayground owner) => _owner = owner;

        public void Update(EntityWorld world, float deltaSeconds)
        {
            world.Each((Entity e, ref Lifetime life) =>
            {
                life.Remaining -= deltaSeconds;
                if (life.Remaining <= 0f) _owner.Destroy(e);   // takes effect when this query ends
            });
        }
    }

    /// <summary>Moves bodies and bounces them off the walls.</summary>
    private sealed class MovementSystem : ISystem
    {
        private readonly EntityPlayground _owner;

        public MovementSystem(EntityPlayground owner) => _owner = owner;

        public void Update(EntityWorld world, float deltaSeconds)
        {
            float width = _owner.Width, height = _owner.Height;

            world.Each((Entity e, ref Position position, ref Velocity velocity, ref Body body) =>
            {
                Vector2 p = position.Value + velocity.Value * deltaSeconds;
                Vector2 v = velocity.Value;
                float r = body.Radius;

                Bounce(ref p.X, ref v.X, r, width);
                Bounce(ref p.Y, ref v.Y, r, height);

                position.Value = p;
                velocity.Value = v;
            });
        }

        private static void Bounce(ref float p, ref float v, float radius, float size)
        {
            float min = radius, max = size - radius;

            if (max < min)
            {
                p = size / 2f;     // the area is smaller than the body: just sit in the middle
                v = 0f;
            }
            else if (p < min)
            {
                p = min;
                v = Math.Abs(v);
            }
            else if (p > max)
            {
                p = max;
                v = -Math.Abs(v);
            }
        }
    }

    /// <summary>Tells the spatial hash where every body is now.</summary>
    private sealed class HashSyncSystem : ISystem
    {
        private readonly EntityPlayground _owner;

        public HashSyncSystem(EntityPlayground owner) => _owner = owner;

        public void Update(EntityWorld world, float deltaSeconds)
        {
            world.Each((Entity e, ref Position position, ref Body body) => _owner.Hash.Move(e, position.Value));
        }
    }
}
