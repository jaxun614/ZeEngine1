using System;
using System.Collections.Generic;

namespace ZeEngine.AI.Behavior;

/// <summary>What a behavior node reports after a tick.</summary>
public enum NodeStatus
{
    /// <summary>The node could not do its job (or its condition was false).</summary>
    Failure,

    /// <summary>The node finished its job.</summary>
    Success,

    /// <summary>The node needs more time; tick it again next frame.</summary>
    Running,
}

/// <summary>
/// One piece of a behavior tree. The tree is "ticked" once per update, from the root down, and every
/// node answers Success, Failure or Running. Leaves do things (<see cref="ActionNode{T}"/>) or ask
/// questions (<see cref="ConditionNode{T}"/>); the nodes above them (<see cref="Sequence{T}"/>,
/// <see cref="Selector{T}"/>...) decide which child to run.
///
/// <typeparamref name="TContext"/> is whatever your nodes need to look at: usually one object per
/// character holding its position, target, timers and so on.
///
/// The rule every node follows: once it returns Success or Failure it has finished and starts fresh
/// next time. <see cref="Reset"/> forces that early, which parents do when a higher-priority branch
/// takes over from a branch that was still Running.
/// </summary>
public abstract class BehaviorNode<TContext>
{
    public abstract NodeStatus Tick(TContext context, float deltaSeconds);

    /// <summary>Forget any in-progress work (a running child, a timer) and start fresh.</summary>
    public virtual void Reset() { }
}

/// <summary>
/// A leaf that does something. The function returns the status. If the action keeps progress of its own
/// between ticks (a counter, a half-finished walk), pass <c>onReset</c> to clear it: it runs when a
/// higher-priority branch interrupts this action, and when the tree is reset.
/// </summary>
public sealed class ActionNode<TContext> : BehaviorNode<TContext>
{
    private readonly Func<TContext, float, NodeStatus> _action;
    private readonly Action _onReset;

    public ActionNode(Func<TContext, float, NodeStatus> action, Action onReset = null)
    {
        _action = action ?? throw new ArgumentNullException(nameof(action));
        _onReset = onReset;
    }

    public override NodeStatus Tick(TContext context, float deltaSeconds) => _action(context, deltaSeconds);

    public override void Reset() => _onReset?.Invoke();
}

/// <summary>A leaf that asks a question: Success if the test is true, Failure if not. It is never Running.</summary>
public sealed class ConditionNode<TContext> : BehaviorNode<TContext>
{
    private readonly Func<TContext, bool> _test;

    public ConditionNode(Func<TContext, bool> test)
    {
        _test = test ?? throw new ArgumentNullException(nameof(test));
    }

    public override NodeStatus Tick(TContext context, float deltaSeconds) => _test(context) ? NodeStatus.Success : NodeStatus.Failure;
}

/// <summary>Does nothing for a while (Running), then Success.</summary>
public sealed class WaitNode<TContext> : BehaviorNode<TContext>
{
    private readonly float _seconds;
    private float _elapsed;

    public WaitNode(float seconds)
    {
        if (!(seconds >= 0f) || !float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        _seconds = seconds;
    }

    public override NodeStatus Tick(TContext context, float deltaSeconds)
    {
        _elapsed += deltaSeconds;
        if (_elapsed < _seconds) return NodeStatus.Running;

        _elapsed = 0f;
        return NodeStatus.Success;
    }

    public override void Reset() => _elapsed = 0f;
}

/// <summary>Swaps its child's Success and Failure. Running passes through.</summary>
public sealed class InverterNode<TContext> : BehaviorNode<TContext>
{
    private readonly BehaviorNode<TContext> _child;

    public InverterNode(BehaviorNode<TContext> child)
    {
        _child = child ?? throw new ArgumentNullException(nameof(child));
    }

    public override NodeStatus Tick(TContext context, float deltaSeconds)
    {
        NodeStatus status = _child.Tick(context, deltaSeconds);
        return status switch
        {
            NodeStatus.Success => NodeStatus.Failure,
            NodeStatus.Failure => NodeStatus.Success,
            _ => NodeStatus.Running,
        };
    }

    public override void Reset() => _child.Reset();
}

/// <summary>Reports Success even when its child fails: "try this, but carry on either way".</summary>
public sealed class SucceederNode<TContext> : BehaviorNode<TContext>
{
    private readonly BehaviorNode<TContext> _child;

    public SucceederNode(BehaviorNode<TContext> child)
    {
        _child = child ?? throw new ArgumentNullException(nameof(child));
    }

    public override NodeStatus Tick(TContext context, float deltaSeconds)
        => _child.Tick(context, deltaSeconds) == NodeStatus.Running ? NodeStatus.Running : NodeStatus.Success;

    public override void Reset() => _child.Reset();
}

/// <summary>
/// Runs its child over and over. Give a count to stop after that many successes (then Success); leave it
/// out to repeat forever (always Running). If the child fails, so does the repeater. It ticks its child
/// at most once per update, so a child that finishes instantly cannot lock up the game.
/// </summary>
public sealed class RepeaterNode<TContext> : BehaviorNode<TContext>
{
    private readonly BehaviorNode<TContext> _child;
    private readonly int? _times;
    private int _done;

