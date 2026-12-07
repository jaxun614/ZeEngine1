using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Xunit;
using ZeEngine.Entities;
using ZeEngine.Entities.Samples;

namespace ZeEngine.Tests;

public sealed class EntityPlaygroundTests
{
    // The two collections must always describe the same set of bodies.
    private static void AssertConsistent(EntityPlayground play)
    {
        Assert.Equal(play.Count, play.Hash.Count);

        var all = new List<Entity>();
        play.World.Collect<Position>(all);
        Assert.Equal(play.Count, all.Count);

        foreach (Entity e in all)
        {
            Assert.True(play.Hash.Contains(e));
            Assert.True(play.Hash.TryGetPosition(e, out Vector2 hashed));
            Assert.True(hashed == play.World.Get<Position>(e).Value);   // the hash knows where it really is
        }
    }

    [Fact]
    public void Spawn_CreatesABodyWithItsComponents_AndFilesItInTheHash()
    {
        var play = new EntityPlayground(200, 100);
        Entity e = play.Spawn(new Vector2(50, 40), new Vector2(10, 0), 6f, 3);

        Assert.True(play.World.IsAlive(e));
        Assert.Equal(1, play.Count);
        Assert.Equal(50f, play.World.Get<Position>(e).Value.X);
        Assert.Equal(6f, play.World.Get<Body>(e).Radius);
        Assert.Equal(3, play.World.Get<Body>(e).ColorIndex);
        Assert.False(play.World.Has<Lifetime>(e));            // immortal unless asked
        Assert.True(play.Hash.Contains(e));

        Entity mortal = play.Spawn(new Vector2(10, 10), Vector2.Zero, 3f, -1, 2f);
        Assert.True(play.World.Has<Lifetime>(mortal));
        Assert.Equal(ColorWrap(-1), play.World.Get<Body>(mortal).ColorIndex);   // negative colors wrap
        AssertConsistent(play);
    }

    private static int ColorWrap(int i) => ((i % EntityPlayground.ColorCount) + EntityPlayground.ColorCount) % EntityPlayground.ColorCount;

