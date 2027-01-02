using Dock.Model.Mvvm.Controls;

using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// Dockable panel that hosts the machine display surface.
    /// </summary>
    /// <remarks>
    /// <para><b>MVVM boundary — read before changing.</b></para>
    /// This is the proof-of-pattern for the intentional hybrid: MVVM at the panel boundary,
    /// imperative code-behind for the hot render path. The view model owns the
    /// <see cref="RetroCoreHost"/> / engine reference and the <see cref="EmulatorDisplayControl"/>
    /// instance, and exposes only panel-level state (title, the control to host). It does NOT wrap
    /// the framebuffer in bindings or observable properties — the per-frame pixel push and engine
    /// wiring stay inside <see cref="EmulatorDisplayControl"/> exactly as before. The
    /// <c>DisplayPanelView</c> hosts <see cref="Display"/> directly; the renderer is untouched.
    ///
    /// Ownership of the control was relocated here from <c>MainWindow</c> code-behind — the control
    /// itself, its engine wiring, and its render loop are unchanged.
    /// </remarks>
    public sealed class DisplayPanelViewModel : Document
    {
        /// <summary>The control rendering the machine framebuffer (imperative render path, untouched).</summary>
        private readonly EmulatorDisplayControl _display;

        /// <summary>The live drawn operator panel, for a machine whose panel is its main display.</summary>
        private readonly OperatorPanelView _panel;

        /// <summary>What the tab shows now: <see cref="_display"/> or <see cref="_panel"/>.</summary>
        private object _shown;

        /// <summary>
        /// Creates the display panel, builds its display control, and wires it to the engine.
        /// </summary>
        /// <param name="host">
        /// The composition root owning the emulation engine and input mode.
        /// </param>
        public DisplayPanelViewModel(RetroCoreHost host)
        {
            Id = "Display";
            Title = "Display";
            // The display is the centerpiece, hosted in a non-collapsable DocumentDock (matches the
            // canonical Dock sample's center). It can float and dock back now that the RootDock's
            // pinned-dockable collections are initialized in DockFactory (the missing init was what
            // made re-docking lose the panel). It cannot be CLOSED (losing the emulator surface is the
            // worst outcome); float/drag/re-dock are allowed. Per-panel docking can be disabled later
            // via CanFloat/CanDrag=false if the final layout spec calls for a fixed shell.
            CanClose = false;
            CanFloat = true;
            CanPin = false;

            _display = new EmulatorDisplayControl();
            _display.SetEngine(host.Engine);
            _display.SetInputMode(host.InputMode);

            // Machine-console surface: drives wheel scrollback and the paste drip for a machine
            // that has console ports but no framebuffer of its own.
            _display.SetConsole(host.Console);

            // The drawn operator panel, scaled to the tab. Built once, shown only for a machine
            // that says its panel is its main display (ShowOperatorPanel); its timer runs only
            // while it is shown.
            _panel = new OperatorPanelView(host, true);
            _shown = _display;
            MissingRoms = new MissingRomBar(host.FreeRoms);
        }

        /// <summary>
        /// Gets the bar under the screen that helps with a missing ROM; hidden when none is missing.
        /// </summary>
        public MissingRomBar MissingRoms { get; }

        /// <summary>
        /// Gets the hosted display control so the view can present it and the shell can route
        /// keyboard input / focus to it (the render path lives entirely inside this control).
        /// </summary>
        public EmulatorDisplayControl Display
        {
            get { return _display; }
        }

        /// <summary>
        /// Gets what the tab shows: the machine's screen (<see cref="Display"/>), or the live drawn
        /// operator panel (<see cref="Panel"/>) for a machine whose panel is its main display.
        /// </summary>
        public object Shown
        {
            get { return _shown; }
            private set { SetProperty(ref _shown, value); }
        }

        /// <summary>
        /// Gets the live drawn operator panel the tab shows for a machine whose panel is its main
        /// display.
        /// </summary>
        public OperatorPanelView Panel
        {
            get { return _panel; }
        }

        /// <summary>
        /// Gets a value indicating whether the tab shows the drawn operator panel.
        /// </summary>
        public bool IsShowingPanel
        {
            get { return ReferenceEquals(_shown, _panel); }
        }

        /// <summary>
        /// Shows the drawn operator panel in the tab, or the machine's screen.
        /// </summary>
        /// <param name="panel">
        /// True for a machine whose drawn operator panel is its main display
        /// (<c>OperatorPanels.IsMainDisplay</c>); false for every other machine.
        /// </param>
        /// <remarks>
        /// The screen control keeps running either way (keyboard routing and the engine wiring
        /// stay as they are); only what the tab hosts changes. The panel reads the
        /// attached machine when it comes into the window and follows a change of machine.
        /// </remarks>
        public void ShowOperatorPanel(bool panel)
        {
            if (panel == IsShowingPanel) return;
            Shown = panel ? _panel : _display;
        }

        /// <summary>
        /// Starts the display control's render loop.
        /// </summary>
        /// <remarks>
        /// Called by the shell after the dock layout is realized, preserving the original start
        /// order (create + wire the engine, then start rendering once the control is in the tree).
        /// </remarks>
        public void StartRendering()
        {
            _display.StartRendering();
        }

        /// <summary>
        /// Stops the display control's render loop; the shell calls it when its window closes.
        /// </summary>
        /// <remarks>
        /// The control stops its own timer when it leaves the window, but while the operator panel
        /// is shown it is not in the window, so a running timer kept the closed window, its host
        /// and its machine (heap dump, 2026-12-02).
        /// </remarks>
        public void StopRendering()
        {
            _display.StopRendering();
        }
    }
}
