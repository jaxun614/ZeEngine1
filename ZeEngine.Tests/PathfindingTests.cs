using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using ZeEngine.AI.Pathfinding;
using ZeEngine.Grids;

namespace ZeEngine.Tests;

public sealed class PathfindingTests
{
    private static Func<GridPoint, float> Open => _ => 1f;

    private static Func<GridPoint, float> Walls(Grid<bool> walls) => p => walls.GetOrDefault(p.X, p.Y, true) ? float.PositiveInfinity : 1f;

    private static bool Adjacent(GridPoint a, GridPoint b) => Math.Abs(a.X - b.X) <= 1 && Math.Abs(a.Y - b.Y) <= 1 && a != b;

    [Fact]
    public void OpenGround_FourWay_TakesTheManhattanRoute()
    {
        var finder = new GridPathfinder(10, 10);
        var path = new List<GridPoint>();

        bool found = finder.TryFindPath(new GridPoint(1, 1), new GridPoint(6, 4), Open, path, out float cost,
                                        new PathOptions { AllowDiagonals = false });

        Assert.True(found);
        Assert.Equal(9, path.Count);                       // 5 + 3 steps, plus the start
        Assert.Equal(new GridPoint(1, 1), path[0]);
        Assert.Equal(new GridPoint(6, 4), path[path.Count - 1]);
        Assert.Equal(8f, cost);
        for (int i = 1; i < path.Count; i++)
            Assert.Equal(1, Math.Abs(path[i].X - path[i - 1].X) + Math.Abs(path[i].Y - path[i - 1].Y));   // no diagonals
    }

