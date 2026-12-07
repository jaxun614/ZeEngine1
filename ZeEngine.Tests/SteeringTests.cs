using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Xunit;
using ZeEngine.AI.Steering;

namespace ZeEngine.Tests;

public sealed class SteeringTests
{
    private static bool Near(float a, float b) => Math.Abs(a - b) < 0.001f;
    private static bool Near(Vector2 a, Vector2 b) => Near(a.X, b.X) && Near(a.Y, b.Y);

    [Fact]
    public void Seek_And_Flee_PointOppositeWays_AtFullSpeed()
    {
        Vector2 seek = SteeringBehaviors.Seek(new Vector2(0, 0), new Vector2(30, 40), 10f);
        Assert.True(Near(seek, new Vector2(6f, 8f)));
        Assert.True(Near(seek.Length(), 10f));

        Vector2 flee = SteeringBehaviors.Flee(new Vector2(0, 0), new Vector2(30, 40), 10f);
        Assert.True(Near(flee, new Vector2(-6f, -8f)));

        Assert.True(SteeringBehaviors.Seek(new Vector2(5, 5), new Vector2(5, 5), 10f) == Vector2.Zero);   // already there
        Assert.True(SteeringBehaviors.Flee(new Vector2(5, 5), new Vector2(5, 5), 10f) == Vector2.Zero);
    }

    [Fact]
    public void Arrive_SlowsDownNearTheTarget_AndStopsInsideTheStopDistance()
    {
        var target = new Vector2(100, 0);

        Assert.True(Near(SteeringBehaviors.Arrive(Vector2.Zero, target, 50f, 40f).Length(), 50f));            // far: full speed
        Assert.True(Near(SteeringBehaviors.Arrive(new Vector2(80, 0), target, 50f, 40f).Length(), 25f));      // 20 of 40 left: half speed
        Assert.True(SteeringBehaviors.Arrive(target, target, 50f, 40f) == Vector2.Zero);

        // With a stop distance of 10, it halts there, and speed falls to zero smoothly as it approaches.
        Assert.True(SteeringBehaviors.Arrive(new Vector2(95, 0), target, 50f, 40f, 10f) == Vector2.Zero);
        float nearStop = SteeringBehaviors.Arrive(new Vector2(88, 0), target, 50f, 40f, 10f).Length();
        Assert.True(nearStop > 0f && nearStop < 10f);
    }

    [Fact]
    public void Separation_PushesAwayFromCloseNeighbors_HarderWhenCloser()
    {
        var neighbors = new List<Vector2> { new Vector2(10, 0) };
        Vector2 far = SteeringBehaviors.Separation(new Vector2(0, 0), neighbors, 40f);
        Assert.True(far.X < 0f && Near(far.Y, 0f));                        // pushed left, away from the neighbor on the right

        Vector2 close = SteeringBehaviors.Separation(new Vector2(5, 0), neighbors, 40f);
        Assert.True(close.Length() > far.Length());

        Assert.True(SteeringBehaviors.Separation(new Vector2(0, 0), new List<Vector2> { new Vector2(40, 0) }, 40f) == Vector2.Zero);   // just out of range
        Assert.True(SteeringBehaviors.Separation(new Vector2(0, 0), new List<Vector2>(), 40f) == Vector2.Zero);
        Assert.True(SteeringBehaviors.Separation(new Vector2(0, 0), neighbors, 0f) == Vector2.Zero);

        // Neighbors on opposite sides cancel out.
        Vector2 squeezed = SteeringBehaviors.Separation(Vector2.Zero, new List<Vector2> { new Vector2(10, 0), new Vector2(-10, 0) }, 40f);
        Assert.True(Near(squeezed, Vector2.Zero));

        // Two characters on exactly the same spot are still pushed apart.
        Vector2 stacked = SteeringBehaviors.Separation(new Vector2(3, 3), new List<Vector2> { new Vector2(3, 3) }, 10f);
        Assert.True(stacked.Length() > 0.5f);

        Assert.Throws<ArgumentNullException>(() => SteeringBehaviors.Separation(Vector2.Zero, null, 5f));
    }

    [Fact]
    public void Truncate_And_Accelerate_LimitHowFastThingsChange()
    {
        Assert.True(Near(SteeringBehaviors.Truncate(new Vector2(30, 40), 10f).Length(), 10f));
        Assert.True(SteeringBehaviors.Truncate(new Vector2(3, 4), 10f) == new Vector2(3, 4));      // already short enough

        // Velocity eases toward the wish by no more than maxChange per call.
        Vector2 velocity = Vector2.Zero;
        Vector2 wish = new Vector2(100, 0);
        velocity = SteeringBehaviors.Accelerate(velocity, wish, 30f);
        Assert.True(Near(velocity, new Vector2(30, 0)));
        for (int i = 0; i < 10; i++) velocity = SteeringBehaviors.Accelerate(velocity, wish, 30f);
        Assert.True(Near(velocity, wish));                                  // arrives exactly, never overshoots

        // A turn takes time: reversing direction is limited too.
        Vector2 turned = SteeringBehaviors.Accelerate(new Vector2(50, 0), new Vector2(-50, 0), 20f);
        Assert.True(Near(turned, new Vector2(30, 0)));
    }
}
