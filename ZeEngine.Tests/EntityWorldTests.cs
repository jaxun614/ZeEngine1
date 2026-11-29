using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using ZeEngine.Entities;

namespace ZeEngine.Tests;

public sealed class EntityWorldTests
{
    private struct Position { public int X, Y; }
    private struct Velocity { public int Dx, Dy; }
    private struct Health { public int Points; }
    private struct Tag { }

    [Fact]
    public void NewEntities_AreAlive_AndNoneIsNot()
    {
        var world = new EntityWorld();
        Entity a = world.Create();
        Entity b = world.Create();

        Assert.True(world.IsAlive(a));
        Assert.True(world.IsAlive(b));
        Assert.True(a != b);
        Assert.Equal(2, world.Count);
        Assert.False(world.IsAlive(Entity.None));
        Assert.True(Entity.None.IsNone);
        Assert.False(a.IsNone);
    }

    [Fact]
    public void Destroy_KillsTheEntity_AndAStaleHandleStaysDeadWhenTheSlotIsReused()
    {
        var world = new EntityWorld();
        Entity old = world.Create();
        world.Set(old, new Health { Points = 5 });

        Assert.True(world.Destroy(old));
        Assert.False(world.IsAlive(old));
        Assert.False(world.Destroy(old));          // already gone
        Assert.Equal(0, world.Count);

        Entity fresh = world.Create();             // reuses the slot
        Assert.Equal(old.Id, fresh.Id);
        Assert.True(old.Generation != fresh.Generation);
        Assert.True(world.IsAlive(fresh));
        Assert.False(world.IsAlive(old));          // the old handle must not alias the new entity
        Assert.False(world.Has<Health>(fresh));    // and the new entity inherits nothing
        Assert.False(world.Has<Health>(old));
    }

    [Fact]
    public void Components_AddReadReplaceRemove()
    {
        var world = new EntityWorld();
        Entity e = world.Create();

        Assert.False(world.Has<Position>(e));
        world.Set(e, new Position { X = 1, Y = 2 });
        Assert.True(world.Has<Position>(e));
        Assert.Equal(1, world.Get<Position>(e).X);

        world.Set(e, new Position { X = 9, Y = 9 });            // replace
        Assert.Equal(9, world.Get<Position>(e).X);

        world.Get<Position>(e).Y = 42;                           // edit in place through the ref
        Assert.True(world.TryGet(e, out Position p));
        Assert.Equal(42, p.Y);

        Assert.True(world.Remove<Position>(e));
        Assert.False(world.Remove<Position>(e));
        Assert.False(world.Has<Position>(e));
        Assert.False(world.TryGet(e, out Position _));
    }

    [Fact]
    public void Get_Throws_ForAMissingComponentOrADeadEntity()
    {
        var world = new EntityWorld();
        Entity e = world.Create();

        Assert.Throws<InvalidOperationException>(() => world.Get<Position>(e));

        world.Set(e, new Position());
        world.Destroy(e);
        Assert.Throws<InvalidOperationException>(() => world.Get<Position>(e));
    }

    [Fact]
    public void Set_OnADeadEntity_DoesNothing()
    {
        var world = new EntityWorld();
        Entity e = world.Create();
        world.Destroy(e);

        world.Set(e, new Health { Points = 1 });
        Entity fresh = world.Create();                           // same slot
        Assert.False(world.Has<Health>(fresh));
    }

    [Fact]
    public void Removing_AMiddleComponent_LeavesTheOthersIntact()
    {
        var world = new EntityWorld();
        var entities = new List<Entity>();
        for (int i = 0; i < 10; i++)
        {
            Entity e = world.Create();
            world.Set(e, new Health { Points = i * 10 });
            entities.Add(e);
        }

        world.Remove<Health>(entities[3]);
        world.Remove<Health>(entities[0]);
        world.Destroy(entities[9]);

        for (int i = 0; i < 10; i++)
        {
            bool shouldHave = i != 3 && i != 0 && i != 9;
            Assert.Equal(shouldHave, world.Has<Health>(entities[i]));
            if (shouldHave) Assert.Equal(i * 10, world.Get<Health>(entities[i]).Points);
        }
    }

