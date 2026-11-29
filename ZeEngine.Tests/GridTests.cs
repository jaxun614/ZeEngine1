using System;
using System.Collections.Generic;
using Xunit;
using ZeEngine.Grids;

namespace ZeEngine.Tests;

public sealed class GridTests
{
    [Fact]
    public void ReadWrite_UsesXAcrossAndYDown_AndRefusesOutOfBounds()
    {
        var grid = new Grid<int>(4, 3);
        grid[3, 2] = 7;
        grid[new GridPoint(0, 0)] = 1;

        Assert.Equal(7, grid[3, 2]);
        Assert.Equal(1, grid[0, 0]);
        Assert.Equal(12, grid.CellCount);
        Assert.True(grid.InBounds(3, 2));
        Assert.False(grid.InBounds(4, 0));
        Assert.False(grid.InBounds(0, -1));

        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = grid[4, 0]; });
        Assert.Throws<ArgumentOutOfRangeException>(() => grid[0, 3] = 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new Grid<int>(0, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Grid<int>(5, -1));
    }

    [Fact]
    public void TryGet_And_GetOrDefault_HandleTheEdges()
    {
        var grid = new Grid<int>(2, 2);
        grid.Fill(5);

        Assert.True(grid.TryGet(1, 1, out int inside));
        Assert.Equal(5, inside);
        Assert.False(grid.TryGet(2, 0, out int outside));
        Assert.Equal(0, outside);
        Assert.Equal(-1, grid.GetOrDefault(-1, 0, -1));
        Assert.Equal(5, grid.GetOrDefault(0, 0, -1));
    }

    [Fact]
    public void Fill_WithAFunction_GetsEachCellsPosition()
    {
        var grid = new Grid<int>(3, 2);
        grid.Fill((x, y) => y * 10 + x);

        Assert.Equal(0, grid[0, 0]);
        Assert.Equal(2, grid[2, 0]);
        Assert.Equal(12, grid[2, 1]);
    }

    [Fact]
    public void Neighbors_AreClippedAtEdges()
    {
        var grid = new Grid<int>(3, 3);
        var found = new List<GridPoint>();

        grid.Neighbors4(new GridPoint(1, 1), found);
        Assert.Equal(4, found.Count);

        found.Clear();
        grid.Neighbors8(new GridPoint(1, 1), found);
        Assert.Equal(8, found.Count);

        found.Clear();
        grid.Neighbors4(new GridPoint(0, 0), found);
        Assert.Equal(2, found.Count);                        // right and down only
        Assert.True(found.Contains(new GridPoint(1, 0)));
        Assert.True(found.Contains(new GridPoint(0, 1)));

        found.Clear();
        grid.Neighbors8(new GridPoint(2, 2), found);
        Assert.Equal(3, found.Count);
    }

    [Fact]
    public void GridPoint_BehavesAsAValue()
    {
        var a = new GridPoint(2, 3);
        Assert.True(a == new GridPoint(2, 3));
        Assert.True(a != new GridPoint(3, 2));
        Assert.Equal(new GridPoint(3, 5), a.Offset(1, 2));
        Assert.Equal("(2, 3)", a.ToString());

        var set = new HashSet<GridPoint> { a, new GridPoint(2, 3) };
        Assert.Equal(1, set.Count);
    }
}
