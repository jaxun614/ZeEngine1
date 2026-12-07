using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Xunit;
using ZeEngine.Spatial;

namespace ZeEngine.Tests;

public sealed class SpatialHashTests
{
    [Fact]
    public void QueryCircle_FindsNearbyObjects_AndIgnoresFarOnes()
    {
        var hash = new SpatialHash<string>(10f);
        hash.Insert("near", new Vector2(3, 4));
        hash.Insert("far", new Vector2(100, 100));
        hash.Insert("edge", new Vector2(5, 0));              // exactly 5 away

        var found = new List<string>();
        hash.QueryCircle(Vector2.Zero, 5f, found);

        Assert.Equal(new[] { "edge", "near" }, found.OrderBy(x => x).ToArray());   // touching counts
        Assert.Equal(3, hash.Count);
    }

    [Fact]
    public void ObjectRadius_Counts_AndAnObjectSpanningCellsIsReportedOnce()
    {
        var hash = new SpatialHash<int>(10f);
        hash.Insert(1, new Vector2(10, 10), 8f);             // straddles four cells
        hash.Insert(2, new Vector2(30, 0), 0f);

        var found = new List<int>();
        hash.QueryCircle(new Vector2(0, 10), 3f, found);      // 10 away, reach 3 + 8 = 11
        Assert.Equal(new[] { 1 }, found.ToArray());

        found.Clear();
        hash.QueryRect(new Vector2(-50, -50), new Vector2(50, 50), found);
        Assert.Equal(new[] { 1, 2 }, found.OrderBy(x => x).ToArray());   // no duplicates
    }

    [Fact]
    public void NegativeCoordinates_AndTheOrigin_Work()
    {
        var hash = new SpatialHash<int>(10f);
        hash.Insert(1, new Vector2(-0.5f, -0.5f));
        hash.Insert(2, new Vector2(0.5f, 0.5f));
        hash.Insert(3, new Vector2(-25f, 40f));

        var found = new List<int>();
        hash.QueryCircle(Vector2.Zero, 2f, found);
        Assert.Equal(new[] { 1, 2 }, found.OrderBy(x => x).ToArray());

        found.Clear();
        hash.QueryCircle(new Vector2(-25f, 40f), 1f, found);
        Assert.Equal(new[] { 3 }, found.ToArray());
    }

    [Fact]
    public void Move_UpdatesWhatQueriesFind_WithinAndAcrossCells()
    {
        var hash = new SpatialHash<int>(10f);
        hash.Insert(1, new Vector2(1, 1));

        Assert.True(hash.Move(1, new Vector2(2, 2)));          // same cell
        var found = new List<int>();
        hash.QueryCircle(new Vector2(2, 2), 0.5f, found);
        Assert.Equal(1, found.Count);

        Assert.True(hash.Move(1, new Vector2(95, 95)));        // far away
        found.Clear();
        hash.QueryCircle(new Vector2(2, 2), 5f, found);
        Assert.Equal(0, found.Count);
        hash.QueryCircle(new Vector2(95, 95), 1f, found);
        Assert.Equal(1, found.Count);

        Assert.True(hash.TryGetPosition(1, out Vector2 p));
        Assert.Equal(95f, p.X);
        Assert.False(hash.Move(99, Vector2.Zero));
    }

    [Fact]
    public void Remove_And_Clear_EmptyTheHash()
    {
        var hash = new SpatialHash<int>(5f);
        hash.Insert(1, new Vector2(1, 1));
        hash.Insert(2, new Vector2(2, 2));

        Assert.True(hash.Remove(1));
        Assert.False(hash.Remove(1));
        Assert.False(hash.Contains(1));
        Assert.True(hash.Contains(2));

        var found = new List<int>();
        hash.QueryCircle(Vector2.Zero, 100f, found);
        Assert.Equal(new[] { 2 }, found.ToArray());

        hash.Clear();
        Assert.Equal(0, hash.Count);
        found.Clear();
        hash.QueryCircle(Vector2.Zero, 100f, found);
        Assert.Equal(0, found.Count);

        hash.Insert(1, Vector2.Zero);                          // the key is free to use again
        Assert.Equal(1, hash.Count);
    }

    [Fact]
    public void QueryRect_UsesTheObjectsRadius_AndIgnoresAnEmptyRect()
    {
        var hash = new SpatialHash<string>(10f);
        hash.Insert("inside", new Vector2(5, 5));
        hash.Insert("grazing", new Vector2(13, 5), 3f);       // reaches x = 10 exactly
        hash.Insert("missing", new Vector2(14, 5), 3f);       // stops at x = 11

        var found = new List<string>();
        hash.QueryRect(new Vector2(0, 0), new Vector2(10, 10), found);
        Assert.Equal(new[] { "grazing", "inside" }, found.OrderBy(x => x).ToArray());

        found.Clear();
        hash.QueryRect(new Vector2(10, 10), new Vector2(0, 0), found);   // max below min
        Assert.Equal(0, found.Count);
    }

