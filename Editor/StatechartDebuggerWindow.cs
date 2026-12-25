using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

// ReSharper disable CheckNamespace

namespace GameLovers.StatechartMachine.Editor
{
	/// <summary>
	/// Live debugger for every running <see cref="Statechart"/>. Shows the selected chart as a live chart of nested
	/// boxes and as a state tree with its trace log; the toolbar toggles turn each view on or off.
	/// </summary>
	public class StatechartDebuggerWindow : EditorWindow
	{
		private const string StyleSheetPath = "Packages/com.gamelovers.statechart/Editor/StatechartDebugger.uss";
		private const long RefreshIntervalMs = 100;

		[SerializeField] private string _selectedChartName;
		[SerializeField] private bool _showLiveChart = true;
		[SerializeField] private bool _showTreeTrace = true;

		private readonly List<IStateNode> _activeStates = new List<IStateNode>();
		private readonly HashSet<uint> _activeStateIds = new HashSet<uint>();

		private StatechartRegistry.Entry _selected;
		private int _renderedVersion = -1;
		private ToolbarMenu _chartMenu;
		private Label _statusLabel;
		private VisualElement _body;
		private Label _emptyLabel;
		private LiveChartView _liveChartView;
		private TreeTraceView _treeTraceView;

		private IStatechart SelectedChart => _selected != null && _selected.TryGetChart(out var chart) ? chart : null;

		[MenuItem("Tools/GameLovers/Statechart Debugger", priority = 100)]
		private static void Open()
		{
			var window = GetWindow<StatechartDebuggerWindow>();

			window.titleContent = new GUIContent("Statechart Debugger");
			window.minSize = new Vector2(480, 320);
			window.Show();
		}

		private void CreateGUI()
		{
			var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StyleSheetPath);

			if (styleSheet != null)
			{
				rootVisualElement.styleSheets.Add(styleSheet);
			}

			rootVisualElement.AddToClassList("sc-root");
			rootVisualElement.Add(BuildToolbar());

			_emptyLabel = new Label("No live statecharts. Enter Play mode, or create a Statechart from code.");
			_emptyLabel.AddToClassList("sc-empty");
			rootVisualElement.Add(_emptyLabel);

			_body = new VisualElement();
			_body.style.display = DisplayStyle.None;
			_body.AddToClassList("sc-body");
			rootVisualElement.Add(_body);

			_liveChartView = new LiveChartView();
			_treeTraceView = new TreeTraceView();
			_body.Add(_liveChartView);
			_body.Add(_treeTraceView);

			_selected = null;
			StatechartRegistry.Changed += OnRegistryChanged;
			rootVisualElement.RegisterCallback<DetachFromPanelEvent>(_ => StatechartRegistry.Changed -= OnRegistryChanged);
			rootVisualElement.schedule.Execute(Refresh).Every(RefreshIntervalMs);

			ApplyViewVisibility();
			OnRegistryChanged(StatechartRegistry.GetEntries());
		}

