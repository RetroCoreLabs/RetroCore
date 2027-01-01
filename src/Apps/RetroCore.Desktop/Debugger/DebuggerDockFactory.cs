using System;
using System.Collections.Generic;

using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;

using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.Debugger.ViewModels;

namespace RetroCore.Desktop.Debugger
{
    /// <summary>
    /// Builds the debugger window's dock layout (UI-spec §4): one tree of docks for all four presets, which
    /// differ in the panels that are in front.
    /// </summary>
    /// <remarks>
    /// Layout (spec §4.1): RootDock → horizontal ProportionalDock →
    ///  - left/center vertical column (~0.68): a DocumentDock (Source/Disassembly/Memory/Symbols/
    ///    Location/Modules tabs) over a bottom logs ToolDock (Console/DAP log/Memory/Terminal I/O).
    ///  - right vertical column (~0.32): an inspect ToolDock (Variables/Watch/Debug Status) over a
    ///    call ToolDock (Stack/Threads/Breakpoints/CPU Trace).
    /// The View menu brings a panel to the front (<see cref="ShowPanel"/>).
    /// </remarks>
    public sealed class DebuggerDockFactory : Factory
    {
        /// <summary>The shared session every panel binds to.</summary>
        private readonly DapSession _session;

        /// <summary>All panel view models, keyed by their stable id (for the locators).</summary>
        private readonly Dictionary<string, IDockable> _panels = new Dictionary<string, IDockable>();

        /// <summary>The ids of all panels, in the order of the docks.</summary>
        internal static readonly string[] PanelIds =
        {
            "Source", "Disassembly", "Memory", "Symbols", "Location", "Modules",
            "Console", "DapLog", "Memory.Full", "Terminal",
            "Variables", "Watch", "DebugStatus",
            "Stack", "Threads", "Breakpoints", "CpuTrace",
        };

        // The dock each panel of PanelIds is made in.
        private static readonly string[] s_homes =
        {
            "SourceDock", "SourceDock", "SourceDock", "SourceDock", "SourceDock", "SourceDock",
            "LogsDock", "LogsDock", "LogsDock", "LogsDock",
            "InspectDock", "InspectDock", "InspectDock",
            "CallDock", "CallDock", "CallDock", "CallDock",
        };

        /// <summary>The root dock (kept for the dockable locator).</summary>
        private IRootDock? _rootDock;

        /// <summary>The active preset name (drives which tabs are focused).</summary>
        private string _preset = "source";

        /// <summary>
        /// Creates the factory over the debugger session.
        /// </summary>
        /// <param name="session">
        /// The shared debugger session injected into every panel.
        /// </param>
        public DebuggerDockFactory(DapSession session)
        {
            _session = session;
        }

        /// <summary>
        /// Builds the default-preset layout.
        /// </summary>
        /// <returns>
        /// The root dock to bind to the window's <c>DockControl</c>.
        /// </returns>
        /// <summary>
        /// Rebuilds the layout for a named preset and returns the fresh root (UI-spec §8.1/§8.4).
        /// </summary>
        /// <param name="preset">
        /// One of <c>source</c> / <c>disasm</c> / <c>memory</c> / <c>triage</c>.
        /// </param>
        /// <returns>
        /// The initialized root dock to bind to the <c>DockControl</c>.
        /// </returns>
        public IRootDock BuildPreset(string preset)
        {
            _preset = preset;
            IRootDock root = CreateLayout();
            InitLayout(root);
            return root;
        }