    [Fact]
    public void TryFindNearest_PicksTheClosest_RespectsRangeAndFilter()
    {
        var hash = new SpatialHash<string>(10f);
        hash.Insert("a", new Vector2(8, 0));
        hash.Insert("b", new Vector2(3, 0));
        hash.Insert("c", new Vector2(-6, 0));

        Assert.True(hash.TryFindNearest(Vector2.Zero, 20f, out string nearest));
        Assert.Equal("b", nearest);

        Assert.True(hash.TryFindNearest(Vector2.Zero, 20f, out nearest, item => item != "b"));
        Assert.Equal("c", nearest);

        Assert.False(hash.TryFindNearest(Vector2.Zero, 2f, out nearest));      // nothing within 2
        Assert.False(hash.TryFindNearest(Vector2.Zero, 20f, out nearest, item => false));
    }

    [Fact]
    public void BadInput_IsRefused_AndLeavesTheHashUnchanged()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpatialHash<int>(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpatialHash<int>(float.NaN));

        var hash = new SpatialHash<int>(10f);
        hash.Insert(1, Vector2.Zero);

        Assert.Throws<InvalidOperationException>(() => hash.Insert(1, Vector2.One));            // duplicate
        Assert.Throws<ArgumentOutOfRangeException>(() => hash.Insert(2, new Vector2(float.NaN, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => hash.Insert(3, Vector2.Zero, -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => hash.Move(1, new Vector2(float.PositiveInfinity, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => hash.QueryCircle(Vector2.Zero, float.NaN, new List<int>()));
        Assert.Throws<ArgumentNullException>(() => hash.QueryCircle(Vector2.Zero, 1f, null));

        Assert.Equal(1, hash.Count);
        Assert.True(hash.TryGetPosition(1, out Vector2 p));
        Assert.Equal(0f, p.X);
    }

    [Fact]
    public void HugeValues_CannotHangOrCrashTheHash()
    {
        var hash = new SpatialHash<int>(1f);
        hash.Insert(1, new Vector2(5, 5));
        hash.Insert(2, new Vector2(1e30f, -1e30f));            // absurd but finite position

        // A radius needing billions of cells is refused for an object...
        Assert.Throws<ArgumentOutOfRangeException>(() => hash.Insert(3, Vector2.Zero, 1e9f));
        Assert.Throws<ArgumentOutOfRangeException>(() => hash.Insert(4, Vector2.Zero, 1000f));

        // ...and a huge query still answers instantly by scanning the objects instead of the cells.
        var found = new List<int>();
        hash.QueryCircle(Vector2.Zero, 1e9f, found);
        Assert.Equal(new[] { 1 }, found.ToArray());

        found.Clear();
        hash.QueryRect(new Vector2(-1e20f, -1e20f), new Vector2(1e20f, 1e20f), found);
        Assert.Equal(new[] { 1 }, found.ToArray());

        Assert.True(hash.TryFindNearest(Vector2.Zero, 1e9f, out int nearest));
        Assert.Equal(1, nearest);
    }

    [Fact]
    public void RandomObjects_AndQueries_MatchBruteForce()
    {
        var rng = new Random(2024);
        var hash = new SpatialHash<int>(16f);
        var truth = new Dictionary<int, (Vector2 Pos, float Radius)>();

        Vector2 RandomPoint() => new((float)(rng.NextDouble() * 400 - 200), (float)(rng.NextDouble() * 400 - 200));

        for (int step = 0; step < 6000; step++)
        {
            int op = rng.Next(10);
            int id = rng.Next(300);

            if (op < 4 && !truth.ContainsKey(id))
            {
                float radius = rng.Next(3) == 0 ? (float)(rng.NextDouble() * 30) : 0f;
                Vector2 pos = RandomPoint();
                hash.Insert(id, pos, radius);
                truth[id] = (pos, radius);
            }
            else if (op < 7 && truth.ContainsKey(id))
            {
                Vector2 pos = RandomPoint();
                Assert.True(hash.Move(id, pos));
                truth[id] = (pos, truth[id].Radius);
            }
            else if (op < 8)
            {
                Assert.Equal(truth.Remove(id), hash.Remove(id));
            }
            else
            {
                Vector2 center = RandomPoint();
                float radius = (float)(rng.NextDouble() * 60);

                var found = new List<int>();
                hash.QueryCircle(center, radius, found);
                int[] expected = truth
                    .Where(kv => Vector2.DistanceSquared(kv.Value.Pos, center) <= (radius + kv.Value.Radius) * (radius + kv.Value.Radius))
                    .Select(kv => kv.Key).OrderBy(x => x).ToArray();
                Assert.Equal(expected, found.OrderBy(x => x).ToArray());

                Vector2 min = RandomPoint();
                Vector2 max = min + new Vector2((float)(rng.NextDouble() * 80), (float)(rng.NextDouble() * 80));
                found.Clear();
                hash.QueryRect(min, max, found);
                expected = truth.Where(kv =>
                {
                    float nx = Math.Clamp(kv.Value.Pos.X, min.X, max.X), ny = Math.Clamp(kv.Value.Pos.Y, min.Y, max.Y);
                    float dx = kv.Value.Pos.X - nx, dy = kv.Value.Pos.Y - ny;
                    return dx * dx + dy * dy <= kv.Value.Radius * kv.Value.Radius;
                }).Select(kv => kv.Key).OrderBy(x => x).ToArray();
                Assert.Equal(expected, found.OrderBy(x => x).ToArray());
            }

            Assert.Equal(truth.Count, hash.Count);
        }
    }
}
