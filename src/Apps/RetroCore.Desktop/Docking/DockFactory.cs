using System;
using System.Collections.Generic;

using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;

using RetroCore.Desktop.ViewModels;

namespace RetroCore.Desktop.Docking
{
    /// <summary>
    /// Builds and manages the RetroCore shell dock layout.
    /// </summary>
    /// <remarks>
    /// <para><b>Layout</b></para>
    /// Root → vertical <c>ProportionalDock</c> →
    ///  - a center <c>ToolDock</c> holding the display panel (~0.8 of the height).
    ///  - a <c>ProportionalDockSplitter</c>.
    ///  - a bottom <c>ToolDock</c> holding the console panel (~0.2 of the height).
    ///
    /// The console is hidden by default — <see cref="ToggleConsole"/> shows / hides it by adding or
    /// removing the bottom dock + splitter from the main proportional dock, so when the console is
    /// hidden the display fills the whole region (no empty stub). The visible-dockable lists are the
    /// MVVM observable collections produced by <c>CreateList</c>, so add / remove re-renders the dock.
    ///
    /// This is the template the rest of the conversion copies: a strongly-typed factory that owns the
    /// panel view models, registers the locators (so floating / multi-monitor and layout persistence
    /// work later), and exposes layout operations as plain methods the shell VM drives.
    /// </remarks>
    public sealed class DockFactory : Factory
    {
        /// <summary>The display panel view model (centerpiece, never closed).</summary>
        private readonly DisplayPanelViewModel _display;

        /// <summary>The console panel view model (hidden by default, toggled by the shell).</summary>
        private readonly ConsolePanelViewModel _console;

        /// <summary>The root dock, kept for the dockable locator.</summary>
        private IRootDock? _rootDock;

        /// <summary>The main vertical proportional dock the console dock is added to / removed from.</summary>
        private ProportionalDock? _mainLayout;

        /// <summary>The bottom dock holding the console (toggled in / out of the layout).</summary>
        private ToolDock? _consoleDock;

        /// <summary>The splitter between display and console (toggled with the console dock).</summary>
        private ProportionalDockSplitter? _consoleSplitter;

        /// <summary>Whether the console dock is currently part of the layout.</summary>
        private bool _consoleVisible;

        /// <summary>The document dock holding the display; screen tabs are added beside it.</summary>
        private DocumentDock? _displayDock;

        /// <summary>The screen tabs currently in the layout (docked or floated), so they can be taken out again.</summary>
        private readonly List<ScreenTabViewModel> _screenTabs = new List<ScreenTabViewModel>();

        /// <summary>The serial-port terminal tabs currently in the layout (docked or floated).</summary>
        private readonly List<TerminalTabViewModel> _terminalTabs = new List<TerminalTabViewModel>();

        /// <summary>
        /// Raised when the tab in front changes to or away from a serial-port terminal.
        /// </summary>
        /// <param name="terminal">
        /// The terminal tab now in front, or <c>null</c> when the tab now in front is not a
        /// terminal (the display, a screen tab, the console).
        /// </param>
        public delegate void FrontTerminalChanged(TerminalTabViewModel? terminal);

        /// <summary>
        /// Raised when the user brings a terminal tab to the front, or leaves one for another tab.
        /// The shell uses it to send typed keys to that terminal's port.
        /// </summary>
        public event FrontTerminalChanged? OnFrontTerminalChanged;

        /// <summary>
        /// Creates the factory over the two shell panel view models.
        /// </summary>
        /// <param name="display">
        /// The display panel view model.
        /// </param>
        /// <param name="console">
        /// The console panel view model.
        /// </param>
        public DockFactory(DisplayPanelViewModel display, ConsolePanelViewModel console)
        {
            _display = display;
            _console = console;
        }

        /// <summary>
        /// Gets whether the console dock is currently visible in the layout.
        /// </summary>
        public bool IsConsoleVisible
        {
            get { return _consoleVisible; }
        }