    [Fact]
    public void BadSpawns_AreRefused_WithoutLeavingAnythingBehind()
    {
        var play = new EntityPlayground(100, 100);

        Assert.Throws<ArgumentOutOfRangeException>(() => play.Spawn(Vector2.Zero, Vector2.Zero, 0f, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => play.Spawn(new Vector2(float.NaN, 0), Vector2.Zero, 5f, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EntityPlayground(0, 10));

        Assert.Equal(0, play.Count);                           // nothing half-built in the world...
        Assert.Equal(0, play.Hash.Count);                      // ...or the hash
    }

    [Fact]
    public void Bodies_MoveAndBounceOffEveryWall_AndNeverLeaveTheArea()
    {
        var play = new EntityPlayground(100, 60);
        play.Spawn(new Vector2(95, 30), new Vector2(200, 0), 5f, 0);     // fast, heading at the right wall
        play.Spawn(new Vector2(30, 3), new Vector2(0, -200), 5f, 0);     // at the top wall
        play.Spawn(new Vector2(30, 30), new Vector2(0, 0), 5f, 0);       // standing still

        bool bouncedRight = false;
        for (int i = 0; i < 600; i++)
        {
            play.Update(1f / 60f);

            play.World.Each((Entity e, ref Position p, ref Velocity v, ref Body b) =>
            {
                Assert.True(p.Value.X >= b.Radius && p.Value.X <= 100 - b.Radius, $"x out of bounds: {p.Value.X}");
                Assert.True(p.Value.Y >= b.Radius && p.Value.Y <= 60 - b.Radius, $"y out of bounds: {p.Value.Y}");
                if (v.Value.X < 0f) bouncedRight = true;
            });
        }

        Assert.True(bouncedRight);                            // it did turn around
        AssertConsistent(play);
    }

    [Fact]
    public void ExpiringBodies_DestroyThemselves_AndLeaveTheHashClean()
    {
        var play = new EntityPlayground(300, 200, seed: 7);
        play.SpawnBurst(new Vector2(150, 100), 50, mortal: true);        // lifetimes 3 to 8 seconds
        play.Spawn(new Vector2(10, 10), Vector2.Zero, 4f, 0);             // one immortal
        Assert.Equal(51, play.Count);

        int previous = play.Count;
        for (int i = 0; i < 60 * 9; i++)
        {
            play.Update(1f / 60f);
            Assert.True(play.Count <= previous);              // only ever shrinks
            previous = play.Count;
            if (i % 30 == 0) AssertConsistent(play);
        }

        Assert.Equal(1, play.Count);                          // only the immortal is left
        Assert.Equal(1, play.Hash.Count);
        AssertConsistent(play);
    }

    [Fact]
    public void DestroyNear_RemovesExactlyTheBodiesInRange()
    {
        var play = new EntityPlayground(500, 500);
        Entity inside = play.Spawn(new Vector2(100, 100), Vector2.Zero, 5f, 0);
        Entity touching = play.Spawn(new Vector2(130, 100), Vector2.Zero, 10f, 0);   // 30 away, reach 20 + 10
        Entity outside = play.Spawn(new Vector2(200, 100), Vector2.Zero, 5f, 0);

        Assert.Equal(2, play.DestroyNear(new Vector2(100, 100), 20f));
        Assert.False(play.World.IsAlive(inside));
        Assert.False(play.World.IsAlive(touching));
        Assert.True(play.World.IsAlive(outside));
        Assert.Equal(1, play.Count);
        Assert.Equal(0, play.DestroyNear(new Vector2(100, 100), 20f));    // nothing left there
        AssertConsistent(play);
    }

    [Fact]
    public void QueryNear_MatchesBruteForce_WhileEverythingMoves()
    {
        var play = new EntityPlayground(400, 300, seed: 99);
        play.SpawnBurst(new Vector2(200, 150), 300, mortal: false);

        var rng = new Random(5);
        for (int step = 0; step < 120; step++)
        {
            play.Update(1f / 60f);

            var center = new Vector2((float)rng.NextDouble() * 400, (float)rng.NextDouble() * 300);
            float radius = 10f + (float)rng.NextDouble() * 80f;

            var found = new List<Entity>();
            play.QueryNear(center, radius, found);

            var expected = new List<Entity>();
            play.World.Each((Entity e, ref Position p, ref Body b) =>
            {
                float reach = radius + b.Radius;
                if (Vector2.DistanceSquared(p.Value, center) <= reach * reach) expected.Add(e);
            });

            Assert.Equal(expected.Select(e => e.Id).OrderBy(x => x).ToArray(), found.Select(e => e.Id).OrderBy(x => x).ToArray());
        }
    }

    [Fact]
    public void ShrinkingTheArea_PullsBodiesBackInside()
    {
        var play = new EntityPlayground(500, 500);
        play.SpawnBurst(new Vector2(400, 400), 40, mortal: false);

        play.SetBounds(100, 80);
        play.Update(1f / 60f);

        play.World.Each((Entity e, ref Position p, ref Body b) =>
        {
            Assert.True(p.Value.X <= 100 - b.Radius + 0.001f && p.Value.Y <= 80 - b.Radius + 0.001f);
        });
        AssertConsistent(play);

        play.SetBounds(6, 6);                                  // smaller than most bodies
        play.Update(1f / 60f);                                 // must not throw or produce NaN
        play.World.Each((Entity e, ref Position p) => Assert.True(float.IsFinite(p.Value.X) && float.IsFinite(p.Value.Y)));
    }

    [Fact]
    public void SameSeed_GivesTheSameSimulation()
    {
        static List<Vector2> Run(int seed)
        {
            var play = new EntityPlayground(300, 300, seed);
            play.SpawnBurst(new Vector2(150, 150), 100, mortal: true);
            for (int i = 0; i < 200; i++) play.Update(1f / 60f);

            var positions = new List<Vector2>();
            play.World.Each((Entity e, ref Position p) => positions.Add(p.Value));
            return positions;
        }

        Assert.Equal(Run(3), Run(3));
        Assert.True(Run(3).Count != Run(4).Count || !Run(3).SequenceEqual(Run(4)));   // and seeds matter
    }

    [Fact]
    public void Clear_EmptiesBoth_AndAHugeFrameDoesNotFlingBodiesThroughWalls()
    {
        var play = new EntityPlayground(100, 100);
        play.SpawnBurst(new Vector2(50, 50), 30, mortal: true);
        play.Clear();
        Assert.Equal(0, play.Count);
        Assert.Equal(0, play.Hash.Count);

        play.Spawn(new Vector2(50, 50), new Vector2(150, 0), 5f, 0);
        play.Update(30f);                                      // a 30 second hitch
        play.Update(float.NaN);                                // garbage time is ignored
        play.Update(-1f);

        play.World.Each((Entity e, ref Position p) => Assert.True(p.Value.X >= 5f && p.Value.X <= 95f));
        AssertConsistent(play);
    }
}
