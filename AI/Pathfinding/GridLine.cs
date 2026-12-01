using System;
using System.Collections.Generic;
using ZeEngine.Grids;

namespace ZeEngine.AI.Pathfinding;

/// <summary>Straight lines across a grid: which cells a line touches, and whether anything blocks it.</summary>
public static class GridLine
{
    /// <summary>Adds every cell on the line from <paramref name="from"/> to <paramref name="to"/> (both included) to the list.</summary>
    public static void Cells(GridPoint from, GridPoint to, List<GridPoint> results)
    {
        if (results == null) throw new ArgumentNullException(nameof(results));

        // Bresenham's line.
        int x = from.X, y = from.Y;
        int dx = Math.Abs(to.X - x), dy = -Math.Abs(to.Y - y);
        int sx = x < to.X ? 1 : -1, sy = y < to.Y ? 1 : -1;
        int error = dx + dy;

        while (true)
        {
            results.Add(new GridPoint(x, y));
            if (x == to.X && y == to.Y) return;

            int doubled = 2 * error;
            if (doubled >= dy) { error += dy; x += sx; }
            if (doubled <= dx) { error += dx; y += sy; }
        }
    }

    /// <summary>
    /// True if nothing blocks the straight line between two cells, so a character at one can see or walk
    /// directly to the other. The start cell is not checked; the end cell is. Unless
    /// <paramref name="allowCornerCutting"/> is set, a line may not slip diagonally between two blocked
    /// cells that touch at a corner (it matches <see cref="PathOptions.CutCorners"/> = false).
    /// Allocation-free, so it is fine to call every frame.
    /// </summary>
    public static bool IsClear(GridPoint from, GridPoint to, Func<GridPoint, bool> blocked, bool allowCornerCutting = false)
    {
        if (blocked == null) throw new ArgumentNullException(nameof(blocked));

        int x = from.X, y = from.Y;
        int dx = Math.Abs(to.X - x), dy = -Math.Abs(to.Y - y);
        int sx = x < to.X ? 1 : -1, sy = y < to.Y ? 1 : -1;
        int error = dx + dy;

        while (x != to.X || y != to.Y)
        {
            int previousX = x, previousY = y;

            int doubled = 2 * error;
            if (doubled >= dy) { error += dy; x += sx; }
            if (doubled <= dx) { error += dx; y += sy; }

            if (blocked(new GridPoint(x, y))) return false;

            if (!allowCornerCutting && x != previousX && y != previousY)
            {
                // A diagonal step: both cells beside it must be open too.
                if (blocked(new GridPoint(x, previousY)) || blocked(new GridPoint(previousX, y))) return false;
            }
        }

        return true;
    }
}

/// <summary>Turns a blocky grid path into a smoother one with fewer waypoints.</summary>
public static class PathSmoother
{
    /// <summary>
    /// Removes waypoints a character could skip by walking straight. Whenever a later waypoint can be
    /// reached in a clear line from the current one, everything in between is dropped. The start and the
    /// end are always kept. This only looks at whether cells are blocked, so it ignores terrain costs.
    /// </summary>
    public static void Simplify(List<GridPoint> path, Func<GridPoint, bool> blocked, bool allowCornerCutting = false)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (blocked == null) throw new ArgumentNullException(nameof(blocked));
        if (path.Count < 3) return;

        var kept = new List<GridPoint> { path[0] };
        int anchor = 0;

        while (anchor < path.Count - 1)
        {
            // The furthest waypoint still in a clear line from the anchor (at worst, the very next one).
            int furthest = anchor + 1;
            for (int i = path.Count - 1; i > anchor + 1; i--)
            {
                if (GridLine.IsClear(path[anchor], path[i], blocked, allowCornerCutting))
                {
                    furthest = i;
                    break;
                }
            }

            kept.Add(path[furthest]);
            anchor = furthest;
        }

        path.Clear();
        path.AddRange(kept);
    }
}
