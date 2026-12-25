using Cysharp.Threading.Tasks;
using System;
using System.Threading;
using System.Threading.Tasks;

// ReSharper disable CheckNamespace

namespace GameLovers.StatechartMachine
{
	/// <summary>A state in a statechart.</summary>
	public interface IState
	{
		/// <summary>Enables diagnostic logs for this state.</summary>
		bool LogsEnabled { get; set; }
	}

	/// <summary>A state that can declare an outgoing transition.</summary>
	public interface IStateTransition : IState
	{
		/// <summary>Creates the outgoing transition to configure for this state.</summary>
		ITransition Transition();
	}

	/// <summary>A state that supports entry callbacks.</summary>
	public interface IStateEnter : IState
	{
		/// <summary>Registers a callback for each entry into this state.</summary>
		void OnEnter(Action action);
	}

	/// <summary>A state that supports exit callbacks.</summary>
	public interface IStateExit : IState
	{
		/// <summary>Registers a callback for each exit from this state.</summary>
		void OnExit(Action action);
	}

	/// <summary>A state that can react to statechart events.</summary>
	public interface IStateEvent : IState
	{
		/// <summary>Creates the transition to process when this state receives <paramref name="statechartEvent"/>.</summary>
		ITransition Event(IStatechartEvent statechartEvent);
	}

	/// <summary>The single starting state of a region, entered when the region starts.</summary>
	public interface IInitialState : IStateExit, IStateTransition
	{
	}

	/// <summary>The single state that marks its enclosing region as complete.</summary>
	public interface IFinalState : IStateEnter
	{
	}

	/// <summary>A state that automatically continues to its configured target.</summary>
	public interface ITransitionState : IStateEnter, IStateExit, IStateTransition
	{
	}

	/// <summary>A state that waits for an event to trigger a transition.</summary>
	public interface ISimpleState : IStateEnter, IStateExit, IStateEvent
	{
	}

	/// <summary>A state that runs one nested region.</summary>
	public interface INestState : IStateEnter, IStateExit, IStateEvent
	{
		/// <inheritdoc cref="Nest(NestedStateData)"/>
		/// <remarks>Enables both exit and final callbacks for the nested region.</remarks>
		ITransition Nest(Action<IStateFactory> data);
		
		/// <summary>Configures a nested region and returns its completion transition.</summary>
		/// <remarks>The flags in <paramref name="data"/> control exit and final callbacks.</remarks>
		ITransition Nest(NestedStateData data);
	}

	/// <summary>A state that can advance when its activities complete or when it receives a configured event.</summary>
	/// <remarks>An enclosing region can force outstanding activities to complete when leaving the wait.</remarks>
	public interface IWaitState : IStateEnter, IStateExit, IStateEvent
	{
		/// <summary>Configures the wait action and returns the transition taken when the activity and its children complete.</summary>
		ITransition WaitingFor(Action<IWaitActivity> waitAction);
	}

	/// <summary>A state that waits for asynchronous work before advancing.</summary>
	/// <remarks>An enclosing region delays its exit and queues the triggering event while the work is incomplete.</remarks>
	public interface ITaskWaitState : IStateEnter, IStateExit
	{
		/// <summary>
		/// Configures asynchronous work for this state. The chart logs task failures and resumes on the main thread.
		/// Handle errors inside the task when a failure needs a different path.
		/// </summary>
		/// <param name="taskAwaitAction">The async work to await each time the state is entered.</param>
		/// <returns>The transition taken when the task completes.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="taskAwaitAction"/> is null.</exception>
		ITransition WaitingFor(Func<Task> taskAwaitAction);

		/// <inheritdoc cref="WaitingFor(Func{Task})"/>
		ITransition WaitingFor(Func<UniTask> taskAwaitAction);

		/// <summary>
		/// Same as <see cref="WaitingFor(Func{Task})"/>, but passes a token that is cancelled when the statechart is
		/// reset or disposed, so long-running work can stop with the chart.
		/// </summary>
		/// <param name="taskAwaitAction">The async work to await each time the state is entered.</param>
		/// <returns>The transition taken when the task completes.</returns>
		/// <exception cref="ArgumentNullException">Thrown when <paramref name="taskAwaitAction"/> is null.</exception>
		ITransition WaitingFor(Func<CancellationToken, Task> taskAwaitAction);

		/// <inheritdoc cref="WaitingFor(Func{CancellationToken, Task})"/>
		ITransition WaitingFor(Func<CancellationToken, UniTask> taskAwaitAction);
	}

	/// <summary>A state that selects a transition by evaluating its configured conditions.</summary>
	public interface IChoiceState : IStateEnter, IStateExit
	{
		/// <summary>Creates a transition whose condition and target can be configured.</summary>
		ITransitionCondition Transition();
	}

	/// <summary>A state that runs two or more nested regions concurrently.</summary>
	public interface ISplitState : IStateEnter, IStateExit, IStateEvent
	{
		/// <inheritdoc cref="Split(NestedStateData[])"/>
		/// <remarks>Enables both exit and final callbacks for each region.</remarks>
		ITransition Split(params Action<IStateFactory>[] data);
		
		/// <summary>Configures the nested regions and returns the transition taken when all regions reach their final state.</summary>
		/// <remarks>The flags in <paramref name="data"/> control exit and final callbacks for each region.</remarks>
		ITransition Split(params NestedStateData[] data);
	}

	/// <summary>
	/// Ends a nested region and takes a transition into its parent region, bypassing the enclosing state's transition.
	/// </summary>
	public interface ILeaveState : IStateEnter, IStateTransition
	{
	}
	
	/// <summary>Configures a region of an <see cref="ISplitState"/> or <see cref="INestState"/>.</summary>
	public struct NestedStateData
	{
		/// <summary>Defines the states and transitions in the region.</summary>
		public Action<IStateFactory> Setup;
		/// <summary>Runs the active state's exit callbacks when the enclosing state exits.</summary>
		public bool ExecuteExit;
		/// <summary>
		/// Runs the configured final state's entry callbacks on exit if the active state is neither final nor leave.
		/// </summary>
		public bool ExecuteFinal;

		public NestedStateData(Action<IStateFactory> setup, bool executeExit, bool executeFinal)
		{
			Setup = setup;
			ExecuteExit = executeExit;
			ExecuteFinal = executeFinal;
		}

		/// <summary>Configures the region with exit and final callbacks enabled.</summary>
		public NestedStateData(Action<IStateFactory> setup)
		{
			Setup = setup;
			ExecuteExit = true;
			ExecuteFinal = true;
		}

		/// <summary>
		/// Wraps a setup delegate as nested-state data with both exit and final execution enabled,
		/// so a nested state can be declared from a bare lambda.
		/// </summary>
		public static implicit operator NestedStateData(Action<IStateFactory> setup)
		{
			return new NestedStateData(setup);
		}
	}
}