        /// <summary>
        /// Builds the initial dock layout (display center, console bottom).
        /// </summary>
        /// <returns>
        /// The root dock to assign to the <c>DockControl</c>.
        /// </returns>
        public override IRootDock CreateLayout()
        {
            // The display lives in a DocumentDock, NOT a ToolDock: a DocumentDock with
            // IsCollapsable = false stays in the layout as a persistent drop target even when the
            // display is floated out, so the floated window can be docked back in. A ToolDock
            // collapses when emptied, which destroys the drop target and made re-docking fail.
            DocumentDock displayDock = new DocumentDock
            {
                Id = "DisplayDock",
                Title = "DisplayDock",
                Proportion = 0.8,
                IsCollapsable = false,
                CanCreateDocument = false,
                EnableWindowDrag = true,
                ActiveDockable = _display,
                VisibleDockables = CreateList<IDockable>(_display),
            };
            _displayDock = displayDock;

            ToolDock consoleDock = new ToolDock
            {
                Id = "ConsoleDock",
                Title = "ConsoleDock",
                Proportion = 0.2,
                ActiveDockable = _console,
                VisibleDockables = CreateList<IDockable>(_console),
            };
            _consoleDock = consoleDock;

            _consoleSplitter = new ProportionalDockSplitter { Id = "ConsoleSplitter" };

            // The console starts hidden, so the main layout initially contains only the display.
            // ToggleConsole() appends the splitter + console dock on demand.
            ProportionalDock main = new ProportionalDock
            {
                Id = "MainLayout",
                Orientation = Orientation.Vertical,
                VisibleDockables = CreateList<IDockable>(displayDock),
                ActiveDockable = displayDock,
            };
            _mainLayout = main;
            _consoleVisible = false;

            IRootDock root = CreateRootDock();
            root.Id = "Root";
            root.Title = "Root";
            root.IsCollapsable = false;
            root.VisibleDockables = CreateList<IDockable>(main);
            root.ActiveDockable = main;
            root.DefaultDockable = main;

            // Initialize the edge pinned-dockable collections (canonical Dock pattern). These MUST be
            // non-null: docking a floated window onto an edge / dock indicator adds it to one of these
            // lists — if they are null the operation fails and the dockable is LOST (which is what made
            // re-docking appear "broken"). PinnedDock starts empty.
            root.LeftPinnedDockables = CreateList<IDockable>();
            root.RightPinnedDockables = CreateList<IDockable>();
            root.TopPinnedDockables = CreateList<IDockable>();
            root.BottomPinnedDockables = CreateList<IDockable>();
            root.PinnedDock = null;

            _rootDock = root;

            return root;
        }

        /// <summary>
        /// Registers the locators (context / dockable / host window) then runs base initialization.
        /// </summary>
        /// <param name="layout">
        /// The root layout to initialize.
        /// </param>
        public override void InitLayout(IDockable layout)
        {
            ContextLocator = new Dictionary<string, Func<object?>>
            {
                ["Display"] = () => _display,
                ["Console"] = () => _console,
            };

            DockableLocator = new Dictionary<string, Func<IDockable?>>
            {
                ["Root"] = () => _rootDock,
                ["Display"] = () => _display,
                ["Console"] = () => _console,
            };

            // Registering the host-window locator now means floating / multi-monitor works later
            // without revisiting the factory.
            HostWindowLocator = new Dictionary<string, Func<IHostWindow?>>
            {
                [nameof(IDockWindow)] = () => new HostWindow(),
            };

            base.InitLayout(layout);
        }