    public RepeaterNode(BehaviorNode<TContext> child, int? times = null)
    {
        if (times.HasValue && times.Value < 1) throw new ArgumentOutOfRangeException(nameof(times), "Repeat at least once, or leave it out to repeat forever.");
        _child = child ?? throw new ArgumentNullException(nameof(child));
        _times = times;
    }

    public override NodeStatus Tick(TContext context, float deltaSeconds)
    {
        NodeStatus status = _child.Tick(context, deltaSeconds);

        if (status == NodeStatus.Failure)
        {
            _done = 0;
            return NodeStatus.Failure;
        }

        if (status == NodeStatus.Success && _times.HasValue && ++_done >= _times.Value)
        {
            _done = 0;
            return NodeStatus.Success;
        }

        return NodeStatus.Running;
    }

    public override void Reset()
    {
        _done = 0;
        _child.Reset();
    }
}

/// <summary>Shared plumbing for nodes that hold a list of children.</summary>
public abstract class CompositeNode<TContext> : BehaviorNode<TContext>
{
    protected readonly BehaviorNode<TContext>[] Children;

    /// <summary>The child that returned Running last time, or -1.</summary>
    protected int RunningChild = -1;

    protected CompositeNode(BehaviorNode<TContext>[] children)
    {
        if (children == null) throw new ArgumentNullException(nameof(children));
        foreach (BehaviorNode<TContext> child in children)
            if (child == null) throw new ArgumentException("A child node cannot be null.", nameof(children));

        Children = (BehaviorNode<TContext>[])children.Clone();
    }

    public override void Reset()
    {
        RunningChild = -1;
        foreach (BehaviorNode<TContext> child in Children) child.Reset();
    }

    /// <summary>Called when a tick ends: abandons the old running child if something else took over.</summary>
    protected void Settle(int newRunning)
    {
        if (RunningChild != -1 && RunningChild != newRunning) Children[RunningChild].Reset();
        RunningChild = newRunning;
    }
}

/// <summary>
/// Runs its children in order and needs all of them to succeed ("do this, then this, then this"). It fails
/// as soon as one fails. With <c>reactive</c> off (the default) it remembers a Running child and carries
/// on from there next tick. With <c>reactive</c> on it starts from the first child every tick, so earlier
/// conditions are re-checked and can interrupt later work.
/// </summary>
public sealed class Sequence<TContext> : CompositeNode<TContext>
{
    private readonly bool _reactive;

    public Sequence(params BehaviorNode<TContext>[] children) : base(children) { }

    public Sequence(bool reactive, params BehaviorNode<TContext>[] children) : base(children) => _reactive = reactive;

    public override NodeStatus Tick(TContext context, float deltaSeconds)
    {
        int start = _reactive || RunningChild < 0 ? 0 : RunningChild;

        for (int i = start; i < Children.Length; i++)
        {
            NodeStatus status = Children[i].Tick(context, deltaSeconds);

            if (status == NodeStatus.Running)
            {
                Settle(i);
                return NodeStatus.Running;
            }

            if (status == NodeStatus.Failure)
            {
                Settle(-1);
                return NodeStatus.Failure;
            }
        }

        Settle(-1);
        return NodeStatus.Success;
    }
}

/// <summary>
/// Tries its children in order and stops at the first that succeeds or is Running ("try this, otherwise
/// this, otherwise this"). It fails only if every child fails. With <c>reactive</c> on it starts from the
/// first child every tick, so a higher-priority child can take over from a lower one that was Running.
/// </summary>
public sealed class Selector<TContext> : CompositeNode<TContext>
{
    private readonly bool _reactive;

    public Selector(params BehaviorNode<TContext>[] children) : base(children) { }

    public Selector(bool reactive, params BehaviorNode<TContext>[] children) : base(children) => _reactive = reactive;

    public override NodeStatus Tick(TContext context, float deltaSeconds)
    {
        int start = _reactive || RunningChild < 0 ? 0 : RunningChild;

        for (int i = start; i < Children.Length; i++)
        {
            NodeStatus status = Children[i].Tick(context, deltaSeconds);

            if (status == NodeStatus.Running)
            {
                Settle(i);
                return NodeStatus.Running;
            }

            if (status == NodeStatus.Success)
            {
                Settle(-1);
                return NodeStatus.Success;
            }
        }

        Settle(-1);
        return NodeStatus.Failure;
    }
}

/// <summary>A tree plus the context it runs on. Tick it once per update.</summary>
public sealed class BehaviorTree<TContext>
{
    private readonly BehaviorNode<TContext> _root;

    public BehaviorTree(BehaviorNode<TContext> root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
    }

    /// <summary>What the root reported last tick.</summary>
    public NodeStatus LastStatus { get; private set; } = NodeStatus.Failure;

    public NodeStatus Tick(TContext context, float deltaSeconds)
    {
        LastStatus = _root.Tick(context, deltaSeconds);
        return LastStatus;
    }

    /// <summary>Throw away all in-progress work, e.g. when a character respawns.</summary>
    public void Reset()
    {
        _root.Reset();
        LastStatus = NodeStatus.Failure;
    }
}
