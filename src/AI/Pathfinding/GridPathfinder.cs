using System;
using System.Collections.Generic;
using ZeEngine.Grids;

namespace ZeEngine.AI.Pathfinding;

/// <summary>Settings for one path search.</summary>
public struct PathOptions
{
    /// <summary>Allow diagonal steps (they cost about 1.41 times as much). Default: true.</summary>
    public bool AllowDiagonals;

    /// <summary>
    /// Let a diagonal step squeeze between two blocked cells that touch at a corner. Default: false, which
    /// stops characters clipping through wall corners.
    /// </summary>
    public bool CutCorners;

    /// <summary>Give up after expanding this many cells (0 = no limit). A failed search then returns false.</summary>
    public int MaxExpansions;

    public static PathOptions Default => new() { AllowDiagonals = true };
}

/// <summary>
/// Finds the cheapest route across a grid with A*. One pathfinder is made for a grid size and then
/// reused for many searches (it keeps its working memory, so searching does not allocate).
///
/// The map is described by a cost function, called with a cell:
///  - 1 is normal ground, and bigger numbers are slower ground (mud = 3). Anything below 1 counts as 1.
///  - A negative number, NaN or infinity means the cell is blocked.
///
/// Not thread-safe: use one pathfinder per thread.
/// </summary>
public sealed class GridPathfinder
{
    public const float DiagonalFactor = 1.41421356f;

    private struct HeapItem
    {
        public int Node;
        public float F;      // cost so far + estimated cost to go
        public float G;      // cost so far (used to break ties toward deeper nodes)
    }

    private readonly int _width;
    private readonly int _height;
    private readonly float[] _cost;      // best known cost from the start, valid when _seen matches
    private readonly int[] _parent;
    private readonly int[] _seen;        // == _search when _cost/_parent are valid for this search
    private readonly int[] _closed;      // == _search when the node is finished
    private readonly List<HeapItem> _open = new();
    private int _search;

