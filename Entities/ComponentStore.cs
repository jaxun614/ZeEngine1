using System;

namespace ZeEngine.Entities;

/// <summary>What <see cref="EntityWorld"/> needs from a component store without knowing its type.</summary>
internal interface IComponentStore
{
    int Count { get; }
    bool Has(int entityId);
    void Remove(int entityId);
    int EntityAt(int denseIndex);
}

/// <summary>
/// Stores one kind of component in tightly packed arrays (a "sparse set"). Looking a component up by
/// entity id is O(1), adding and removing are O(1), and walking every component is a straight loop.
/// </summary>
internal sealed class ComponentStore<T> : IComponentStore
{
    private int[] _sparse = new int[16];     // entity id -> (dense index + 1); 0 means "no component"
    private int[] _entities = new int[16];   // dense index -> entity id
    private T[] _values = new T[16];         // dense index -> component
    private int _count;

    public int Count => _count;

    public bool Has(int entityId) => (uint)entityId < (uint)_sparse.Length && _sparse[entityId] != 0;

    /// <summary>The caller must have checked <see cref="Has"/>.</summary>
    public ref T Get(int entityId) => ref _values[_sparse[entityId] - 1];

    public int EntityAt(int denseIndex) => _entities[denseIndex];

    public ref T ValueAt(int denseIndex) => ref _values[denseIndex];

    public void Set(int entityId, T value)
    {
        if (Has(entityId))
        {
            _values[_sparse[entityId] - 1] = value;
            return;
        }

        if (entityId >= _sparse.Length)
            Array.Resize(ref _sparse, Math.Max(entityId + 1, _sparse.Length * 2));

        if (_count == _values.Length)
        {
            Array.Resize(ref _values, _values.Length * 2);
            Array.Resize(ref _entities, _entities.Length * 2);
        }

        _entities[_count] = entityId;
        _values[_count] = value;
        _count++;
        _sparse[entityId] = _count;
    }

    public void Remove(int entityId)
    {
        if (!Has(entityId)) return;

        int index = _sparse[entityId] - 1;
        int last = _count - 1;

        if (index != last)
        {
            // Move the last component into the hole so the arrays stay packed.
            int movedEntity = _entities[last];
            _entities[index] = movedEntity;
            _values[index] = _values[last];
            _sparse[movedEntity] = index + 1;
        }

        _values[last] = default;   // let go of references
        _sparse[entityId] = 0;
        _count--;
    }
}
