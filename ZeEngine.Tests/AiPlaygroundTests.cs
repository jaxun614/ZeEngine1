using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Xunit;
using ZeEngine.AI.Samples;
using ZeEngine.Entities;
using ZeEngine.Entities.Samples;
using ZeEngine.Grids;

namespace ZeEngine.Tests;

public sealed class AiPlaygroundTests
{
    private const float Step = 1f / 60f;

    private static void Run(AiPlayground play, float seconds)
    {
        int ticks = (int)(seconds / Step);
        for (int i = 0; i < ticks; i++) play.Update(Step);
    }

    private static string LabelOf(AiPlayground play, Entity e) => play.World.Get<AiAgent>(e).Context.Label;
    private static Vector2 PositionOf(AiPlayground play, Entity e) => play.World.Get<Position>(e).Value;

    private static Entity Spawn(AiPlayground play, int x, int y)
    {
        Assert.True(play.TrySpawnAgent(new GridPoint(x, y), out Entity e));
        return e;
    }

    private static void AssertConsistent(AiPlayground play)
    {
        Assert.Equal(play.World.Count, play.Hash.Count);

        play.World.Each((Entity e, ref Position p) =>
        {
            Assert.True(play.Hash.TryGetPosition(e, out Vector2 hashed));
            Assert.True(hashed == p.Value);
        });
    }

    [Fact]
    public void Agents_NeverEndUpInsideWalls_OrOffTheMap_OrOutOfSyncWithTheHash()
    {
        var play = new AiPlayground(30, 20, 24f, seed: 11);
        play.GenerateWalls(0.25f);
        for (int i = 0; i < 25; i++) play.TrySpawnAgentAnywhere(out _);
        Assert.True(play.AgentCount > 20);

        var rng = new Random(4);
        for (int tick = 0; tick < 1500; tick++)
        {
            if (tick % 50 == 0) play.Target = new Vector2((float)rng.NextDouble() * play.PixelWidth, (float)rng.NextDouble() * play.PixelHeight);
            play.Update(Step);

            if (tick % 30 != 0) continue;

            play.World.Each((Entity e, ref Position p) =>
            {
                Assert.True(float.IsFinite(p.Value.X) && float.IsFinite(p.Value.Y));
                Assert.False(play.IsBlocked(play.CellOf(p.Value)), $"agent at {p.Value} is inside a wall");
            });
            AssertConsistent(play);
        }
    }

    [Fact]
    public void AnAgentThatSeesTheTarget_ChasesItDown()
    {
        var play = new AiPlayground(20, 12, 24f, seed: 1);
        Entity agent = Spawn(play, 2, 6);
        play.Target = play.CenterOf(new GridPoint(8, 6)) + new Vector2(11f, 11f);   // 144+ px away, off-centre in its tile

        play.Update(Step);
        Assert.Equal("Chasing", LabelOf(play, agent));

        Run(play, 3f);
        Assert.True(Vector2.Distance(PositionOf(play, agent), play.Target) < 14f, "it should have caught up with the target");
    }

    [Fact]
    public void TheTargetIsInvisibleThroughWalls_UntilAGapOpens()
    {
        var play = new AiPlayground(20, 12, 24f, seed: 2);

        // Box the agent into a single cell with walls on all eight sides.
        Entity agent = Spawn(play, 3, 6);
        for (int y = 5; y <= 7; y++)
            for (int x = 2; x <= 4; x++)
                if (!(x == 3 && y == 6)) Assert.True(play.ToggleWall(new GridPoint(x, y)));

        play.Target = play.CenterOf(new GridPoint(8, 6));                 // 120 px away, but walled off
        Vector2 start = PositionOf(play, agent);

        for (int i = 0; i < 90; i++)
        {
            play.Update(Step);
            Assert.True(LabelOf(play, agent) != "Chasing");
        }

        Assert.True(Vector2.Distance(start, PositionOf(play, agent)) < 1f);   // it is trapped, and stays put

        play.ToggleWall(new GridPoint(4, 6));                             // knock out the east wall
        play.Update(Step);
        Assert.Equal("Chasing", LabelOf(play, agent));

        Run(play, 4f);
        Assert.True(Vector2.Distance(PositionOf(play, agent), play.Target) < 14f);
    }

    [Fact]
    public void WithNothingInSight_AgentsPatrolAndPauseBetweenTrips()
    {
        var play = new AiPlayground(24, 16, 24f, seed: 3) { TargetActive = false };
        Entity agent = Spawn(play, 12, 8);

        var cells = new HashSet<GridPoint>();
        var labels = new HashSet<string>();

        for (int i = 0; i < 60 * 25; i++)
        {
            play.Update(Step);
            cells.Add(play.CellOf(PositionOf(play, agent)));
            labels.Add(LabelOf(play, agent));
        }

        Assert.True(cells.Count >= 8, $"it only visited {cells.Count} cells");
        Assert.True(labels.Contains("Patrolling"));
        Assert.True(labels.Contains("Waiting"));
        Assert.False(labels.Contains("Chasing"));
    }

