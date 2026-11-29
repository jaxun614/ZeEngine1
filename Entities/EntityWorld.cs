using System;
using System.Collections.Generic;

namespace ZeEngine.Entities;

public delegate void EntityAction<T1>(Entity entity, ref T1 c1);
public delegate void EntityAction<T1, T2>(Entity entity, ref T1 c1, ref T2 c2);
public delegate void EntityAction<T1, T2, T3>(Entity entity, ref T1 c1, ref T2 c2, ref T3 c3);

/// <summary>
/// Holds entities and their components. An entity is only an id; everything about it (position,
/// health, an AI brain...) is a component you attach. Systems then loop over every entity that has
/// a given set of components with <see cref="Each{T1}"/>.
///
/// Components are usually small structs. Query callbacks receive them by <c>ref</c>, so changing the
/// struct in the callback changes the stored component.
///
/// <b>Changing the world while a query runs.</b> Destroying entities, adding a component an entity
/// does not have yet, and removing components are all allowed inside a query callback, but they take
/// effect when the outermost query finishes. A destroyed entity reports <see cref="IsAlive"/> = false
/// at once and is skipped by the rest of the query. Replacing a component the entity already has
/// takes effect at once. Creating entities is always immediate.
///
/// Not thread-safe: use it from the game thread.
/// </summary>
public sealed class EntityWorld
{
    private readonly Dictionary<Type, IComponentStore> _stores = new();
    private readonly List<IComponentStore> _storeList = new();
    private readonly Stack<int> _freeIds = new();
    private readonly List<Action> _deferred = new();

    private int[] _generations = new int[16];   // index = entity id (id 0 is never used)
    private bool[] _alive = new bool[16];
    private int _nextId;
    private int _aliveCount;
    private int _iterating;

    /// <summary>How many entities are alive.</summary>
    public int Count => _aliveCount;

    /// <summary>True while a query is running (structural changes are being deferred).</summary>
    public bool IsIterating => _iterating > 0;

    #region entities

    public Entity Create()
    {
        int id;
        if (_freeIds.Count > 0)
        {
            id = _freeIds.Pop();
        }
        else
        {
            id = ++_nextId;
            if (id >= _generations.Length)
            {
                Array.Resize(ref _generations, _generations.Length * 2);
                Array.Resize(ref _alive, _alive.Length * 2);
            }

            _generations[id] = 1;
        }

        _alive[id] = true;
        _aliveCount++;
        return new Entity(id, _generations[id]);
    }

    public bool IsAlive(Entity entity)
    {
        int id = entity.Id;
        return id > 0 && id < _alive.Length && _alive[id] && _generations[id] == entity.Generation;
    }

    /// <summary>
    /// Destroys the entity and all its components. Returns false if it was not alive. Inside a query the
    /// entity is marked dead immediately but its components are removed when the query ends.
    /// </summary>
    public bool Destroy(Entity entity)
    {
        if (!IsAlive(entity)) return false;

        int id = entity.Id;
        _alive[id] = false;
        _aliveCount--;

        if (_iterating > 0) _deferred.Add(() => ReleaseSlot(id));
        else ReleaseSlot(id);

        return true;
    }

    /// <summary>Destroys every entity. Not allowed while a query is running.</summary>
    public void Clear()
    {
        if (_iterating > 0) throw new InvalidOperationException("Cannot clear the world from inside a query.");

        for (int id = 1; id <= _nextId; id++)
            if (_alive[id])
                Destroy(new Entity(id, _generations[id]));
    }

    private void ReleaseSlot(int id)
    {
        foreach (IComponentStore store in _storeList) store.Remove(id);
        _generations[id]++;
        _freeIds.Push(id);
    }
#endregion

    #region components

    /// <summary>Gives the entity a component, replacing any it already has. Does nothing for a dead entity.</summary>
    public void Set<T>(Entity entity, T value)
    {
        if (!IsAlive(entity)) return;

        ComponentStore<T> store = GetStore<T>(create: true);

        // Replacing an existing component is not a structural change, so it can happen at once.
        if (_iterating > 0 && !store.Has(entity.Id))
        {
            _deferred.Add(() =>
            {
                if (IsAlive(entity)) store.Set(entity.Id, value);
            });
            return;
        }

        store.Set(entity.Id, value);
    }

    public bool Has<T>(Entity entity)
    {
        if (!IsAlive(entity)) return false;
        ComponentStore<T> store = GetStore<T>(create: false);
        return store != null && store.Has(entity.Id);
    }