        /// <summary>
        /// Brings a panel to the front of the panels it shares a place with. One that was closed comes back in the
        /// dock it was made in, or in another when that is gone too.
        /// </summary>
        /// <param name="root">
        /// The layout that is shown.
        /// </param>
        /// <param name="id">
        /// The panel's id.
        /// </param>
        /// <returns>
        /// False when there is no such panel.
        /// </returns>
        public bool ShowPanel(IRootDock root, string id)
        {
            int index = Array.IndexOf(PanelIds, id);
            if (index < 0 || !_panels.TryGetValue(id, out IDockable? panel))
            {
                return false;
            }

            if (panel.Owner is not IDock owner || owner.VisibleDockables == null || !owner.VisibleDockables.Contains(panel))
            {
                IDock? home = FindDock(root, s_homes[index]) ?? FindDock(root, "SourceDock");
                if (home == null)
                {
                    return false;
                }

                AddDockable(home, panel);
            }

            SetActiveDockable(panel);
            SetFocusedDockable(root, panel);
            return true;
        }

        /// <summary>
        /// Gets a panel's title.
        /// </summary>
        /// <param name="id">
        /// The panel's id.
        /// </param>
        /// <returns>
        /// The title.
        /// </returns>
        public string TitleOf(string id)
        {
            // Two panels show memory; the menu has to tell them apart.
            if (id == "Memory.Full") return "Memory (below)";
            return _panels.TryGetValue(id, out IDockable? panel) ? panel.Title ?? id : id;
        }

