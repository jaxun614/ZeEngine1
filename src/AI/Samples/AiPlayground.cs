using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using ZeEngine.AI.Behavior;
using ZeEngine.AI.Pathfinding;
using ZeEngine.AI.Steering;
using ZeEngine.Entities;
using ZeEngine.Entities.Samples;
using ZeEngine.Grids;
using ZeEngine.Spatial;

namespace ZeEngine.AI.Samples;

/// <summary>Everything one agent's brain needs to read and write. The behavior tree runs against this.</summary>
public sealed class AgentContext
{
    public AiPlayground Playground;

    /// <summary>Where the agent is. Refreshed from the world before each tick.</summary>
    public Vector2 Position;

    /// <summary>The velocity the brain wants. The brain writes it; movement reads it.</summary>
    public Vector2 Desired;

    /// <summary>Top speed, in pixels per second.</summary>
    public float Speed;

    /// <summary>What the agent is doing, in words (for a debug display).</summary>
    public string Label = "";

    /// <summary>The route being followed, as grid cells. <see cref="PathIndex"/> is the next one to head for.</summary>
    public readonly List<GridPoint> Path = new();

    public int PathIndex;
    public float RepathTimer;
    public GridPoint LastGoal;

    public bool HasPath => PathIndex < Path.Count;

    public void ClearPath()
    {
        Path.Clear();
        PathIndex = 0;
    }
}

/// <summary>The component that makes an entity an agent: a brain plus its current velocity.</summary>
public sealed class AiAgent
{
    public readonly AgentContext Context = new();
    public BehaviorTree<AgentContext> Brain;
    public Vector2 Velocity;
}

/// <summary>
/// A complete example of the AI pieces working together, without any rendering. Agents wander a tile
/// map of walls. They patrol between random destinations, and when they can see the target (within range
/// and with nothing in the way) they chase it, planning their route with A*. Crowds spread out using
/// steering and the spatial hash.
///
/// How the pieces fit, which is the point of reading this file:
///  - the map is a <see cref="Grid{T}"/> of walls;
///  - routes come from <see cref="GridPathfinder"/> and are tidied by <see cref="PathSmoother"/>;
///  - each agent is an entity with an <see cref="AiAgent"/> component whose
///    <see cref="BehaviorTree{TContext}"/> decides what to do;
///  - the brain only says where it wants to go (<see cref="AgentContext.Desired"/>); a movement system turns
///    that into real motion with <see cref="SteeringBehaviors"/>, separation and wall collision.
/// </summary>
public sealed class AiPlayground
{
    public const float AgentRadius = 6f;
    public const float SeparationRadius = 22f;
    private const float ArriveDistance = 4f;
    private const float CatchDistance = 10f;
    private const float RepathInterval = 0.4f;

    private readonly Random _random;
    private readonly SystemGroup _systems = new();
    private readonly Func<GridPoint, bool> _isBlocked;
    private readonly Func<GridPoint, float> _cost;

    private readonly List<Entity> _nearEntities = new();
    private readonly List<Vector2> _nearPositions = new();

    public AiPlayground(int columns, int rows, float tileSize, int seed = 0)
    {
        if (columns < 1 || rows < 1) throw new ArgumentOutOfRangeException(nameof(columns), "The map needs at least one tile.");
        if (!(tileSize > 0f) || !float.IsFinite(tileSize)) throw new ArgumentOutOfRangeException(nameof(tileSize), "Tiles need a positive size.");

        Columns = columns;
        Rows = rows;
        TileSize = tileSize;
        _random = new Random(seed);

        Walls = new Grid<bool>(columns, rows);
        Pathfinder = new GridPathfinder(columns, rows);
        Hash = new SpatialHash<Entity>(Math.Max(tileSize, SeparationRadius));

        _isBlocked = IsBlocked;
        _cost = cell => IsBlocked(cell) ? float.PositiveInfinity : 1f;

        _systems.Add(new BrainSystem()).Add(new MovementSystem(this));
    }

    public int Columns { get; }
    public int Rows { get; }
    public float TileSize { get; }
    public float PixelWidth => Columns * TileSize;
    public float PixelHeight => Rows * TileSize;

    public Grid<bool> Walls { get; }
    public EntityWorld World { get; } = new();
    public SpatialHash<Entity> Hash { get; }
    public GridPathfinder Pathfinder { get; }

    /// <summary>The thing the agents look for (in the demo, the mouse cursor), in pixels.</summary>
    public Vector2 Target { get; set; }

    /// <summary>Turn this off to make the target invisible to everyone.</summary>
    public bool TargetActive { get; set; } = true;

    /// <summary>How far agents can see the target, in pixels.</summary>
    public float SightRange { get; set; } = 160f;

    public int AgentCount => World.Count;

    /// <summary>How many path searches ran during the most recent <see cref="Update"/>.</summary>
    public int PathSearchesLastUpdate { get; private set; }

    // ------------------------------------------------------------------ the map

