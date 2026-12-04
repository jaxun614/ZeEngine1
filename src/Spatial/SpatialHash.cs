using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ZeEngine.Spatial;

/// <summary>
/// Answers "what is near this point?" without checking every object. Space is cut into square cells;
/// each object is filed under the cells it touches, and a query only looks at nearby cells. Pick a
/// cell size close to the size of your typical query or object (too small wastes memory on cells,
/// too big means each cell holds too much).
///
/// Objects are circles (a position and a radius; a radius of 0 is a point). Queries add matching
/// objects to a list you pass in, so nothing is allocated per query.
///
/// Not thread-safe. Do not start a query on the same hash from inside a filter callback of another.
/// </summary>
public sealed class SpatialHash<T> where T : notnull
{
    private sealed class Entry
    {
        public T Item;
        public Vector2 Position;
        public float Radius;
        public int MinX, MinY, MaxX, MaxY;   // the block of cells this entry is filed under
        public int Stamp;                    // marks "already seen" during one query
    }

    private readonly Dictionary<T, Entry> _entries = new();
    private readonly Dictionary<long, List<Entry>> _cells = new();
    private readonly float _cellSize;
    private readonly float _inverseCellSize;
    private int _stamp;

    public SpatialHash(float cellSize)
    {
        if (!(cellSize > 0f) || !float.IsFinite(cellSize))
            throw new ArgumentOutOfRangeException(nameof(cellSize), "The cell size must be a positive number.");

        _cellSize = cellSize;
        _inverseCellSize = 1f / cellSize;
    }

    public float CellSize => _cellSize;
    public int Count => _entries.Count;

    public bool Contains(T item) => _entries.ContainsKey(item);

    /// <summary>Adds an object. Throws if it is already in the hash (use <see cref="Move"/>).</summary>
    public void Insert(T item, Vector2 position, float radius = 0f)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        CheckNumbers(position, radius);
        if (_entries.ContainsKey(item)) throw new InvalidOperationException("That item is already in the hash.");