        private static IDock? FindDock(IDockable from, string id)
        {
            if (from is not IDock dock)
            {
                return null;
            }

            if (dock.Id == id)
            {
                return dock;
            }

            for (int i = 0; dock.VisibleDockables != null && i < dock.VisibleDockables.Count; i++)
            {
                IDock? found = FindDock(dock.VisibleDockables[i], id);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        public override IRootDock CreateLayout()
        {
            // A fresh build each time (preset switch discards transient floats, per spec §8.4).
            _panels.Clear();

            // Center document area: the six Source-area tabs.
            DocumentDock sourceDock = new DocumentDock
            {
                Id = "SourceDock",
                Title = "SourceDock",
                Proportion = 0.72,
                IsCollapsable = false,
                CanCreateDocument = false,
                EnableWindowDrag = true,
                VisibleDockables = CreateList<IDockable>(
                    Panel(new SourceDocumentViewModel(_session)),
                    Panel(new DisassemblyDocumentViewModel(_session)),
                    Panel(new MemoryDocumentViewModel(_session)),
                    Panel(new SymbolsDocumentViewModel(_session)),
                    Panel(new LocationDocumentViewModel(_session)),
                    Panel(new ModulesDocumentViewModel(_session))),
            };
            // Disassembly is the live code view for RetroCore machines (most have no source map). The
            // Memory preset focuses the Memory document instead.
            sourceDock.ActiveDockable = (IDockable)_panels[_preset == "memory" ? "Memory" : "Disassembly"];

            // Bottom logs strip.
            ToolDock logsDock = new ToolDock
            {
                Id = "LogsDock",
                Title = "LogsDock",
                Proportion = 0.28,
                Alignment = Alignment.Bottom,
                VisibleDockables = CreateList<IDockable>(
                    Panel(new ConsoleToolViewModel(_session)),
                    Panel(new DapLogToolViewModel(_session)),
                    Panel(new MemoryFullToolViewModel(_session)),
                    Panel(new TerminalToolViewModel(_session))),
            };
            logsDock.ActiveDockable = (IDockable)_panels[_preset == "triage" ? "DapLog" : (_preset == "memory" ? "Memory.Full" : "Console")];

            ProportionalDock leftColumn = new ProportionalDock
            {
                Id = "LeftColumn",
                Proportion = 0.68,
                Orientation = Orientation.Vertical,
                VisibleDockables = CreateList<IDockable>(
                    sourceDock,
                    new ProportionalDockSplitter { Id = "LeftSplitter" },
                    logsDock),
            };

            // Right column: inspect (top) over call (bottom).
            ToolDock inspectDock = new ToolDock
            {
                Id = "InspectDock",
                Title = "InspectDock",
                Proportion = 0.55,
                Alignment = Alignment.Right,
                VisibleDockables = CreateList<IDockable>(
                    Panel(new VariablesToolViewModel(_session)),
                    Panel(new WatchToolViewModel(_session)),
                    Panel(new DebugStatusToolViewModel(_session))),
            };
            inspectDock.ActiveDockable = (IDockable)_panels["Variables"];

            ToolDock callDock = new ToolDock
            {
                Id = "CallDock",
                Title = "CallDock",
                Proportion = 0.45,
                Alignment = Alignment.Right,
                VisibleDockables = CreateList<IDockable>(
                    Panel(new StackToolViewModel(_session)),
                    Panel(new ThreadsToolViewModel(_session)),
                    Panel(new BreakpointsToolViewModel(_session)),
                    Panel(new CpuTraceToolViewModel(_session))),
            };
            callDock.ActiveDockable = (IDockable)_panels[(_preset == "disasm" || _preset == "triage") ? "CpuTrace" : "Stack"];

            ProportionalDock rightColumn = new ProportionalDock
            {
                Id = "RightColumn",
                Proportion = 0.32,
                Orientation = Orientation.Vertical,
                VisibleDockables = CreateList<IDockable>(
                    inspectDock,
                    new ProportionalDockSplitter { Id = "RightSplitter" },
                    callDock),
            };

            ProportionalDock main = new ProportionalDock
            {
                Id = "DebuggerMain",
                Orientation = Orientation.Horizontal,
                VisibleDockables = CreateList<IDockable>(
                    leftColumn,
                    new ProportionalDockSplitter { Id = "MainSplitter" },
                    rightColumn),
            };

            IRootDock root = CreateRootDock();
            root.Id = "DebuggerRoot";
            root.Title = "DebuggerRoot";
            root.IsCollapsable = false;
            root.VisibleDockables = CreateList<IDockable>(main);
            root.ActiveDockable = main;
            root.DefaultDockable = main;

            // Edge pinned-dockable collections MUST be non-null or docking a floated panel back onto an
            // edge loses it (the bug we hit in the main shell). PinnedDock starts empty.
            root.LeftPinnedDockables = CreateList<IDockable>();
            root.RightPinnedDockables = CreateList<IDockable>();
            root.TopPinnedDockables = CreateList<IDockable>();
            root.BottomPinnedDockables = CreateList<IDockable>();
            root.PinnedDock = null;

            _rootDock = root;
            return root;
        }

        /// <summary>
        /// Registers the locators (context / dockable / host window) and runs base initialization.
        /// </summary>
        /// <param name="layout">
        /// The root layout to initialize.
        /// </param>
        public override void InitLayout(IDockable layout)
        {
            ContextLocator = new Dictionary<string, Func<object?>>();
            DockableLocator = new Dictionary<string, Func<IDockable?>>
            {
                ["DebuggerRoot"] = () => _rootDock,
            };

            // Map every panel id back to its instance (for floating / future serialization).
            foreach (KeyValuePair<string, IDockable> kvp in _panels)
            {
                string id = kvp.Key;
                IDockable panel = kvp.Value;
                ContextLocator[id] = () => panel;
                DockableLocator[id] = () => panel;
            }

            HostWindowLocator = new Dictionary<string, Func<IHostWindow?>>
            {
                [nameof(IDockWindow)] = () => new HostWindow(),
            };

            base.InitLayout(layout);
        }

        /// <summary>
        /// Records a panel by its id (so the locators can resolve it) and returns it for the tree.
        /// </summary>
        /// <param name="panel">
        /// The panel view model (its <c>Id</c> must be set).
        /// </param>
        /// <returns>
        /// The same panel, as an <see cref="IDockable"/>.
        /// </returns>
        private IDockable Panel(IDockable panel)
        {
            if (!string.IsNullOrEmpty(panel.Id))
            {
                _panels[panel.Id!] = panel;
            }

            return panel;
        }
    }
}