    public bool IsBlocked(GridPoint cell) => !Walls.InBounds(cell) || Walls[cell.X, cell.Y];

    public GridPoint CellOf(Vector2 position)
        => new((int)MathF.Floor(position.X / TileSize), (int)MathF.Floor(position.Y / TileSize));

    public Vector2 CenterOf(GridPoint cell) => new((cell.X + 0.5f) * TileSize, (cell.Y + 0.5f) * TileSize);

    /// <summary>Flips a tile between wall and floor. Returns false if the cell is off the map.</summary>
    public bool ToggleWall(GridPoint cell)
    {
        if (!Walls.InBounds(cell)) return false;

        Walls[cell.X, cell.Y] = !Walls[cell.X, cell.Y];
        return true;
    }

    /// <summary>Replaces the map with random wall segments. <paramref name="density"/> is roughly the fraction of tiles that become wall.</summary>
    public void GenerateWalls(float density = 0.2f)
    {
        Walls.Fill(false);

        int segments = (int)(Columns * Rows * Math.Clamp(density, 0f, 0.6f) / 4f);
        for (int i = 0; i < segments; i++)
        {
            int x = _random.Next(Columns), y = _random.Next(Rows), length = 2 + _random.Next(5);
            bool horizontal = _random.Next(2) == 0;

            for (int step = 0; step < length; step++)
            {
                int cx = horizontal ? x + step : x, cy = horizontal ? y : y + step;
                if (Walls.InBounds(cx, cy)) Walls[cx, cy] = true;
            }
        }
    }

    /// <summary>True if nothing blocks a straight line between two points (so one can see the other).</summary>
    public bool HasLineOfSight(Vector2 from, Vector2 to) => GridLine.IsClear(CellOf(from), CellOf(to), _isBlocked);

    /// <summary>Plans a route from a position to a cell into <paramref name="path"/>. Returns false if there is none.</summary>
    public bool FindPath(Vector2 from, GridPoint goal, List<GridPoint> path)
    {
        PathSearchesLastUpdate++;

        if (!Pathfinder.TryFindPath(CellOf(from), goal, _cost, path, out _)) return false;

        PathSmoother.Simplify(path, _isBlocked);
        return true;
    }

    /// <summary>Picks a random floor tile. Returns false if it could not find one.</summary>
    public bool TryRandomOpenCell(out GridPoint cell)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            var candidate = new GridPoint(_random.Next(Columns), _random.Next(Rows));
            if (IsBlocked(candidate)) continue;

