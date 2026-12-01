using System;
using System.Collections.Generic;
using Xunit;
using ZeEngine.AI.Behavior;

namespace ZeEngine.Tests;

public sealed class BehaviorTests
{
    private sealed class Ctx
    {
        public List<string> Log = new();
        public int Counter;
        public bool Flag;
    }

    private static ActionNode<Ctx> Act(string name, NodeStatus result)
        => new((c, dt) => { c.Log.Add(name); return result; });

    private static ActionNode<Ctx> RunForTicks(string name, int ticks)
    {
        int left = ticks;
        return new ActionNode<Ctx>((c, dt) =>
        {
            c.Log.Add(name);
            if (--left > 0) return NodeStatus.Running;
            left = ticks;                                   // a finished node starts fresh
            return NodeStatus.Success;
        }, onReset: () => left = ticks);                    // and so does one that was interrupted
    }

    // ------------------------------------------------------------ leaves and decorators

    [Fact]
    public void ConditionAndAction_ReportTheirResults()
    {
        var c = new Ctx { Flag = true };
        Assert.Equal(NodeStatus.Success, new ConditionNode<Ctx>(x => x.Flag).Tick(c, 0.1f));
        c.Flag = false;
        Assert.Equal(NodeStatus.Failure, new ConditionNode<Ctx>(x => x.Flag).Tick(c, 0.1f));
        Assert.Equal(NodeStatus.Running, Act("a", NodeStatus.Running).Tick(c, 0.1f));

        Assert.Throws<ArgumentNullException>(() => new ActionNode<Ctx>(null));
        Assert.Throws<ArgumentNullException>(() => new ConditionNode<Ctx>(null));
    }