        /// <summary>
        /// Shows or hides the console dock at the bottom of the layout.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the console is now visible; <c>false</c> when it was hidden.
        /// </returns>
        public bool ToggleConsole()
        {
            if (_mainLayout?.VisibleDockables == null || _consoleDock == null || _consoleSplitter == null)
            {
                return _consoleVisible;
            }

            if (_consoleVisible)
            {
                // Hide: drop the splitter + console dock so the display fills the region.
                _mainLayout.VisibleDockables.Remove(_consoleSplitter);
                _mainLayout.VisibleDockables.Remove(_consoleDock);
                _consoleVisible = false;
            }
            else
            {
                // Show: append the splitter + console dock under the display.
                _mainLayout.VisibleDockables.Add(_consoleSplitter);
                _mainLayout.VisibleDockables.Add(_consoleDock);
                SetActiveDockable(_console);
                _consoleVisible = true;
            }

            return _consoleVisible;
        }

        /// <summary>
        /// Brings the Display tab to the front of the dock it is in now, and its floating window
        /// to the front when it has been floated.
        /// </summary>
        public void BringDisplayToFront()
        {
            SetActiveDockable(_display);
            ActivateWindow(_display);
        }

        /// <summary>
        /// Opens the Settings tab beside the display, or brings it to the front when it is open.
        /// </summary>
        /// <param name="tab">
        /// The tab.
        /// </param>
        public void ShowSettingsTab(SettingsTabViewModel tab)
        {
            if (_displayDock == null)
            {
                return;
            }

            IDock? owner = tab.Owner as IDock;
            if (owner?.VisibleDockables == null || !owner.VisibleDockables.Contains(tab))
            {
                AddDockable(_displayDock, tab);
            }
            SetActiveDockable(tab);
        }

        /// <summary>
        /// Puts one tab per extra screen beside the display, replacing any screen tabs already there.
        /// </summary>
        /// <param name="tabs">
        /// The new tabs, in screen order; empty to just take the old ones out.
        /// </param>
        /// <remarks>
        /// The display stays the active tab, because keyboard input goes to it. The old tabs are
        /// taken out wherever the user left them (see <see cref="ClearScreenTabs"/>) and stop drawing.
        /// </remarks>
        public void SetScreenTabs(IReadOnlyList<ScreenTabViewModel> tabs)
        {
            ClearScreenTabs();
            if (_displayDock == null)
            {
                return;
            }

            for (int i = 0; i < tabs.Count; i++)
            {
                AddDockable(_displayDock, tabs[i]);
                _screenTabs.Add(tabs[i]);
            }

            if (tabs.Count > 0)
            {
                SetActiveDockable(_display);
            }
        }

        /// <summary>
        /// Takes every screen tab out of the layout and stops it drawing.
        /// </summary>
        /// <remarks>
        /// A tab may have been dragged into a floating window, or into another dock, so it is
        /// removed from whatever dock owns it now, not from the display dock. Removing with
        /// collapse on also closes a floating window the removal leaves empty: measured in
        /// ScreenTabsDockTests, the window list is empty afterwards with no extra close here.
        /// </remarks>
        public void ClearScreenTabs()
        {
            for (int i = 0; i < _screenTabs.Count; i++)
            {
                ScreenTabViewModel tab = _screenTabs[i];

                // Dock leaves Owner set after a remove, so Owner alone does not say the tab is
                // still in the layout; the owner's own list does.
                IDock? owner = tab.Owner as IDock;
                if (owner?.VisibleDockables != null && owner.VisibleDockables.Contains(tab))
                {
                    RemoveDockable(tab, true);
                }
                tab.StopRendering();
            }
            _screenTabs.Clear();
        }

        /// <summary>
        /// Gets the screen tabs currently in the layout.
        /// </summary>
        public IReadOnlyList<ScreenTabViewModel> ScreenTabs
        {
            get { return _screenTabs; }
        }

        /// <summary>
        /// Gets which screen's tab is in front in the display dock: 0 the main display, 1 the first screen
        /// tab and so on, -1 when another tab is.
        /// </summary>
        public int FrontScreen
        {
            get
            {
                IDockable? front = _displayDock?.ActiveDockable;
                if (ReferenceEquals(front, _display)) return 0;
                return front is ScreenTabViewModel tab ? _screenTabs.IndexOf(tab) + 1 : -1;
            }
        }