    [Fact]
    public void Each_VisitsOnlyEntitiesWithEveryComponent_AndRefsChangeStoredValues()
    {
        var world = new EntityWorld();
        Entity movingA = world.Create();
        Entity movingB = world.Create();
        Entity still = world.Create();
        Entity onlyVelocity = world.Create();

        foreach (Entity e in new[] { movingA, movingB, still })
            world.Set(e, new Position { X = 0, Y = 0 });
        world.Set(movingA, new Velocity { Dx = 1, Dy = 2 });
        world.Set(movingB, new Velocity { Dx = 3, Dy = 4 });
        world.Set(onlyVelocity, new Velocity { Dx = 99, Dy = 99 });

        int visited = 0;
        world.Each((Entity e, ref Position p, ref Velocity v) =>
        {
            visited++;
            p.X += v.Dx;
            p.Y += v.Dy;
        });

        Assert.Equal(2, visited);
        Assert.Equal(1, world.Get<Position>(movingA).X);
        Assert.Equal(4, world.Get<Position>(movingB).Y);
        Assert.Equal(0, world.Get<Position>(still).X);
    }

    [Fact]
    public void Each_WithThreeComponents_AndWithNoneRegistered()
    {
        var world = new EntityWorld();
        int visited = 0;

        world.Each((Entity e, ref Position p) => visited++);       // nothing exists yet: harmless
        Assert.Equal(0, visited);

        Entity full = world.Create();
        world.Set(full, new Position());
        world.Set(full, new Velocity());
        world.Set(full, new Tag());
        Entity partial = world.Create();
        world.Set(partial, new Position());
        world.Set(partial, new Velocity());

        world.Each((Entity e, ref Position p, ref Velocity v, ref Tag t) =>
        {
            Assert.True(e == full);
            visited++;
        });
        Assert.Equal(1, visited);
    }

    [Fact]
    public void Destroying_InsideAQuery_IsImmediatelyDead_SkippedLater_AndCleanedUpAfterwards()
    {
        var world = new EntityWorld();
        var all = new List<Entity>();
        for (int i = 0; i < 5; i++)
        {
            Entity e = world.Create();
            world.Set(e, new Health { Points = i });
            all.Add(e);
        }

        var seen = new List<int>();
        world.Each((Entity e, ref Health h) =>
        {
            seen.Add(h.Points);
            if (h.Points == 0)
            {
                // Kill everyone, including ones not visited yet.
                foreach (Entity other in all) world.Destroy(other);
                Assert.False(world.IsAlive(all[4]));       // dead at once
            }
        });

        Assert.Equal(new[] { 0 }, seen.ToArray());          // the rest were skipped
        Assert.Equal(0, world.Count);
        Assert.False(world.IsIterating);

        Entity fresh = world.Create();
        Assert.False(world.Has<Health>(fresh));             // the components really were removed
    }

    [Fact]
    public void AddingAndRemoving_InsideAQuery_TakeEffectWhenItEnds()
    {
        var world = new EntityWorld();
        Entity a = world.Create();
        Entity b = world.Create();
        world.Set(a, new Position());
        world.Set(b, new Position());
        world.Set(b, new Health { Points = 7 });

        int visits = 0;
        world.Each((Entity e, ref Position p) =>
        {
            visits++;
            world.Set(a, new Health { Points = 1 });        // new component: deferred
            world.Remove<Health>(b);                         // removal: deferred
            world.Set(b, new Position { X = 5 });            // replacing an existing one: immediate
        });

        Assert.Equal(2, visits);                              // added components did not add visits
        Assert.True(world.Has<Health>(a));
        Assert.False(world.Has<Health>(b));
        Assert.Equal(5, world.Get<Position>(b).X);
    }

    [Fact]
    public void Creating_InsideAQuery_IsAllowed_AndNestedQueriesWork()
    {
        var world = new EntityWorld();
        for (int i = 0; i < 3; i++) world.Set(world.Create(), new Position { X = i });

        int pairs = 0;
        world.Each((Entity outer, ref Position po) =>
        {
            world.Create();                                   // growing the entity table mid-query
            world.Each((Entity inner, ref Position pi) => pairs++);
        });

        Assert.Equal(9, pairs);
        Assert.Equal(6, world.Count);
    }

    [Fact]
    public void Clear_RemovesEverything_ButNotFromInsideAQuery()
    {
        var world = new EntityWorld();
        Entity e = world.Create();
        world.Set(e, new Health());

        world.Clear();
        Assert.Equal(0, world.Count);
        Assert.False(world.IsAlive(e));

        world.Set(world.Create(), new Health());
        world.Each((Entity x, ref Health h) => Assert.Throws<InvalidOperationException>(() => world.Clear()));
    }