        var entry = new Entry { Item = item, Position = position, Radius = radius };
        ComputeCells(entry);
        CheckSpan(entry.MinX, entry.MinY, entry.MaxX, entry.MaxY);
        AddToCells(entry);
        _entries.Add(item, entry);
    }

    /// <summary>Moves an object (its radius stays the same). Returns false if it is not in the hash.</summary>
    public bool Move(T item, Vector2 position)
    {
        if (!_entries.TryGetValue(item, out Entry entry)) return false;
        CheckNumbers(position, entry.Radius);

        int oldMinX = entry.MinX, oldMinY = entry.MinY, oldMaxX = entry.MaxX, oldMaxY = entry.MaxY;
        CellRange(position.X - entry.Radius, position.Y - entry.Radius, position.X + entry.Radius, position.Y + entry.Radius,
                  out int newMinX, out int newMinY, out int newMaxX, out int newMaxY);
        CheckSpan(newMinX, newMinY, newMaxX, newMaxY);   // throws before anything has changed

        entry.Position = position;
        entry.MinX = newMinX;
        entry.MinY = newMinY;
        entry.MaxX = newMaxX;
        entry.MaxY = newMaxY;

        // Most moves stay inside the same cells, which makes this nearly free.
        if (oldMinX != entry.MinX || oldMinY != entry.MinY || oldMaxX != entry.MaxX || oldMaxY != entry.MaxY)
        {
            RemoveFromCells(entry, oldMinX, oldMinY, oldMaxX, oldMaxY);
            AddToCells(entry);
        }

        return true;
    }

    public bool Remove(T item)
    {
        if (!_entries.TryGetValue(item, out Entry entry)) return false;

        RemoveFromCells(entry, entry.MinX, entry.MinY, entry.MaxX, entry.MaxY);
        _entries.Remove(item);
        return true;
    }

    public bool TryGetPosition(T item, out Vector2 position)
    {
        if (_entries.TryGetValue(item, out Entry entry))
        {
            position = entry.Position;
            return true;
        }

        position = default;
        return false;
    }

    public void Clear()
    {
        _entries.Clear();
        _cells.Clear();
    }

    /// <summary>Adds every object whose circle touches the query circle.</summary>
    public void QueryCircle(Vector2 center, float radius, List<T> results)
    {
        if (results == null) throw new ArgumentNullException(nameof(results));
        CheckNumbers(center, radius);

        int stamp = NextStamp();
        CellRange(center.X - radius, center.Y - radius, center.X + radius, center.Y + radius,
                  out int minX, out int minY, out int maxX, out int maxY);

        if (IsWide(minX, minY, maxX, maxY))
        {
            // The query covers more cells than exist, so it is cheaper to look at every object.
            foreach (Entry entry in _entries.Values) TestCircle(entry, center, radius, results);
            return;
        }

        for (int cy = minY; cy <= maxY; cy++)
        {
            for (int cx = minX; cx <= maxX; cx++)
            {
                if (!_cells.TryGetValue(Key(cx, cy), out List<Entry> list)) continue;

                foreach (Entry entry in list)
                {
                    if (entry.Stamp == stamp) continue;
                    entry.Stamp = stamp;
                    TestCircle(entry, center, radius, results);
                }
            }
        }
    }

    private static void TestCircle(Entry entry, Vector2 center, float radius, List<T> results)
    {
        float reach = radius + entry.Radius;
        if (Vector2.DistanceSquared(entry.Position, center) <= reach * reach)
            results.Add(entry.Item);
    }

    private static void TestRect(Entry entry, Vector2 min, Vector2 max, List<T> results)
    {
        // Closest point of the rectangle to the circle's center.
        float nearestX = Math.Clamp(entry.Position.X, min.X, max.X);
        float nearestY = Math.Clamp(entry.Position.Y, min.Y, max.Y);
        float dx = entry.Position.X - nearestX;
        float dy = entry.Position.Y - nearestY;
        if (dx * dx + dy * dy <= entry.Radius * entry.Radius)
            results.Add(entry.Item);
    }

    /// <summary>Adds every object whose circle touches the rectangle from <paramref name="min"/> to <paramref name="max"/>.</summary>
    public void QueryRect(Vector2 min, Vector2 max, List<T> results)
    {
        if (results == null) throw new ArgumentNullException(nameof(results));
        CheckNumbers(min, 0f);
        CheckNumbers(max, 0f);
        if (max.X < min.X || max.Y < min.Y) return;

        int stamp = NextStamp();
        CellRange(min.X, min.Y, max.X, max.Y, out int minX, out int minY, out int maxX, out int maxY);

        if (IsWide(minX, minY, maxX, maxY))
        {
            foreach (Entry entry in _entries.Values) TestRect(entry, min, max, results);
            return;
        }

        for (int cy = minY; cy <= maxY; cy++)
        {
            for (int cx = minX; cx <= maxX; cx++)
            {
                if (!_cells.TryGetValue(Key(cx, cy), out List<Entry> list)) continue;

                foreach (Entry entry in list)
                {
                    if (entry.Stamp == stamp) continue;
                    entry.Stamp = stamp;
                    TestRect(entry, min, max, results);
                }
            }
        }
    }

    /// <summary>
    /// Finds the object whose center is closest to <paramref name="center"/>, within
    /// <paramref name="maxDistance"/>, optionally only among objects the filter accepts.
    /// </summary>
    public bool TryFindNearest(Vector2 center, float maxDistance, out T nearest, Func<T, bool> filter = null)
    {
        CheckNumbers(center, maxDistance);

        int stamp = NextStamp();
        CellRange(center.X - maxDistance, center.Y - maxDistance, center.X + maxDistance, center.Y + maxDistance,
                  out int minX, out int minY, out int maxX, out int maxY);

        Entry best = null;
        float bestDistance = maxDistance * maxDistance;

        void Consider(Entry entry)
        {
            float distance = Vector2.DistanceSquared(entry.Position, center);
            if (distance > bestDistance) return;
            if (best != null && distance >= bestDistance) return;   // ties keep the first found
            if (filter != null && !filter(entry.Item)) return;

            best = entry;
            bestDistance = distance;
        }

        if (IsWide(minX, minY, maxX, maxY))
        {
            foreach (Entry entry in _entries.Values) Consider(entry);
        }
        else
        {
            for (int cy = minY; cy <= maxY; cy++)
            {
                for (int cx = minX; cx <= maxX; cx++)
                {
                    if (!_cells.TryGetValue(Key(cx, cy), out List<Entry> list)) continue;

                    foreach (Entry entry in list)
                    {
                        if (entry.Stamp == stamp) continue;
                        entry.Stamp = stamp;
                        Consider(entry);
                    }
                }
            }
        }

        if (best == null)
        {
            nearest = default;
            return false;
        }

        nearest = best.Item;
        return true;
    }

    // ------------------------------------------------------------------ internals

    private static void CheckNumbers(Vector2 point, float radius)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
            throw new ArgumentOutOfRangeException(nameof(point), "Positions must be finite numbers.");
        if (!float.IsFinite(radius) || radius < 0f)
            throw new ArgumentOutOfRangeException(nameof(radius), "Radii must be finite and not negative.");
    }

    private int NextStamp()
    {
        if (_stamp == int.MaxValue)
        {
            // Wrap around safely: forget every old mark.
            foreach (Entry entry in _entries.Values) entry.Stamp = 0;
            _stamp = 0;
        }

        return ++_stamp;
    }

    // Clamped so absurdly large numbers cannot overflow the int conversion.
    private int CellOf(float value) => (int)Math.Clamp(MathF.Floor(value * _inverseCellSize), -1e9f, 1e9f);

    /// <summary>Largest number of cells one object may span; a bigger radius for this cell size is refused.</summary>
    private const long MaxCellsPerObject = 65536;

    private static long SpanOf(int minX, int minY, int maxX, int maxY) => ((long)maxX - minX + 1) * ((long)maxY - minY + 1);

    private bool IsWide(int minX, int minY, int maxX, int maxY) => SpanOf(minX, minY, maxX, maxY) > _cells.Count;

    private static void CheckSpan(int minX, int minY, int maxX, int maxY)
    {
        if (SpanOf(minX, minY, maxX, maxY) > MaxCellsPerObject)
            throw new ArgumentOutOfRangeException("radius", "That radius covers too many cells for this cell size; use a larger cell size.");
    }

    private void CellRange(float minX, float minY, float maxX, float maxY,
                           out int cellMinX, out int cellMinY, out int cellMaxX, out int cellMaxY)
    {
        cellMinX = CellOf(minX);
        cellMinY = CellOf(minY);
        cellMaxX = CellOf(maxX);
        cellMaxY = CellOf(maxY);
    }

    private void ComputeCells(Entry entry)
    {
        CellRange(entry.Position.X - entry.Radius, entry.Position.Y - entry.Radius,
                  entry.Position.X + entry.Radius, entry.Position.Y + entry.Radius,
                  out entry.MinX, out entry.MinY, out entry.MaxX, out entry.MaxY);
    }

    private static long Key(int cx, int cy) => ((long)cx << 32) | (uint)cy;

    private void AddToCells(Entry entry)
    {
        for (int cy = entry.MinY; cy <= entry.MaxY; cy++)
        {
            for (int cx = entry.MinX; cx <= entry.MaxX; cx++)
            {
                long key = Key(cx, cy);
                if (!_cells.TryGetValue(key, out List<Entry> list))
                    _cells[key] = list = new List<Entry>(4);

                list.Add(entry);
            }
        }
    }

    private void RemoveFromCells(Entry entry, int minX, int minY, int maxX, int maxY)
    {
        for (int cy = minY; cy <= maxY; cy++)
        {
            for (int cx = minX; cx <= maxX; cx++)
            {
                long key = Key(cx, cy);
                if (!_cells.TryGetValue(key, out List<Entry> list)) continue;

                list.Remove(entry);
                if (list.Count == 0) _cells.Remove(key);   // do not keep empty cells around
            }
        }
    }
}