    public GridPathfinder(int width, int height)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "The grid needs at least one cell.");
        if ((long)width * height > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width), "That grid is too large.");

        _width = width;
        _height = height;

        int cells = width * height;
        _cost = new float[cells];
        _parent = new int[cells];
        _seen = new int[cells];
        _closed = new int[cells];
    }

    public int Width => _width;
    public int Height => _height;

    /// <summary>How many cells the last search expanded (handy for seeing how hard a search was).</summary>
    public int LastExpansions { get; private set; }

    /// <summary>
    /// Finds a path from <paramref name="start"/> to <paramref name="goal"/>. On success the list holds
    /// every cell from the start to the goal, in order, and the method returns true. On failure the
    /// list is empty. The start cell may be blocked (so a character stuck in a wall can leave); the
    /// goal may not.
    /// </summary>
    public bool TryFindPath(GridPoint start, GridPoint goal, Func<GridPoint, float> cost, List<GridPoint> path, out float totalCost)
        => TryFindPath(start, goal, cost, path, out totalCost, PathOptions.Default);

    public bool TryFindPath(GridPoint start, GridPoint goal, Func<GridPoint, float> cost, List<GridPoint> path,
                            out float totalCost, PathOptions options)
    {
        if (cost == null) throw new ArgumentNullException(nameof(cost));
        if (path == null) throw new ArgumentNullException(nameof(path));

        path.Clear();
        totalCost = 0f;
        LastExpansions = 0;

        if (!InBounds(start) || !InBounds(goal)) return false;
        if (!TryGetCost(cost, goal, out _)) return false;     // the goal itself is blocked

        if (start == goal)
        {
            path.Add(start);
            return true;
        }

        NextSearch();

        int startNode = Index(start), goalNode = Index(goal);
        _cost[startNode] = 0f;
        _parent[startNode] = -1;
        _seen[startNode] = _search;
        _open.Clear();
        Push(new HeapItem { Node = startNode, F = Heuristic(start, goal, options.AllowDiagonals), G = 0f });

        while (_open.Count > 0)
        {
            HeapItem item = Pop();
            int node = item.Node;

            if (_closed[node] == _search) continue;           // an older, worse entry for a finished node
            _closed[node] = _search;

            if (node == goalNode)
            {
                Rebuild(goalNode, path);
                totalCost = _cost[goalNode];
                return true;
            }

            LastExpansions++;
            if (options.MaxExpansions > 0 && LastExpansions > options.MaxExpansions) return false;

            int x = node % _width, y = node / _width;
            float baseCost = _cost[node];

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;

                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && !options.AllowDiagonals) continue;

                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)_width || (uint)ny >= (uint)_height) continue;

                    int next = ny * _width + nx;
                    if (_closed[next] == _search) continue;

                    if (!TryGetCost(cost, new GridPoint(nx, ny), out float enter)) continue;

                    if (diagonal && !options.CutCorners)
                    {
                        // Both cells beside the diagonal must be open, or the step would clip a corner.
                        if (!TryGetCost(cost, new GridPoint(x + dx, y), out _)) continue;
                        if (!TryGetCost(cost, new GridPoint(x, y + dy), out _)) continue;
                    }

                    float g = baseCost + enter * (diagonal ? DiagonalFactor : 1f);

                    if (_seen[next] == _search && g >= _cost[next]) continue;

                    _seen[next] = _search;
                    _cost[next] = g;
                    _parent[next] = node;
                    Push(new HeapItem { Node = next, F = g + Heuristic(new GridPoint(nx, ny), goal, options.AllowDiagonals), G = g });
                }
            }
        }

        return false;   // everything reachable was explored and the goal was not among it
    }

    // ------------------------------------------------------------------ internals

    private bool InBounds(GridPoint p) => (uint)p.X < (uint)_width && (uint)p.Y < (uint)_height;

    private int Index(GridPoint p) => p.Y * _width + p.X;

    /// <summary>Reads the cost function and turns its answer into "open, and what it costs" or "blocked".</summary>
    private static bool TryGetCost(Func<GridPoint, float> cost, GridPoint cell, out float value)
    {
        float c = cost(cell);
        if (float.IsNaN(c) || float.IsInfinity(c) || c < 0f)
        {
            value = 0f;
            return false;
        }

        value = c < 1f ? 1f : c;
        return true;
    }

    private static float Heuristic(GridPoint a, GridPoint b, bool diagonals)
    {
        float dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
        if (!diagonals) return dx + dy;

        // Octile distance: the exact cost on open ground, so it never overestimates.
        float shorter = Math.Min(dx, dy), longer = Math.Max(dx, dy);
        return shorter * DiagonalFactor + (longer - shorter);
    }

    private void Rebuild(int goalNode, List<GridPoint> path)
    {
        for (int node = goalNode; node != -1; node = _parent[node])
            path.Add(new GridPoint(node % _width, node / _width));

        path.Reverse();
    }

    private void NextSearch()
    {
        if (_search == int.MaxValue)
        {
            Array.Clear(_seen);
            Array.Clear(_closed);
            _search = 0;
        }

        _search++;
    }

    // A binary min-heap on F. Ties go to the larger G, which makes the search head straight for the goal.
    private static bool Better(HeapItem a, HeapItem b) => a.F < b.F || (a.F == b.F && a.G > b.G);

    private void Push(HeapItem item)
    {
        _open.Add(item);
        int i = _open.Count - 1;

        while (i > 0)
        {
            int parent = (i - 1) / 2;
            if (!Better(_open[i], _open[parent])) break;

            (_open[i], _open[parent]) = (_open[parent], _open[i]);
            i = parent;
        }
    }

    private HeapItem Pop()
    {
        HeapItem top = _open[0];
        int last = _open.Count - 1;
        _open[0] = _open[last];
        _open.RemoveAt(last);

        int i = 0;
        while (true)
        {
            int left = i * 2 + 1, right = left + 1, best = i;
            if (left < _open.Count && Better(_open[left], _open[best])) best = left;
            if (right < _open.Count && Better(_open[right], _open[best])) best = right;
            if (best == i) break;

            (_open[i], _open[best]) = (_open[best], _open[i]);
            i = best;
        }

        return top;
    }
}