    /// <summary>
    /// A reference to the entity's component, so you can change it in place. Throws if the entity is dead
    /// or lacks the component. The reference is only good until the next time components are added or
    /// removed, so use it straight away and do not keep it.
    /// </summary>
    public ref T Get<T>(Entity entity)
    {
        ComponentStore<T> store = GetStore<T>(create: false);
        if (!IsAlive(entity) || store == null || !store.Has(entity.Id))
            throw new InvalidOperationException($"{entity} has no {typeof(T).Name} component.");

        return ref store.Get(entity.Id);
    }

    public bool TryGet<T>(Entity entity, out T value)
    {
        ComponentStore<T> store = GetStore<T>(create: false);
        if (IsAlive(entity) && store != null && store.Has(entity.Id))
        {
            value = store.Get(entity.Id);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Removes a component. Returns false if the entity did not have it.</summary>
    public bool Remove<T>(Entity entity)
    {
        if (!Has<T>(entity)) return false;

        ComponentStore<T> store = GetStore<T>(create: false);

        if (_iterating > 0) _deferred.Add(() => store.Remove(entity.Id));
        else store.Remove(entity.Id);

        return true;
    }
    #endregion

    #region queries

    /// <summary>Runs the callback for every living entity that has a T1.</summary>
    public void Each<T1>(EntityAction<T1> action)
    {
        ComponentStore<T1> s1 = GetStore<T1>(create: false);
        if (s1 == null || s1.Count == 0) return;

        _iterating++;
        try
        {
            for (int i = 0; i < s1.Count; i++)
            {
                int id = s1.EntityAt(i);
                if (!_alive[id]) continue;
                action(new Entity(id, _generations[id]), ref s1.ValueAt(i));
            }
        }
        finally
        {
            EndIteration();
        }
    }

    /// <summary>Runs the callback for every living entity that has both a T1 and a T2.</summary>
    public void Each<T1, T2>(EntityAction<T1, T2> action)
    {
        ComponentStore<T1> s1 = GetStore<T1>(create: false);
        ComponentStore<T2> s2 = GetStore<T2>(create: false);
        if (s1 == null || s2 == null || s1.Count == 0 || s2.Count == 0) return;

        IComponentStore driver = s1.Count <= s2.Count ? s1 : s2;   // walk the smaller list

        _iterating++;
        try
        {
            for (int i = 0; i < driver.Count; i++)
            {
                int id = driver.EntityAt(i);
                if (!_alive[id] || !s1.Has(id) || !s2.Has(id)) continue;
                action(new Entity(id, _generations[id]), ref s1.Get(id), ref s2.Get(id));
            }
        }
        finally
        {
            EndIteration();
        }
    }

    /// <summary>Runs the callback for every living entity that has a T1, a T2 and a T3.</summary>
    public void Each<T1, T2, T3>(EntityAction<T1, T2, T3> action)
    {
        ComponentStore<T1> s1 = GetStore<T1>(create: false);
        ComponentStore<T2> s2 = GetStore<T2>(create: false);
        ComponentStore<T3> s3 = GetStore<T3>(create: false);
        if (s1 == null || s2 == null || s3 == null || s1.Count == 0 || s2.Count == 0 || s3.Count == 0) return;

        IComponentStore driver = s1;
        if (s2.Count < driver.Count) driver = s2;
        if (s3.Count < driver.Count) driver = s3;

        _iterating++;
        try
        {
            for (int i = 0; i < driver.Count; i++)
            {
                int id = driver.EntityAt(i);
                if (!_alive[id] || !s1.Has(id) || !s2.Has(id) || !s3.Has(id)) continue;
                action(new Entity(id, _generations[id]), ref s1.Get(id), ref s2.Get(id), ref s3.Get(id));
            }
        }
        finally
        {
            EndIteration();
        }
    }

    /// <summary>Adds every living entity that has a T to the list (the list is not cleared first).</summary>
    public void Collect<T>(List<Entity> results)
    {
        if (results == null) throw new ArgumentNullException(nameof(results));

        ComponentStore<T> store = GetStore<T>(create: false);
        if (store == null) return;

        for (int i = 0; i < store.Count; i++)
        {
            int id = store.EntityAt(i);
            if (_alive[id]) results.Add(new Entity(id, _generations[id]));
        }
    }

    private void EndIteration()
    {
        if (--_iterating > 0 || _deferred.Count == 0) return;

        // Run what was deferred. Copy first so the list is empty if anything in here queues more.
        Action[] pending = _deferred.ToArray();
        _deferred.Clear();
        foreach (Action action in pending) action();
    }

    private ComponentStore<T> GetStore<T>(bool create)
    {
        if (_stores.TryGetValue(typeof(T), out IComponentStore existing))
            return (ComponentStore<T>)existing;

        if (!create) return null;

        var store = new ComponentStore<T>();
        _stores[typeof(T)] = store;
        _storeList.Add(store);
        return store;
    }
    #endregion
}

