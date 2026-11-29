using System;
using System.Collections.Generic;

namespace ZeEngine.Grids;

/// <summary>A cell position in a <see cref="Grid{T}"/>.</summary>
public readonly struct GridPoint : IEquatable<GridPoint>
{
    public GridPoint(int x, int y)
    {
        X = x;
        Y = y;
    }

    public int X { get; }
    public int Y { get; }

    public GridPoint Offset(int dx, int dy) => new(X + dx, Y + dy);

    public bool Equals(GridPoint other) => X == other.X && Y == other.Y;
    public override bool Equals(object obj) => obj is GridPoint other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(X, Y);
    public override string ToString() => $"({X}, {Y})";

    public static bool operator ==(GridPoint a, GridPoint b) => a.Equals(b);
    public static bool operator !=(GridPoint a, GridPoint b) => !a.Equals(b);
}

/// <summary>
/// A fixed-size 2D grid of values: tiles, costs, flags, light levels, anything. Row-major storage.
/// X runs 0..Width-1 and Y runs 0..Height-1.
/// </summary>
public sealed class Grid<T>
{
    private static readonly (int Dx, int Dy)[] Four = { (0, -1), (1, 0), (0, 1), (-1, 0) };
    private static readonly (int Dx, int Dy)[] Eight =
    {
        (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1),
    };

    private readonly T[] _cells;

    public Grid(int width, int height)
    {
        if (width < 1) throw new ArgumentOutOfRangeException(nameof(width), "A grid needs a width of at least 1.");
        if (height < 1) throw new ArgumentOutOfRangeException(nameof(height), "A grid needs a height of at least 1.");
        if ((long)width * height > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width), "That grid is too large.");

        Width = width;
        Height = height;
        _cells = new T[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public int CellCount => _cells.Length;

    public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;
    public bool InBounds(GridPoint p) => InBounds(p.X, p.Y);

    /// <summary>Reads or writes a cell. Throws if the position is outside the grid.</summary>
    public T this[int x, int y]
    {
        get => _cells[IndexOf(x, y)];
        set => _cells[IndexOf(x, y)] = value;
    }

    public T this[GridPoint p]
    {
        get => this[p.X, p.Y];
        set => this[p.X, p.Y] = value;
    }

    public bool TryGet(int x, int y, out T value)
    {
        if (InBounds(x, y))
        {
            value = _cells[y * Width + x];
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>The cell's value, or <paramref name="outside"/> for a position off the grid (handy for edges).</summary>
    public T GetOrDefault(int x, int y, T outside = default) => InBounds(x, y) ? _cells[y * Width + x] : outside;

    public void Fill(T value) => Array.Fill(_cells, value);

    public void Fill(Func<int, int, T> make)
    {
        if (make == null) throw new ArgumentNullException(nameof(make));

        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                _cells[y * Width + x] = make(x, y);
    }

    /// <summary>Adds the in-bounds orthogonal neighbors (up, right, down, left) to the list.</summary>
    public void Neighbors4(GridPoint p, List<GridPoint> results) => AddNeighbors(p, Four, results);

    /// <summary>Adds the in-bounds neighbors including diagonals, clockwise from up, to the list.</summary>
    public void Neighbors8(GridPoint p, List<GridPoint> results) => AddNeighbors(p, Eight, results);

    private void AddNeighbors(GridPoint p, (int Dx, int Dy)[] offsets, List<GridPoint> results)
    {
        if (results == null) throw new ArgumentNullException(nameof(results));

        foreach ((int dx, int dy) in offsets)
        {
            int x = p.X + dx, y = p.Y + dy;
            if (InBounds(x, y)) results.Add(new GridPoint(x, y));
        }
    }

    private int IndexOf(int x, int y)
    {
        if (!InBounds(x, y))
            throw new ArgumentOutOfRangeException(nameof(x), $"({x}, {y}) is outside the {Width}x{Height} grid.");

        return y * Width + x;
    }
}
