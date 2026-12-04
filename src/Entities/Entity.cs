using System;

namespace ZeEngine.Entities;

/// <summary>
/// A lightweight handle to a thing in an <see cref="EntityWorld"/>. It is just two numbers: an id
/// and a generation. When an entity is destroyed its id can be reused, but the generation changes,
/// so an old handle to the destroyed entity is never mistaken for the new one
/// (<see cref="EntityWorld.IsAlive"/> tells you). <c>default(Entity)</c> is <see cref="None"/>.
/// </summary>
public readonly struct Entity : IEquatable<Entity>
{
    /// <summary>The "no entity" value. It is never alive.</summary>
    public static readonly Entity None = default;

    internal Entity(int id, int generation)
    {
        Id = id;
        Generation = generation;
    }

    /// <summary>The slot number. Unique among living entities, reused after destruction.</summary>
    public int Id { get; }

    /// <summary>Changes every time the slot is reused.</summary>
    public int Generation { get; }

    public bool IsNone => Id == 0;

    public bool Equals(Entity other) => Id == other.Id && Generation == other.Generation;
    public override bool Equals(object obj) => obj is Entity other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Id, Generation);
    public override string ToString() => IsNone ? "Entity(none)" : $"Entity({Id}v{Generation})";

    public static bool operator ==(Entity a, Entity b) => a.Equals(b);
    public static bool operator !=(Entity a, Entity b) => !a.Equals(b);
}
