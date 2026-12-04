using System;
using System.Collections.Generic;

namespace ZeEngine.AI.Behavior;

/// <summary>
/// A simple finite state machine: a set of named states, one of which is current. Each state can run code
/// when it is entered, every update, and when it is left.
///
/// Calling <see cref="Change"/> from inside one of those callbacks is fine; the change is queued and
/// happens as soon as the callback returns. Two states that keep changing into each other without end
/// are a bug, so after 32 changes in a row it throws instead of hanging the game.
/// </summary>
public sealed class StateMachine<TState> where TState : notnull
{
    private const int MaxChainedChanges = 32;

    private sealed class State
    {
        public Action<TState> OnEnter;       // gets the state we came from (or default for the first)
        public Action<float> OnUpdate;
        public Action<TState> OnExit;        // gets the state we are going to
    }

    private readonly Dictionary<TState, State> _states = new();
    private TState _pending;
    private bool _hasPending;
    private bool _changing;

    public bool HasStarted { get; private set; }

    /// <summary>The current state. Throws if the machine has not been started.</summary>
    public TState Current => HasStarted ? _current : throw new InvalidOperationException("The state machine has not been started.");
    private TState _current;

    /// <summary>Seconds spent in the current state (reset on every change).</summary>
    public float TimeInState { get; private set; }

    /// <summary>Raised after every change, with the old and new state.</summary>
    public event Action<TState, TState> Changed;

    public StateMachine<TState> AddState(TState key, Action<TState> onEnter = null, Action<float> onUpdate = null, Action<TState> onExit = null)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (_states.ContainsKey(key)) throw new InvalidOperationException($"State {key} was already added.");

        _states[key] = new State { OnEnter = onEnter, OnUpdate = onUpdate, OnExit = onExit };
        return this;
    }

    public bool HasState(TState key) => _states.ContainsKey(key);

    /// <summary>Enters the first state. The machine does nothing until this is called.</summary>
    public void Start(TState initial)
    {
        if (HasStarted) throw new InvalidOperationException("The state machine has already started.");
        RequireState(initial);

        HasStarted = true;
        _current = initial;
        TimeInState = 0f;

        _changing = true;
        try
        {
            _states[initial].OnEnter?.Invoke(default);
            DrainPending();
        }
        finally
        {
            _changing = false;
        }
    }

    /// <summary>Moves to another state: runs the old state's exit, then the new state's enter.</summary>
    public void Change(TState next)
    {
        if (!HasStarted) throw new InvalidOperationException("Start the state machine before changing state.");
        RequireState(next);

        _pending = next;
        _hasPending = true;

        if (_changing) return;   // called from inside a callback: it will be picked up when that callback returns

        _changing = true;
        try
        {
            DrainPending();
        }
        finally
        {
            _changing = false;
        }
    }

    /// <summary>Runs the current state's update code and advances <see cref="TimeInState"/>.</summary>
    public void Update(float deltaSeconds)
    {
        if (!HasStarted) return;

        TimeInState += deltaSeconds;

        bool outer = !_changing;
        _changing = true;
        try
        {
            _states[_current].OnUpdate?.Invoke(deltaSeconds);
            DrainPending();
        }
        finally
        {
            if (outer) _changing = false;
        }
    }

    private void DrainPending()
    {
        int changes = 0;

        while (_hasPending)
        {
            if (++changes > MaxChainedChanges)
            {
                _hasPending = false;
                throw new InvalidOperationException($"The state machine changed state {MaxChainedChanges} times in a row; two states are probably switching to each other forever.");
            }

            TState next = _pending;
            _hasPending = false;

            TState previous = _current;
            _states[previous].OnExit?.Invoke(next);

            _current = next;
            TimeInState = 0f;
            _states[next].OnEnter?.Invoke(previous);

            Changed?.Invoke(previous, next);
        }
    }

    private void RequireState(TState key)
    {
        if (!_states.ContainsKey(key)) throw new ArgumentException($"There is no state called {key}.", nameof(key));
    }
}
