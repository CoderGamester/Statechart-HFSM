using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GameLovers.StatechartMachine;
using GameLovers.StatechartMachine.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

// ReSharper disable CheckNamespace

namespace GameLoversEditor.StatechartMachine.Tests
{
	[TestFixture]
	public class StatechartObservabilityTest
	{
		private readonly IStatechartEvent _go = new StatechartEvent("Go");

		[Test]
		// ADMIT: SplitState.Split must create each nested region owned by its state, so Owner and Path describe the
		// nesting, and record its completion transition with the Completion kind.
		// RCR: SplitState.cs Split — `new StateFactory(this,` → `new StateFactory(null,` → RED (Path is "Inner"). 2026-11-16
		// RCR: SplitState.cs Split — `TransitionKind.Completion` → `TransitionKind.Automatic` → RED (kind mismatch). 2026-11-16
		public void RootRegion_NestedSetup_DescribesEachStateOnce()
		{
			var statechart = new Statechart("Topology", SetupNest);
			var root = statechart.RootRegion;
			var nest = root.States.Single(state => state.Name == "Nest");
			var inner = nest.Regions[0];

			Assert.AreEqual(new[] { "Initial", "Nest", "Final" }, root.States.Select(state => state.Name));
			Assert.AreEqual(StateKind.Nest, nest.Kind);
			Assert.AreEqual(new[] { "Inner Initial", "Inner", "Inner Final" }, inner.States.Select(state => state.Name));
			Assert.AreEqual("Nest/Inner", inner.States[1].Path);
			Assert.AreEqual(nest, inner.Owner);
			Assert.AreEqual(1, inner.Depth);
			Assert.AreEqual(TransitionKind.Event, inner.States[1].Transitions.Single().Kind);
			Assert.AreEqual("Go", inner.States[1].Transitions.Single().Event.Name);
			Assert.AreEqual(TransitionKind.Completion, nest.Transitions.Single().Kind);
		}

		[Test]
		// ADMIT: Statechart.GetActiveStates must walk into every region of an active split, parents first, and
		// IsActive must reject a state that is not active.
		// RCR: Statechart.cs AddActive — loop bound `split.InnerStates.Count` → `0` → RED (only "Split" active). 2026-11-16
		// RCR: Statechart.cs IsActiveWithin — final `return false;` → `return true;` → RED (Initial reported active). 2026-11-16
		public void GetActiveStates_InsideSplit_ReturnsEveryRegionState()
		{
			var statechart = new Statechart("Split", factory =>
			{
				var initial = factory.Initial("Initial");
				var split = factory.Split("Split");

				initial.Transition().Target(split);
				split.Split(left => SetupRegion(left, "Left"), right => SetupRegion(right, "Right"));
			});
			var active = new List<IStateNode>();

			statechart.Run();
			statechart.GetActiveStates(active);

			Assert.AreEqual(new[] { "Split", "Split/Left", "Split/Right" }, active.Select(state => state.Path));
			Assert.IsTrue(statechart.IsActive(active[2]));
			Assert.IsFalse(statechart.IsActive(statechart.RootRegion.States[0]));
		}

		[Test]
		// ADMIT: StateInternal.Trigger must publish exit, transition and enter steps in execution order after the
		// chart-level event step.
		// RCR: StateInternal.cs ExitSafely — remove the StateExited Trace call → RED (second step is the Transition). 2026-11-15
		public void Traced_EventTransition_PublishesOrderedSteps()
		{
			var statechart = new Statechart("Trace", factory =>
			{
				var initial = factory.Initial("Initial");
				var a = factory.State("A");
				var b = factory.State("B");

				initial.Transition().Target(a);
				a.Event(_go).Target(b);
			});
			var steps = new List<string>();

			statechart.Run();
			statechart.Traced += trace => steps.Add($"{trace.Kind} {trace.State?.Name}->{trace.Target?.Name}");
			statechart.Trigger(_go);

			Assert.AreEqual(new[]
			{
				"EventTriggered A->",
				"StateExited A->",
				"Transition A->B",
				"StateEntered B->"
			}, steps);
		}

		[Test]
		// ADMIT: Statechart.Emit must write each trace step to the console while LogsEnabled is on.
		// RCR: Statechart.cs Emit — remove `Debug.Log(trace.ToString());` → RED (event line missing). Also RED under the ExitSafely trace removal. 2026-11-15
		public void LogsEnabled_EventTransition_LogsTraceLines()
		{
			var statechart = new Statechart("Logs", factory =>
			{
				var initial = factory.Initial("Initial");
				var a = factory.State("A");
				var b = factory.State("B");

				initial.Transition().Target(a);
				a.Event(_go).Target(b);
			});

			statechart.Run();
			statechart.LogsEnabled = true;
			LogAssert.Expect(LogType.Log, "[Statechart 'Logs'] event 'Go'");
			LogAssert.Expect(LogType.Log, "[Statechart 'Logs'] exit A");
			LogAssert.Expect(LogType.Log, "[Statechart 'Logs'] A -> B on 'Go'");
			LogAssert.Expect(LogType.Log, "[Statechart 'Logs'] enter B");
			statechart.Trigger(_go);
		}