        /// <summary>
        /// Brings a screen's tab to the front, and its floating window when it has been floated.
        /// </summary>
        /// <param name="index">0 for the main display, 1 for the first screen tab; one that is not there gives the main display.</param>
        public void BringScreenToFront(int index)
        {
            if (index < 1 || index > _screenTabs.Count)
            {
                BringDisplayToFront();
                return;
            }

            SetActiveDockable(_screenTabs[index - 1]);
            ActivateWindow(_screenTabs[index - 1]);
        }

        /// <summary>
        /// Gets the serial-port terminal tabs currently in the layout.
        /// </summary>
        public IReadOnlyList<TerminalTabViewModel> TerminalTabs
        {
            get { return _terminalTabs; }
        }

        /// <summary>
        /// Puts one tab per serial-port terminal beside the display, replacing any terminal tabs
        /// already there.
        /// </summary>
        /// <param name="tabs">
        /// The new tabs, in terminal order; empty to just take the old ones out.
        /// </param>
        /// <param name="terminalInFront">
        /// True to open on the first terminal: the machine cannot draw on its screen.
        /// </param>
        /// <remarks>
        /// Otherwise the display stays the tab in front, so the machine keeps the keyboard until
        /// the user picks a terminal. The old tabs are taken out wherever the user left them.
        /// </remarks>
        public void SetTerminalTabs(IReadOnlyList<TerminalTabViewModel> tabs, bool terminalInFront = false)
        {
            ClearTerminalTabs();
            if (_displayDock == null)
            {
                return;
            }

            for (int i = 0; i < tabs.Count; i++)
            {
                AddDockable(_displayDock, tabs[i]);
                _terminalTabs.Add(tabs[i]);
            }

            if (tabs.Count > 0)
            {
                SetActiveDockable(terminalInFront ? tabs[0] : _display);
            }
        }

        /// <summary>
        /// Takes every terminal tab out of the layout and stops it drawing.
        /// </summary>
        /// <remarks>
        /// Same removal rule as <see cref="ClearScreenTabs"/>: a tab may have been dragged into a
        /// floating window or another dock, so it is removed from whatever dock owns it now. Ends
        /// with <see cref="OnFrontTerminalChanged"/> raised with <c>null</c>, so keys stop going
        /// to a port whose tab is gone.
        /// </remarks>
        public void ClearTerminalTabs()
        {
            bool hadTabs = _terminalTabs.Count > 0;
            for (int i = 0; i < _terminalTabs.Count; i++)
            {
                TerminalTabViewModel tab = _terminalTabs[i];
                IDock? owner = tab.Owner as IDock;
                if (owner?.VisibleDockables != null && owner.VisibleDockables.Contains(tab))
                {
                    RemoveDockable(tab, true);
                }
                tab.StopRendering();
            }
            _terminalTabs.Clear();

            if (hadTabs)
            {
                OnFrontTerminalChanged?.Invoke(null);
            }
        }

        /// <summary>
        /// Tells the shell which terminal, if any, is now the tab in front, then runs the base
        /// handling.
        /// </summary>
        /// <param name="dockable">
        /// The dockable that became active, or <c>null</c>.
        /// </param>
        /// <remarks>
        /// Only a change between docks of THIS layout matters, so an active dockable that is not
        /// one of our terminal tabs, or no dockable at all, reports <c>null</c>.
        /// </remarks>
        public override void OnActiveDockableChanged(IDockable? dockable)
        {
            TerminalTabViewModel? terminal = dockable as TerminalTabViewModel;
            if (terminal != null && !_terminalTabs.Contains(terminal))
            {
                terminal = null;
            }

            OnFrontTerminalChanged?.Invoke(terminal);
            base.OnActiveDockableChanged(dockable);
        }
    }
}