    [Fact]
    public void OpenGround_WithDiagonals_CutsAcross()
    {
        var finder = new GridPathfinder(10, 10);
        var path = new List<GridPoint>();

        Assert.True(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(9, 9), Open, path, out float cost));
        Assert.Equal(10, path.Count);
        Assert.True(Math.Abs(cost - 9f * GridPathfinder.DiagonalFactor) < 0.001f);
    }

    [Fact]
    public void RoutesAroundAWall_ThroughTheGap()
    {
        var walls = new Grid<bool>(9, 9);
        for (int y = 0; y < 9; y++) walls[4, y] = true;
        walls[4, 7] = false;                               // the only gap

        var finder = new GridPathfinder(9, 9);
        var path = new List<GridPoint>();

        Assert.True(finder.TryFindPath(new GridPoint(1, 1), new GridPoint(7, 1), Walls(walls), path, out _));
        Assert.True(path.Contains(new GridPoint(4, 7)));
        Assert.True(path.All(p => !walls[p.X, p.Y]));
        for (int i = 1; i < path.Count; i++) Assert.True(Adjacent(path[i - 1], path[i]));
    }

    [Fact]
    public void ImpossibleOrInvalidRequests_FailCleanly()
    {
        var walls = new Grid<bool>(5, 5);
        walls[3, 3] = walls[4, 3] = walls[3, 4] = true;    // seals the corner cell (4,4)
        var finder = new GridPathfinder(5, 5);
        var path = new List<GridPoint> { new GridPoint(9, 9) };   // must be emptied

        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(4, 4), Walls(walls), path, out float cost));
        Assert.Equal(0, path.Count);
        Assert.Equal(0f, cost);

        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(3, 3), Walls(walls), path, out _));   // goal is a wall
        Assert.False(finder.TryFindPath(new GridPoint(-1, 0), new GridPoint(2, 2), Open, path, out _));            // off the grid
        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(5, 0), Open, path, out _));

        Assert.Throws<ArgumentNullException>(() => finder.TryFindPath(new GridPoint(0, 0), new GridPoint(1, 1), null, path, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GridPathfinder(0, 5));
    }

    [Fact]
    public void StartingOnTheGoal_IsAOneCellPath_AndAStartInsideAWallCanLeave()
    {
        var finder = new GridPathfinder(5, 5);
        var path = new List<GridPoint>();

        Assert.True(finder.TryFindPath(new GridPoint(2, 2), new GridPoint(2, 2), Open, path, out float cost));
        Assert.Equal(1, path.Count);
        Assert.Equal(0f, cost);

        // The start cell is blocked, as if a wall was built on a character: it must still be able to leave.
        Func<GridPoint, float> startBlocked = p => p == new GridPoint(0, 0) ? float.PositiveInfinity : 1f;
        Assert.True(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(3, 3), startBlocked, path, out _));
        Assert.Equal(new GridPoint(0, 0), path[0]);
    }

    [Fact]
    public void CornerCutting_IsOffByDefault_AndTheEitherSideRuleApplies()
    {
        var walls = new Grid<bool>(2, 2);
        walls[1, 0] = walls[0, 1] = true;                  // two walls touching at the corner
        var finder = new GridPathfinder(2, 2);
        var path = new List<GridPoint>();

        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(1, 1), Walls(walls), path, out _));
        Assert.True(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(1, 1), Walls(walls), path, out _,
                                       new PathOptions { AllowDiagonals = true, CutCorners = true }));
        Assert.Equal(2, path.Count);

        // With just one wall beside the diagonal, the default still refuses to clip it.
        walls[0, 1] = false;
        Assert.True(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(1, 1), Walls(walls), path, out _));
        Assert.Equal(3, path.Count);                       // goes around through (0,1)
    }

    [Fact]
    public void TerrainCosts_SteerThePathToCheaperGround()
    {
        // A mud strip across the middle, with one cheap bridge.
        Func<GridPoint, float> terrain = p => p.Y == 4 ? (p.X == 8 ? 1f : 20f) : 1f;
        var finder = new GridPathfinder(10, 9);
        var path = new List<GridPoint>();

        Assert.True(finder.TryFindPath(new GridPoint(1, 1), new GridPoint(1, 7), terrain, path, out float cost));
        Assert.True(path.Contains(new GridPoint(8, 4)));   // detours to the bridge
        Assert.True(cost < 20f);

        // Costs below 1 behave like 1, and NaN or negative numbers are walls.
        Assert.True(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(3, 0), p => 0.01f, path, out cost, new PathOptions()));
        Assert.Equal(3f, cost);
        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(3, 0), p => p.X == 2 ? float.NaN : 1f, path, out _, new PathOptions()));
        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(3, 0), p => p.X == 2 ? -1f : 1f, path, out _, new PathOptions()));
    }

    [Fact]
    public void MaxExpansions_StopsAHugeSearch()
    {
        var finder = new GridPathfinder(100, 100);
        var path = new List<GridPoint>();
        var limited = new PathOptions { AllowDiagonals = false, MaxExpansions = 20 };

        Assert.False(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(99, 99), Open, path, out _, limited));
        Assert.True(finder.LastExpansions <= 21);
        Assert.Equal(0, path.Count);

        Assert.True(finder.TryFindPath(new GridPoint(0, 0), new GridPoint(99, 99), Open, path, out _));   // unlimited works
    }

    [Fact]
    public void RandomMaps_MatchAnIndependentDijkstra_WithOneReusedPathfinder()
    {
        var rng = new Random(77);
        var finder = new GridPathfinder(24, 18);           // reused for every search below
        var path = new List<GridPoint>();

        for (int round = 0; round < 400; round++)
        {
            var terrain = new Grid<float>(24, 18);
            double wallChance = 0.15 + rng.NextDouble() * 0.25;
            terrain.Fill((x, y) => rng.NextDouble() < wallChance ? float.PositiveInfinity : (rng.Next(4) == 0 ? 1f + rng.Next(6) : 1f));
            Func<GridPoint, float> cost = p => terrain[p.X, p.Y];

            var options = new PathOptions { AllowDiagonals = rng.Next(2) == 0, CutCorners = rng.Next(3) == 0 };
            var start = new GridPoint(rng.Next(24), rng.Next(18));
            var goal = new GridPoint(rng.Next(24), rng.Next(18));

            float expected = Dijkstra(terrain, start, goal, options);
            bool found = finder.TryFindPath(start, goal, cost, path, out float actual, options);

            Assert.Equal(!float.IsPositiveInfinity(expected), found);
            if (!found) continue;

            Assert.True(Math.Abs(expected - actual) < 0.01f, $"round {round}: expected {expected}, got {actual}");
            Assert.Equal(start, path[0]);
            Assert.Equal(goal, path[path.Count - 1]);

            // The returned cells really form a legal route of exactly that cost.
            float sum = 0f;
            for (int i = 1; i < path.Count; i++)
            {
                Assert.True(Adjacent(path[i - 1], path[i]));
                bool diagonal = path[i].X != path[i - 1].X && path[i].Y != path[i - 1].Y;
                Assert.True(options.AllowDiagonals || !diagonal);
                Assert.False(float.IsPositiveInfinity(terrain[path[i].X, path[i].Y]));
                sum += Math.Max(terrain[path[i].X, path[i].Y], 1f) * (diagonal ? GridPathfinder.DiagonalFactor : 1f);
            }

            Assert.True(Math.Abs(sum - actual) < 0.01f);
        }
    }

    // A deliberately simple and slow shortest-path search to check A* against.
    private static float Dijkstra(Grid<float> terrain, GridPoint start, GridPoint goal, PathOptions options)
    {
        int w = terrain.Width, h = terrain.Height;
        bool Blocked(int x, int y) => !(x >= 0 && y >= 0 && x < w && y < h) || float.IsInfinity(terrain[x, y]);

        if (Blocked(goal.X, goal.Y)) return float.PositiveInfinity;

        var dist = new float[w * h];
        Array.Fill(dist, float.PositiveInfinity);
        var done = new bool[w * h];
        dist[start.Y * w + start.X] = 0f;

        while (true)
        {
            int best = -1;
            for (int i = 0; i < dist.Length; i++)
                if (!done[i] && !float.IsPositiveInfinity(dist[i]) && (best == -1 || dist[i] < dist[best])) best = i;

            if (best == -1) return float.PositiveInfinity;
            done[best] = true;
            int x = best % w, y = best / w;
            if (x == goal.X && y == goal.Y) return dist[best];

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    bool diagonal = dx != 0 && dy != 0;
                    if (diagonal && !options.AllowDiagonals) continue;
                    if (Blocked(x + dx, y + dy)) continue;
                    if (diagonal && !options.CutCorners && (Blocked(x + dx, y) || Blocked(x, y + dy))) continue;

                    int next = (y + dy) * w + (x + dx);
                    float step = Math.Max(terrain[x + dx, y + dy], 1f) * (diagonal ? GridPathfinder.DiagonalFactor : 1f);
                    if (dist[best] + step < dist[next]) dist[next] = dist[best] + step;
                }
            }
        }
    }

    // ------------------------------------------------------------------ lines of sight and smoothing

    [Fact]
    public void GridLine_Cells_IncludeBothEnds_InEveryDirection()
    {
        var cells = new List<GridPoint>();

        GridLine.Cells(new GridPoint(1, 1), new GridPoint(6, 3), cells);
        Assert.Equal(new GridPoint(1, 1), cells[0]);
        Assert.Equal(new GridPoint(6, 3), cells[cells.Count - 1]);
        Assert.Equal(6, cells.Count);                      // max(dx, dy) + 1

        for (int i = 1; i < cells.Count; i++) Assert.True(Adjacent(cells[i - 1], cells[i]));

        cells.Clear();
        GridLine.Cells(new GridPoint(5, 5), new GridPoint(2, 5), cells);   // leftward
        Assert.Equal(4, cells.Count);

        cells.Clear();
        GridLine.Cells(new GridPoint(3, 3), new GridPoint(3, 3), cells);   // a single cell
        Assert.Equal(1, cells.Count);
    }

    [Fact]
    public void IsClear_SeesWalls_AndHonoursTheCornerRule()
    {
        var walls = new Grid<bool>(8, 8);
        Func<GridPoint, bool> blocked = p => walls.GetOrDefault(p.X, p.Y, true);

        Assert.True(GridLine.IsClear(new GridPoint(0, 0), new GridPoint(7, 7), blocked));
        Assert.True(GridLine.IsClear(new GridPoint(2, 2), new GridPoint(2, 2), blocked));

        walls[4, 4] = true;
        Assert.False(GridLine.IsClear(new GridPoint(0, 0), new GridPoint(7, 7), blocked));
        Assert.False(GridLine.IsClear(new GridPoint(0, 0), new GridPoint(4, 4), blocked));   // the end cell counts
        Assert.True(GridLine.IsClear(new GridPoint(4, 4), new GridPoint(7, 4), blocked));    // the start cell does not

        // Two walls touching at a corner: a diagonal line squeezes through unless cutting is forbidden.
        walls = new Grid<bool>(4, 4);
        walls[2, 1] = walls[1, 2] = true;
        Func<GridPoint, bool> corner = p => walls.GetOrDefault(p.X, p.Y, true);
        Assert.False(GridLine.IsClear(new GridPoint(1, 1), new GridPoint(2, 2), corner));
        Assert.True(GridLine.IsClear(new GridPoint(1, 1), new GridPoint(2, 2), corner, allowCornerCutting: true));
    }

    [Fact]
    public void Smoother_DropsWaypointsAWalkerCouldSkip()
    {
        var walls = new Grid<bool>(12, 12);
        for (int x = 0; x < 11; x++) walls[x, 5] = true;   // a long wall with a gap at the far right
        Func<GridPoint, bool> blocked = p => walls.GetOrDefault(p.X, p.Y, true);

        var finder = new GridPathfinder(12, 12);
        var path = new List<GridPoint>();
        Assert.True(finder.TryFindPath(new GridPoint(1, 1), new GridPoint(1, 9), Walls(walls), path, out _));

        int before = path.Count;
        PathSmoother.Simplify(path, blocked);

        Assert.True(path.Count < before);
        Assert.Equal(new GridPoint(1, 1), path[0]);
        Assert.Equal(new GridPoint(1, 9), path[path.Count - 1]);
        for (int i = 1; i < path.Count; i++) Assert.True(GridLine.IsClear(path[i - 1], path[i], blocked));   // every leg is walkable
        Assert.True(path.Count <= 4);                      // down, along, and back
    }


    [Fact]
    public void Smoother_LeavesShortPathsAlone_AndNeverBreaksALeg()
    {
        var tiny = new List<GridPoint> { new GridPoint(0, 0), new GridPoint(1, 0) };
        PathSmoother.Simplify(tiny, _ => false);
        Assert.Equal(2, tiny.Count);

        var rng = new Random(3);
        var finder = new GridPathfinder(20, 20);
        var path = new List<GridPoint>();

        for (int round = 0; round < 150; round++)
        {
            var walls = new Grid<bool>(20, 20);
            walls.Fill((x, y) => rng.NextDouble() < 0.25);
            Func<GridPoint, bool> blocked = p => walls.GetOrDefault(p.X, p.Y, true);

            var start = new GridPoint(rng.Next(20), rng.Next(20));
            var goal = new GridPoint(rng.Next(20), rng.Next(20));
            walls[start.X, start.Y] = walls[goal.X, goal.Y] = false;

            if (!finder.TryFindPath(start, goal, Walls(walls), path, out _)) continue;

            int before = path.Count;
            PathSmoother.Simplify(path, blocked);

            Assert.True(path.Count <= before);
            Assert.Equal(start, path[0]);
            Assert.Equal(goal, path[path.Count - 1]);
            for (int i = 1; i < path.Count; i++) Assert.True(GridLine.IsClear(path[i - 1], path[i], blocked));
        }
    }
}