		[Test]
		// ADMIT: StatechartExport.ToMermaid must draw nested regions as a composite state and mark active states.
		// RCR: StatechartExport.cs ToMermaid — drop the `class ... active` line → RED (class line missing). 2026-11-16
		public void ToMermaid_NestedChart_DrawsCompositeAndActiveClass()
		{
			var statechart = new Statechart("Mermaid", SetupNest);

			statechart.Run();

			var inner = statechart.RootRegion.States[1].Regions[0].States[1];
			var mermaid = StatechartExport.ToMermaid(statechart);

			StringAssert.StartsWith("stateDiagram-v2", mermaid);
			StringAssert.Contains($"state \"Nest\" as s{statechart.RootRegion.States[1].Id} {{", mermaid);
			StringAssert.Contains($"s{inner.Id} --> [*] : Go", mermaid);
			StringAssert.Contains($"class s{statechart.RootRegion.States[1].Id},s{inner.Id} active", mermaid);
		}

		[Test]
		// ADMIT: StatechartRegistry must list a new chart through Statechart.Created and drop it on its Disposed trace.
		// RCR: Statechart.cs Statechart(string, Action) — remove `Created?.Invoke(this);` → RED (chart not listed). 2026-11-16
		// RCR: StatechartRegistry.cs Entry.Record — disable the Disposed branch → RED (chart still listed). 2026-11-16
		public void Dispose_RegisteredChart_LeavesRegistry()
		{
			var statechart = new Statechart("Registry", SetupNest);

			Assert.IsTrue(StatechartRegistry.GetEntries().Any(entry => entry.TryGetChart(out var c) && c == statechart));

			statechart.Dispose();

			Assert.IsFalse(StatechartRegistry.GetEntries().Any(entry => entry.TryGetChart(out var c) && c == statechart));
		}

		[UnityTest]
		// ADMIT: The debugger can display a selected chart without preventing collection after its owner drops it.
		// RCR: StatechartDebuggerWindow.cs SelectChart — restore the strong selected chart and view node references
		// from the baseline → RED (observed chart survived collection while the unobserved chart did not). 2026-12-25
		public IEnumerator Debugger_SelectedChartWithoutOwner_LetsRegistryDropCollectedChart()
		{
			const string activeName = "Observed active state";
			var chartName = $"Debugger lifetime {Guid.NewGuid():N}";
			StatechartRegistry.GetEntries();
			var control = CreateRunningChart(chartName + " unobserved", activeName);
			var owners = new List<Statechart>(1);
			var observed = CreateRunningChart(chartName, activeName, owners);
			var window = ScriptableObject.CreateInstance<StatechartDebuggerWindow>();
			try
			{
				window.Show();
				var root = window.rootVisualElement;
				var deadline = EditorApplication.timeSinceStartup + 5d;
				while (root.Q<Label>(className: "sc-active") == null && EditorApplication.timeSinceStartup < deadline)
				{
					yield return null;
				}

				Assert.AreEqual(chartName, root.Q<ToolbarMenu>(className: "sc-chart-menu")?.text);
				Assert.AreEqual($"● {activeName}", root.Q<Label>(className: "sc-active")?.text);
				Assert.AreEqual(activeName, root.Q<VisualElement>(className: "sc-active")?.Q<Label>("name")?.text);

				owners.Clear();
				for (int collection = 0; collection < 3; collection++)
				{
					yield return null;
					GC.Collect();
					GC.WaitForPendingFinalizers();
				}

				Assert.IsFalse(control.IsAlive, "The unobserved chart must be collectable in the same fixture.");
				Assert.IsFalse(observed.IsAlive, "An open debugger must not retain its last selected chart.");
				Assert.IsFalse(StatechartRegistry.GetEntries().Any(entry => entry.Name == chartName));
				StringAssert.DoesNotContain(chartName, root.Q<ToolbarMenu>(className: "sc-chart-menu").text);
			}
			finally
			{
				window.Close();
				if (observed.Target is Statechart survivingChart)
				{
					survivingChart.Dispose();
				}

				if (control.Target is Statechart survivingControl)
				{
					survivingControl.Dispose();
				}
			}
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static WeakReference CreateRunningChart(string chartName, string stateName, List<Statechart> owners = null)
		{
			var chart = new Statechart(chartName, factory => SetupRegion(factory, stateName));
			chart.Run();
			owners?.Add(chart);
			return new WeakReference(chart);
		}

		private void SetupNest(IStateFactory factory)
		{
			var initial = factory.Initial("Initial");
			var nest = factory.Nest("Nest");
			var final = factory.Final("Final");

			initial.Transition().Target(nest);
			nest.Nest(inner =>
			{
				var innerInitial = inner.Initial("Inner Initial");
				var state = inner.State("Inner");
				var innerFinal = inner.Final("Inner Final");

				innerInitial.Transition().Target(state);
				state.Event(_go).Target(innerFinal);
			}).Target(final);
		}

		private static void SetupRegion(IStateFactory factory, string name)
		{
			var initial = factory.Initial($"{name} Initial");
			var state = factory.State(name);

			initial.Transition().Target(state);
		}
	}
}