    [Fact]
    public void Chasing_InterruptsAPatrol_AndPatrollingResumesWhenTheTargetIsLost()
    {
        var play = new AiPlayground(24, 16, 24f, seed: 5) { TargetActive = false };
        Entity agent = Spawn(play, 12, 8);
        Run(play, 2f);
        Assert.Equal("Patrolling", LabelOf(play, agent));

        // The target appears right next to the agent, in the open.
        Vector2 near = PositionOf(play, agent) + new Vector2(50f, 0f);
        play.Target = play.IsBlocked(play.CellOf(near)) ? PositionOf(play, agent) + new Vector2(-50f, 0f) : near;
        play.TargetActive = true;
        play.Update(Step);
        Assert.Equal("Chasing", LabelOf(play, agent));

        play.TargetActive = false;                                        // and vanishes
        play.Update(Step);
        Assert.Equal("Patrolling", LabelOf(play, agent));
    }

    [Fact]
    public void AnAgentStandingWhereAWallIsBuilt_CanWalkOut()
    {
        var play = new AiPlayground(20, 12, 24f, seed: 6) { TargetActive = false };
        Entity agent = Spawn(play, 5, 5);
        play.ToggleWall(new GridPoint(5, 5));                             // a wall appears on top of it
        Assert.True(play.IsBlocked(play.CellOf(PositionOf(play, agent))));

        Run(play, 3f);
        Assert.False(play.IsBlocked(play.CellOf(PositionOf(play, agent))));
    }

    [Fact]
    public void ACrowdStartedOnOneSpot_SpreadsOut()
    {
        var play = new AiPlayground(24, 16, 24f, seed: 7) { TargetActive = false };
        var crowd = new List<Entity>();
        for (int i = 0; i < 6; i++) crowd.Add(Spawn(play, 12, 8));      // all on the same tile

        Run(play, 1.5f);

        float closest = float.MaxValue;
        for (int a = 0; a < crowd.Count; a++)
            for (int b = a + 1; b < crowd.Count; b++)
                closest = Math.Min(closest, Vector2.Distance(PositionOf(play, crowd[a]), PositionOf(play, crowd[b])));

        Assert.True(closest > 3f, $"two agents are still only {closest} apart");
        AssertConsistent(play);
    }

    [Fact]
    public void ChasingDoesNotSearchForAPathEveryFrame()
    {
        var play = new AiPlayground(20, 12, 24f, seed: 8);
        Spawn(play, 2, 6);
        play.Target = play.CenterOf(new GridPoint(9, 6)) + new Vector2(11f, 11f);   // far corner of its tile: 15 px from the center

        int searches = 0;
        for (int i = 0; i < 60 * 5; i++)
        {
            play.Update(Step);
            searches += play.PathSearchesLastUpdate;
        }

        Assert.True(searches >= 1);
        Assert.True(searches <= 14, $"{searches} searches in 5 seconds is too many for one agent");
    }

    [Fact]
    public void SameSeed_GivesTheSameWorld()
    {
        static List<Vector2> Simulate()
        {
            var play = new AiPlayground(30, 20, 24f, seed: 21);
            play.GenerateWalls(0.2f);
            for (int i = 0; i < 12; i++) play.TrySpawnAgentAnywhere(out _);
            play.Target = new Vector2(300, 200);
            Run(play, 5f);

            var result = new List<Vector2>();
            play.World.Each((Entity e, ref Position p) => result.Add(p.Value));
            return result;
        }

        Assert.Equal(Simulate(), Simulate());
    }

    [Fact]
    public void BadInput_IsRefused_AndAFullMapHasNoRoom()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AiPlayground(0, 5, 24f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AiPlayground(5, 5, 0f));

        var play = new AiPlayground(6, 6, 24f);
        Assert.True(play.ToggleWall(new GridPoint(2, 2)));
        Assert.False(play.ToggleWall(new GridPoint(-1, 0)));
        Assert.False(play.TrySpawnAgent(new GridPoint(2, 2), out Entity inWall));     // a wall
        Assert.True(inWall.IsNone);
        Assert.False(play.TrySpawnAgent(new GridPoint(9, 9), out _));                  // off the map
        Assert.Equal(0, play.AgentCount);

        play.Walls.Fill(true);
        Assert.False(play.TrySpawnAgentAnywhere(out _));

        play.Walls.Fill(false);
        Spawn(play, 1, 1);
        Spawn(play, 3, 3);
        play.ClearAgents();
        Assert.Equal(0, play.AgentCount);
        Assert.Equal(0, play.Hash.Count);

        play.Update(float.NaN);                                                        // garbage time is ignored
        play.Update(-5f);
    }
}