    [Fact]
    public void Collect_ListsLivingEntitiesWithTheComponent()
    {
        var world = new EntityWorld();
        Entity a = world.Create();
        Entity b = world.Create();
        Entity c = world.Create();
        world.Set(a, new Tag());
        world.Set(b, new Tag());
        world.Destroy(b);
        world.Set(c, new Health());

        var found = new List<Entity>();
        world.Collect<Tag>(found);
        Assert.Equal(1, found.Count);
        Assert.True(found[0] == a);
    }

    [Fact]
    public void Systems_RunInOrder_AndMayChangeTheGroupWhileRunning()
    {
        var world = new EntityWorld();
        var log = new List<string>();
        var group = new SystemGroup();
        var late = new Recorder("late", log);

        group.Add(new Recorder("first", log, () => group.Add(late)))   // adds a system mid-pass
             .Add(new Recorder("second", log));

        group.Update(world, 0.016f);
        Assert.Equal(new[] { "first", "second" }, log.ToArray());      // "late" waits for the next pass

        log.Clear();
        group.Update(world, 0.016f);
        Assert.Equal(new[] { "first", "second", "late" }, log.Take(3).ToArray());
        Assert.True(group.Remove(late));
        Assert.Throws<ArgumentNullException>(() => group.Add(null));
    }

    private sealed class Recorder : ISystem
    {
        private readonly string _name;
        private readonly List<string> _log;
        private readonly Action _extra;

        public Recorder(string name, List<string> log, Action extra = null)
        {
            _name = name;
            _log = log;
            _extra = extra;
        }

        public void Update(EntityWorld world, float deltaSeconds)
        {
            _log.Add(_name);
            Assert.True(deltaSeconds > 0f);
            _extra?.Invoke();
        }
    }

    [Fact]
    public void RandomOperations_MatchASimpleModel()
    {
        // Do thousands of random operations on the real world and on a plain Dictionary, then compare.
        var rng = new Random(12345);
        var world = new EntityWorld();
        var model = new Dictionary<Entity, (int? Health, int? Position)>();
        var handles = new List<Entity>();

        for (int step = 0; step < 20_000; step++)
        {
            int op = rng.Next(100);

            if (op < 25 || handles.Count == 0)
            {
                Entity e = world.Create();
                handles.Add(e);
                model[e] = (null, null);
            }
            else
            {
                Entity e = handles[rng.Next(handles.Count)];     // may be a dead handle on purpose
                bool alive = model.ContainsKey(e);
                Assert.Equal(alive, world.IsAlive(e));

                if (op < 40)
                {
                    Assert.Equal(alive, world.Destroy(e));
                    model.Remove(e);
                }
                else if (op < 60)
                {
                    int v = rng.Next(1000);
                    world.Set(e, new Health { Points = v });
                    if (alive) model[e] = (v, model[e].Position);
                }
                else if (op < 75)
                {
                    int v = rng.Next(1000);
                    world.Set(e, new Position { X = v });
                    if (alive) model[e] = (model[e].Health, v);
                }
                else if (op < 90)
                {
                    bool had = alive && model[e].Health.HasValue;
                    Assert.Equal(had, world.Remove<Health>(e));
                    if (alive) model[e] = (null, model[e].Position);
                }
                else
                {
                    bool had = alive && model[e].Position.HasValue;
                    Assert.Equal(had, world.Remove<Position>(e));
                    if (alive) model[e] = (model[e].Health, null);
                }
            }

            if (step % 500 == 0) CompareWithModel(world, model, handles);
        }

        CompareWithModel(world, model, handles);
    }

    private static void CompareWithModel(EntityWorld world, Dictionary<Entity, (int? Health, int? Position)> model, List<Entity> handles)
    {
        Assert.Equal(model.Count, world.Count);

        foreach (Entity e in handles)
        {
            bool alive = model.TryGetValue(e, out var expected);
            Assert.Equal(alive, world.IsAlive(e));
            Assert.Equal(alive && expected.Health.HasValue, world.Has<Health>(e));
            Assert.Equal(alive && expected.Position.HasValue, world.Has<Position>(e));
            if (alive && expected.Health.HasValue) Assert.Equal(expected.Health.Value, world.Get<Health>(e).Points);
            if (alive && expected.Position.HasValue) Assert.Equal(expected.Position.Value, world.Get<Position>(e).X);
        }

        int healthCount = 0;
        world.Each((Entity e, ref Health h) => healthCount++);
        Assert.Equal(model.Values.Count(v => v.Health.HasValue), healthCount);

        int both = 0;
        world.Each((Entity e, ref Health h, ref Position p) => both++);
        Assert.Equal(model.Values.Count(v => v.Health.HasValue && v.Position.HasValue), both);
    }
}