    [Fact]
    public void Wait_RunsUntilTheTimeIsUp_ThenStartsFresh()
    {
        var wait = new WaitNode<Ctx>(1f);
        var c = new Ctx();

        Assert.Equal(NodeStatus.Running, wait.Tick(c, 0.4f));
        Assert.Equal(NodeStatus.Running, wait.Tick(c, 0.4f));
        Assert.Equal(NodeStatus.Success, wait.Tick(c, 0.4f));       // 1.2 s in
        Assert.Equal(NodeStatus.Running, wait.Tick(c, 0.4f));       // and it begins again

        wait.Reset();
        Assert.Equal(NodeStatus.Running, wait.Tick(c, 0.9f));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WaitNode<Ctx>(-1f));
        Assert.Equal(NodeStatus.Success, new WaitNode<Ctx>(0f).Tick(c, 0f));
    }

    [Fact]
    public void Inverter_AndSucceeder_ChangeTheAnswer_ButNotRunning()
    {
        var c = new Ctx();
        Assert.Equal(NodeStatus.Failure, new InverterNode<Ctx>(Act("a", NodeStatus.Success)).Tick(c, 0));
        Assert.Equal(NodeStatus.Success, new InverterNode<Ctx>(Act("a", NodeStatus.Failure)).Tick(c, 0));
        Assert.Equal(NodeStatus.Running, new InverterNode<Ctx>(Act("a", NodeStatus.Running)).Tick(c, 0));

        Assert.Equal(NodeStatus.Success, new SucceederNode<Ctx>(Act("a", NodeStatus.Failure)).Tick(c, 0));
        Assert.Equal(NodeStatus.Success, new SucceederNode<Ctx>(Act("a", NodeStatus.Success)).Tick(c, 0));
        Assert.Equal(NodeStatus.Running, new SucceederNode<Ctx>(Act("a", NodeStatus.Running)).Tick(c, 0));
    }

    [Fact]
    public void Repeater_CountsSuccesses_OrRunsForever_AndFailsWithItsChild()
    {
        var c = new Ctx();

        var twice = new RepeaterNode<Ctx>(new ActionNode<Ctx>((x, dt) => { x.Counter++; return NodeStatus.Success; }), 2);
        Assert.Equal(NodeStatus.Running, twice.Tick(c, 0));
        Assert.Equal(NodeStatus.Success, twice.Tick(c, 0));
        Assert.Equal(2, c.Counter);
        Assert.Equal(NodeStatus.Running, twice.Tick(c, 0));          // counting restarted

        var forever = new RepeaterNode<Ctx>(Act("x", NodeStatus.Success));
        for (int i = 0; i < 50; i++) Assert.Equal(NodeStatus.Running, forever.Tick(c, 0));

        var failing = new RepeaterNode<Ctx>(Act("x", NodeStatus.Failure), 3);
        Assert.Equal(NodeStatus.Failure, failing.Tick(c, 0));

        Assert.Throws<ArgumentOutOfRangeException>(() => new RepeaterNode<Ctx>(Act("x", NodeStatus.Success), 0));
    }

    // ------------------------------------------------------------ sequences and selectors

    [Fact]
    public void Sequence_RunsInOrder_AndStopsAtTheFirstFailure()
    {
        var c = new Ctx();

        var ok = new Sequence<Ctx>(Act("a", NodeStatus.Success), Act("b", NodeStatus.Success), Act("c", NodeStatus.Success));
        Assert.Equal(NodeStatus.Success, ok.Tick(c, 0));
        Assert.Equal(new[] { "a", "b", "c" }, c.Log.ToArray());

        c.Log.Clear();
        var broken = new Sequence<Ctx>(Act("a", NodeStatus.Success), Act("b", NodeStatus.Failure), Act("c", NodeStatus.Success));
        Assert.Equal(NodeStatus.Failure, broken.Tick(c, 0));
        Assert.Equal(new[] { "a", "b" }, c.Log.ToArray());                // c never ran

        Assert.Equal(NodeStatus.Success, new Sequence<Ctx>().Tick(c, 0));  // nothing to do is a success
    }

    [Fact]
    public void Selector_TriesInOrder_AndStopsAtTheFirstSuccess()
    {
        var c = new Ctx();

        var pick = new Selector<Ctx>(Act("a", NodeStatus.Failure), Act("b", NodeStatus.Success), Act("c", NodeStatus.Success));
        Assert.Equal(NodeStatus.Success, pick.Tick(c, 0));
        Assert.Equal(new[] { "a", "b" }, c.Log.ToArray());

        c.Log.Clear();
        var none = new Selector<Ctx>(Act("a", NodeStatus.Failure), Act("b", NodeStatus.Failure));
        Assert.Equal(NodeStatus.Failure, none.Tick(c, 0));
        Assert.Equal(NodeStatus.Failure, new Selector<Ctx>().Tick(c, 0));
    }

    [Fact]
    public void Sequence_RemembersItsRunningChild_ByDefault()
    {
        var c = new Ctx();
        var seq = new Sequence<Ctx>(Act("first", NodeStatus.Success), RunForTicks("slow", 3), Act("last", NodeStatus.Success));

        Assert.Equal(NodeStatus.Running, seq.Tick(c, 0));
        Assert.Equal(NodeStatus.Running, seq.Tick(c, 0));
        Assert.Equal(NodeStatus.Success, seq.Tick(c, 0));

        // "first" ran once, "slow" three times, "last" once: it resumed at the slow child rather than starting over.
        Assert.Equal(new[] { "first", "slow", "slow", "slow", "last" }, c.Log.ToArray());

        c.Log.Clear();
        Assert.Equal(NodeStatus.Running, seq.Tick(c, 0));                  // and a finished sequence starts fresh
        Assert.Equal("first", c.Log[0]);
    }

    [Fact]
    public void ReactiveSequence_ChecksItsConditionsEveryTick()
    {
        var c = new Ctx { Flag = true };
        var seq = new Sequence<Ctx>(true, new ConditionNode<Ctx>(x => x.Flag), RunForTicks("work", 5));

        Assert.Equal(NodeStatus.Running, seq.Tick(c, 0));
        Assert.Equal(NodeStatus.Running, seq.Tick(c, 0));

        c.Flag = false;                                                    // the condition turns false mid-way
        Assert.Equal(NodeStatus.Failure, seq.Tick(c, 0));
        Assert.Equal(2, c.Log.Count);                                      // the work did not run this tick

        // The abandoned work was reset: when the condition returns it starts over, needing the full 5 ticks.
        c.Flag = true;
        c.Log.Clear();
        for (int i = 0; i < 4; i++) Assert.Equal(NodeStatus.Running, seq.Tick(c, 0));
        Assert.Equal(NodeStatus.Success, seq.Tick(c, 0));
    }

    [Fact]
    public void ReactiveSelector_LetsAHigherPriorityBranchInterrupt_AndResetsTheLoser()
    {
        var c = new Ctx();
        var patrol = new Sequence<Ctx>(RunForTicks("walk", 4), Act("arrive", NodeStatus.Success));
        var chase = new Sequence<Ctx>(true, new ConditionNode<Ctx>(x => x.Flag), Act("chase", NodeStatus.Running));
        var brain = new Selector<Ctx>(true, chase, patrol);

        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));                // patrolling
        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));
        Assert.Equal(new[] { "walk", "walk" }, c.Log.ToArray());

        c.Flag = true;                                                     // a target appears
        c.Log.Clear();
        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));
        Assert.Equal(new[] { "chase" }, c.Log.ToArray());                  // chasing took over at once

        c.Flag = false;                                                    // and is lost again
        c.Log.Clear();
        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));
        Assert.Equal(new[] { "walk" }, c.Log.ToArray());

        // Patrol restarted from the beginning: it needs 4 walking ticks in all (that was the first), not the 2
        // it had left before it was interrupted. So two more Running ticks, and it finishes on the fourth.
        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));
        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));
        Assert.Equal(NodeStatus.Success, brain.Tick(c, 0));              // walked, then "arrive" succeeded
    }

    [Fact]
    public void NonReactiveSelector_KeepsTheBranchItStarted()
    {
        var c = new Ctx();
        var low = RunForTicks("low", 3);
        var brain = new Selector<Ctx>(new ConditionNode<Ctx>(x => x.Flag), low);   // a plain selector

        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));
        c.Flag = true;                                                     // the first child would now succeed...
        Assert.Equal(NodeStatus.Running, brain.Tick(c, 0));                // ...but the running one is not interrupted
        Assert.Equal(NodeStatus.Success, brain.Tick(c, 0));
        Assert.Equal(new[] { "low", "low", "low" }, c.Log.ToArray());
    }

    [Fact]
    public void Tree_ResetThrowsAwayInProgressWork()
    {
        var c = new Ctx();
        var tree = new BehaviorTree<Ctx>(new Sequence<Ctx>(RunForTicks("a", 3)));

        Assert.Equal(NodeStatus.Running, tree.Tick(c, 0));
        Assert.Equal(NodeStatus.Running, tree.LastStatus);
        tree.Reset();
        Assert.Equal(NodeStatus.Failure, tree.LastStatus);

        // After the reset a new run needs the full three ticks.
        Assert.Equal(NodeStatus.Running, tree.Tick(c, 0));
        Assert.Equal(NodeStatus.Running, tree.Tick(c, 0));
        Assert.Equal(NodeStatus.Success, tree.Tick(c, 0));
        Assert.Throws<ArgumentNullException>(() => new BehaviorTree<Ctx>(null));
        Assert.Throws<ArgumentException>(() => new Sequence<Ctx>(Act("a", NodeStatus.Success), null));
    }

    // ------------------------------------------------------------ state machine

    private enum Mood { Idle, Walk, Run }

    [Fact]
    public void StateMachine_RunsEnterUpdateExit_InTheRightOrder()
    {
        var log = new List<string>();
        var machine = new StateMachine<Mood>()
            .AddState(Mood.Idle, from => log.Add("enter idle"), dt => log.Add("update idle"), to => log.Add("exit idle"))
            .AddState(Mood.Walk, from => log.Add($"enter walk from {from}"), dt => log.Add("update walk"), to => log.Add($"exit walk to {to}"));

        Assert.False(machine.HasStarted);
        machine.Update(1f);                                                // ignored before Start
        Assert.Equal(0, log.Count);
        Assert.Throws<InvalidOperationException>(() => machine.Change(Mood.Walk));

        machine.Start(Mood.Idle);
        machine.Update(0.5f);
        machine.Change(Mood.Walk);
        machine.Update(0.25f);

        Assert.Equal(new[] { "enter idle", "update idle", "exit idle", "enter walk from Idle", "update walk" }, log.ToArray());
        Assert.Equal(Mood.Walk, machine.Current);
        Assert.Equal(0.25f, machine.TimeInState);
    }

    [Fact]
    public void StateMachine_AllowsChangingStateFromInsideACallback()
    {
        var log = new List<string>();
        StateMachine<Mood> machine = null;
        machine = new StateMachine<Mood>()
            .AddState(Mood.Idle, null, dt => { log.Add("idle update"); if (machine.TimeInState > 1f) machine.Change(Mood.Walk); }, to => log.Add("exit idle"))
            .AddState(Mood.Walk, from => { log.Add("enter walk"); machine.Change(Mood.Run); }, null, to => log.Add("exit walk"))   // bounces on
            .AddState(Mood.Run, from => log.Add($"enter run from {from}"));

        var changes = new List<string>();
        machine.Changed += (a, b) => changes.Add($"{a}->{b}");

        machine.Start(Mood.Idle);
        machine.Update(0.6f);
        machine.Update(0.6f);                                               // pushes it over a second

        Assert.Equal(Mood.Run, machine.Current);
        Assert.Equal(new[] { "idle update", "idle update", "exit idle", "enter walk", "exit walk", "enter run from Walk" }, log.ToArray());
        Assert.Equal(new[] { "Idle->Walk", "Walk->Run" }, changes.ToArray());
    }

    [Fact]
    public void StateMachine_RefusesToLoopForeverAndBadInput()
    {
        StateMachine<Mood> machine = null;
        machine = new StateMachine<Mood>()
            .AddState(Mood.Idle, null, null, null)
            .AddState(Mood.Walk, from => machine.Change(Mood.Run))
            .AddState(Mood.Run, from => machine.Change(Mood.Walk));         // Walk <-> Run forever
        machine.Start(Mood.Idle);

        Assert.Throws<InvalidOperationException>(() => machine.Change(Mood.Walk));

        var plain = new StateMachine<Mood>().AddState(Mood.Idle);
        Assert.Throws<InvalidOperationException>(() => plain.AddState(Mood.Idle));       // duplicate
        Assert.Throws<ArgumentException>(() => plain.Start(Mood.Run));                    // unknown
        Assert.Throws<InvalidOperationException>(() => { _ = plain.Current; });            // not started
        plain.Start(Mood.Idle);
        Assert.Throws<InvalidOperationException>(() => plain.Start(Mood.Idle));
        Assert.True(plain.HasState(Mood.Idle));
        Assert.False(plain.HasState(Mood.Run));
    }
}
