using System;
using System.Collections.Generic;

namespace ZeEngine.Entities;

/// <summary>A piece of game logic that runs once per update over an <see cref="EntityWorld"/>.</summary>
public interface ISystem
{
    void Update(EntityWorld world, float deltaSeconds);
}

/// <summary>Runs systems in the order they were added.</summary>
public sealed class SystemGroup
{
    private readonly List<ISystem> _systems = new();

    public int Count => _systems.Count;

    public SystemGroup Add(ISystem system)
    {
        if (system == null) throw new ArgumentNullException(nameof(system));
        _systems.Add(system);
        return this;
    }

    public bool Remove(ISystem system) => _systems.Remove(system);

    public void Update(EntityWorld world, float deltaSeconds)
    {
        // Index loop over a copy so a system may add or remove systems without breaking this pass.
        ISystem[] snapshot = _systems.ToArray();
        foreach (ISystem system in snapshot) system.Update(world, deltaSeconds);
    }
}