            cell = candidate;
            return true;
        }

        cell = default;
        return false;
    }

    // ------------------------------------------------------------------ agents

    /// <summary>Adds an agent standing in the middle of a floor tile. Returns false for a wall or an off-map cell.</summary>
    public bool TrySpawnAgent(GridPoint cell, out Entity entity)
    {
        entity = Entity.None;
        if (IsBlocked(cell)) return false;

        var agent = new AiAgent();
        AgentContext context = agent.Context;
        context.Playground = this;
        context.Speed = 60f + (float)_random.NextDouble() * 40f;
        context.Position = CenterOf(cell);
        agent.Brain = BuildBrain(context);

        entity = World.Create();
        World.Set(entity, new Position { Value = context.Position });
        World.Set(entity, agent);
        Hash.Insert(entity, context.Position, AgentRadius);
        return true;
    }

    /// <summary>Adds an agent on a random floor tile. Returns false if the map has no room.</summary>
    public bool TrySpawnAgentAnywhere(out Entity entity)
    {
        entity = Entity.None;
        return TryRandomOpenCell(out GridPoint cell) && TrySpawnAgent(cell, out entity);
    }

    public void ClearAgents()
    {
        World.Clear();
        Hash.Clear();
    }

    public void Update(float deltaSeconds)
    {
        if (!(deltaSeconds >= 0f) || !float.IsFinite(deltaSeconds)) return;

        PathSearchesLastUpdate = 0;
        _systems.Update(World, Math.Min(deltaSeconds, 0.1f));   // a long hitch must not teleport anyone
    }

    // ------------------------------------------------------------------ the brain

    private BehaviorTree<AgentContext> BuildBrain(AgentContext context)
    {
        // Seeing the target: close enough, and nothing in the way.
        var canSee = new ConditionNode<AgentContext>(c =>
            TargetActive
            && Vector2.DistanceSquared(c.Position, Target) <= SightRange * SightRange
            && HasLineOfSight(c.Position, Target));

        var chase = new ActionNode<AgentContext>((c, dt) =>
        {
            c.Label = "Chasing";

            if (Vector2.DistanceSquared(c.Position, Target) <= CatchDistance * CatchDistance)
                return NodeStatus.Success;                                   // caught it: stand still

            GridPoint goal = CellOf(Target);
            c.RepathTimer -= dt;

            if (c.RepathTimer <= 0f || goal != c.LastGoal)
            {
                c.RepathTimer = RepathInterval;
                c.LastGoal = goal;

                if (!FindPath(c.Position, goal, c.Path))
                {
                    c.ClearPath();
                    return NodeStatus.Failure;                               // no way there: let patrolling take over
                }

                c.PathIndex = Math.Min(1, c.Path.Count);                     // [0] is the cell we are already in
            }

            // At the end of the route, close the last gap directly: the target is in plain sight.
            if (FollowPath(c)) c.Desired = SteeringBehaviors.Seek(c.Position, Target, c.Speed);

            return NodeStatus.Running;
        }, onReset: context.ClearPath);

        var pickDestination = new ActionNode<AgentContext>((c, dt) =>
        {
            c.Label = "Patrolling";
            if (!TryRandomOpenCell(out GridPoint destination)) return NodeStatus.Failure;
            if (!FindPath(c.Position, destination, c.Path)) return NodeStatus.Failure;

            c.PathIndex = Math.Min(1, c.Path.Count);
            return NodeStatus.Success;
        });

        var walk = new ActionNode<AgentContext>((c, dt) => FollowPath(c) ? NodeStatus.Success : NodeStatus.Running,
                                                onReset: context.ClearPath);

        var rest = new ActionNode<AgentContext>((c, dt) =>
        {
            c.Label = "Waiting";
            return NodeStatus.Success;
        });

        // Chasing outranks patrolling, and being "reactive" is what lets it interrupt a patrol in progress.
        return new BehaviorTree<AgentContext>(
            new Selector<AgentContext>(reactive: true,
                new Sequence<AgentContext>(reactive: true, canSee, chase),
                new Sequence<AgentContext>(pickDestination, walk, rest, new WaitNode<AgentContext>(1.5f))));
    }

    /// <summary>Heads for the next waypoint. Returns true when the whole path has been walked.</summary>
    private bool FollowPath(AgentContext c)
    {
        while (c.PathIndex < c.Path.Count)
        {
            Vector2 waypoint = CenterOf(c.Path[c.PathIndex]);

            if (Vector2.DistanceSquared(c.Position, waypoint) <= ArriveDistance * ArriveDistance)
            {
                c.PathIndex++;
                continue;
            }

            c.Desired = SteeringBehaviors.Seek(c.Position, waypoint, c.Speed);
            return false;
        }

        return true;
    }

    // ------------------------------------------------------------------ systems

    /// <summary>Lets every agent think: it reads the world and writes what it wants to do.</summary>
    private sealed class BrainSystem : ISystem
    {
        public void Update(EntityWorld world, float deltaSeconds)
        {
            world.Each((Entity e, ref Position position, ref AiAgent agent) =>
            {
                AgentContext context = agent.Context;
                context.Position = position.Value;
                context.Desired = Vector2.Zero;     // stand still unless the brain says otherwise
                agent.Brain.Tick(context, deltaSeconds);
            });
        }
    }

    /// <summary>Turns what each brain wants into actual movement, keeping agents out of walls and out of each other.</summary>
    private sealed class MovementSystem : ISystem
    {
        private readonly AiPlayground _owner;

        public MovementSystem(AiPlayground owner) => _owner = owner;

        public void Update(EntityWorld world, float deltaSeconds)
        {
            AiPlayground play = _owner;

            world.Each((Entity e, ref Position position, ref AiAgent agent) =>
            {
                AgentContext context = agent.Context;
                Vector2 here = position.Value;

                // Who is crowding me? (The hash also returns me, so skip myself.)
                play._nearEntities.Clear();
                play._nearPositions.Clear();
                play.Hash.QueryCircle(here, SeparationRadius, play._nearEntities);

                foreach (Entity other in play._nearEntities)
                {
                    if (other == e) continue;
                    if (play.Hash.TryGetPosition(other, out Vector2 otherPosition)) play._nearPositions.Add(otherPosition);
                }

                Vector2 push = SteeringBehaviors.Separation(here, play._nearPositions, SeparationRadius);
                Vector2 wanted = context.Desired + push * (context.Speed * 0.8f);

                agent.Velocity = SteeringBehaviors.Accelerate(agent.Velocity, wanted, context.Speed * 8f * deltaSeconds);
                agent.Velocity = SteeringBehaviors.Truncate(agent.Velocity, context.Speed * 1.3f);

                Vector2 next = here + agent.Velocity * deltaSeconds;
                bool startedInWall = play.IsBlocked(play.CellOf(here));   // e.g. a wall was just built on top of it

                // Try the full step; if a wall is in the way, slide along it one axis at a time.
                if (play.CanStand(next, startedInWall)) here = next;
                else if (play.CanStand(new Vector2(next.X, here.Y), startedInWall)) here = new Vector2(next.X, here.Y);
                else if (play.CanStand(new Vector2(here.X, next.Y), startedInWall)) here = new Vector2(here.X, next.Y);
                else agent.Velocity = Vector2.Zero;

                position.Value = here;
                play.Hash.Move(e, here);
            });
        }
    }

    private bool CanStand(Vector2 position, bool allowWalls) => allowWalls || !IsBlocked(CellOf(position));
}