		private Toolbar BuildToolbar()
		{
			var toolbar = new Toolbar();

			_chartMenu = new ToolbarMenu { text = "Select chart" };
			_chartMenu.AddToClassList("sc-chart-menu");
			_chartMenu.RegisterCallback<PointerDownEvent>(_ => PopulateChartMenu(), TrickleDown.TrickleDown);
			toolbar.Add(_chartMenu);

			_statusLabel = new Label();
			_statusLabel.AddToClassList("sc-status");
			toolbar.Add(_statusLabel);

			toolbar.Add(new ToolbarButton(() => SelectedChart?.Run()) { text = "Run", tooltip = "Run or resume the chart" });
			toolbar.Add(new ToolbarButton(() => SelectedChart?.Pause()) { text = "Pause" });
			toolbar.Add(new ToolbarButton(() => SelectedChart?.Reset()) { text = "Reset", tooltip = "Reset to the initial state" });
			toolbar.Add(new ToolbarSpacer { flex = true });

			toolbar.Add(CreateViewToggle("Live chart", _showLiveChart, value => _showLiveChart = value));
			toolbar.Add(CreateViewToggle("Tree + trace", _showTreeTrace, value => _showTreeTrace = value));

			var copyMenu = new ToolbarMenu { text = "Copy" };
			copyMenu.menu.AppendAction("Mermaid diagram", _ => Copy(StatechartExport.ToMermaid),
				_ => SelectedChart != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
			copyMenu.menu.AppendAction("Active state paths", _ => Copy(StatechartExport.ToActivePaths),
				_ => SelectedChart != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
			copyMenu.menu.AppendAction("Trace history", _ => CopyTrace(),
				_ => SelectedChart != null ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
			toolbar.Add(copyMenu);

			return toolbar;
		}

		private ToolbarToggle CreateViewToggle(string label, bool initial, Action<bool> setter)
		{
			var toggle = new ToolbarToggle { text = label, value = initial };

			toggle.RegisterValueChangedCallback(evt =>
			{
				setter(evt.newValue);
				ApplyViewVisibility();
			});

			return toggle;
		}

		private void ApplyViewVisibility()
		{
			_liveChartView.style.display = _showLiveChart ? DisplayStyle.Flex : DisplayStyle.None;
			_treeTraceView.style.display = _showTreeTrace ? DisplayStyle.Flex : DisplayStyle.None;
		}

		private void PopulateChartMenu()
		{
			var menu = _chartMenu.menu;

			menu.ClearItems();

			var entries = StatechartRegistry.GetEntries();
			foreach (var entry in entries)
			{
				var captured = entry;

				menu.AppendAction(entry.Name, _ => SelectChart(captured),
					_ => captured == _selected ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
			}

			if (entries.Count == 0)
			{
				menu.AppendAction("No live statecharts", null, DropdownMenuAction.Status.Disabled);
			}
		}

		private void OnRegistryChanged(IReadOnlyList<StatechartRegistry.Entry> entries)
		{
			if (SelectedChart != null && Contains(entries, _selected))
			{
				return;
			}

			StatechartRegistry.Entry selection = null;
			IStatechart chart = null;
			foreach (var entry in entries)
			{
				if (!entry.TryGetChart(out var candidate))
				{
					continue;
				}

				selection = entry;
				chart = candidate;
				// Prefer the last selected name so the window survives domain reloads and play mode restarts.
				if (entry.Name == _selectedChartName)
				{
					break;
				}
			}

			if (selection != _selected)
			{
				SetSelection(selection, chart);
			}
		}

		private void SelectChart(StatechartRegistry.Entry entry)
		{
			if (entry.TryGetChart(out var chart) && Contains(StatechartRegistry.GetEntries(), entry))
			{
				SetSelection(entry, chart);
			}
		}

		private void SetSelection(StatechartRegistry.Entry entry, IStatechart chart)
		{
			_selected = entry;
			_selectedChartName = entry?.Name ?? _selectedChartName;
			_renderedVersion = -1;

			_chartMenu.text = entry?.Name ?? "Select chart";
			_emptyLabel.style.display = chart == null ? DisplayStyle.Flex : DisplayStyle.None;
			_body.style.display = chart == null ? DisplayStyle.None : DisplayStyle.Flex;

			_liveChartView.SetChart(chart);
			_treeTraceView.SetChart(chart);

			if (chart == null)
			{
				_statusLabel.text = string.Empty;
				_statusLabel.EnableInClassList("sc-status-running", false);
				return;
			}

			RefreshChart(chart, entry.History);
		}

		private void Refresh()
		{
			var entry = _selected;
			if (entry != null && entry.TryGetChart(out var chart))
			{
				RefreshChart(chart, entry.History);
				return;
			}

			OnRegistryChanged(StatechartRegistry.GetEntries());
		}

		private void RefreshChart(IStatechart chart, IReadOnlyCollection<StatechartTraceRecord> history)
		{
			var isRunning = chart.IsRunning;
			_statusLabel.text = isRunning ? "Running" : "Paused";
			_statusLabel.EnableInClassList("sc-status-running", isRunning);

			if (_renderedVersion == StatechartRegistry.Version)
			{
				return;
			}

			_renderedVersion = StatechartRegistry.Version;
			try
			{
				chart.GetActiveStates(_activeStates);
				foreach (var state in _activeStates)
				{
					_activeStateIds.Add(state.Id);
				}

				_liveChartView.UpdateActive(_activeStateIds, history);
				_treeTraceView.UpdateActive(_activeStateIds, history);
			}
			finally
			{
				_activeStates.Clear();
				_activeStateIds.Clear();
			}
		}

		private void Copy(Func<IStatechart, string> export)
		{
			var chart = SelectedChart;
			if (chart != null)
			{
				EditorGUIUtility.systemCopyBuffer = export(chart);
			}
		}

		private void CopyTrace()
		{
			var entry = _selected;
			if (entry == null || !entry.TryGetChart(out _))
			{
				return;
			}

			var lines = new List<string>();

			foreach (var record in entry.History)
			{
				lines.Add($"#{record.Frame} {record.Message}");
			}

			EditorGUIUtility.systemCopyBuffer = string.Join("\n", lines);
		}

		private static bool Contains(IReadOnlyList<StatechartRegistry.Entry> entries, StatechartRegistry.Entry entry)
		{
			for (var i = 0; i < entries.Count; i++)
			{
				if (entries[i] == entry)
				{
					return true;
				}
			}

			return false;
		}
	}
}
