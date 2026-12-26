using System;
using System.Collections.ObjectModel;
using System.ComponentModel;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Dock.Model.Controls;

using RetroCore.Hosting;

using RetroCore.Desktop.Debugger.Services;
using RetroCore.Desktop.ViewModels;

namespace RetroCore.Desktop.Debugger.ViewModels
{
    /// <summary>
    /// View model for the debugger window: owns the <see cref="DapSession"/> and the
    /// <see cref="DebuggerDockFactory"/>, exposes the dock <see cref="Layout"/>, and surfaces the
    /// toolbar / menu as gated <c>[RelayCommand]</c>s (UI-spec §3.1, §5; gating §10).
    /// </summary>
    public partial class DebuggerWindowViewModel : ViewModelBase
    {
        /// <summary>The dock factory that builds the layout.</summary>
        private readonly DebuggerDockFactory _factory;

        /// <summary>Refresh timer pulling live engine state, or <c>null</c> in mock mode.</summary>
        private readonly DispatcherTimer? _timer;

        /// <summary>Persisted preset, restored on open and saved on close.</summary>
        /// <remarks>
        /// No theme is kept here or anywhere else in the debugger. The app has one theme, picked in
        /// Preferences and owned by <see cref="RetroCore.Desktop.Themes.ThemeManager"/>;
        /// the debugger window follows it like every other window. See <see cref="ThemeService"/>
        /// for what the debugger's own theme used to break.
        /// </remarks>
        private readonly DebuggerPrefs _prefs;

        /// <summary>The folder <see cref="_prefs"/> is read from and saved to.</summary>
        private readonly string _storageDirectory;

        /// <summary>The active preset name (persisted).</summary>
        private string _currentPreset;

        /// <summary>Manages named user layouts (preset only) for the Layouts flyout.</summary>
        private readonly LayoutService _layouts;

        /// <summary>The name typed in the "Save current arrangement" field.</summary>
        [ObservableProperty]
        private string _newLayoutName = string.Empty;

        /// <summary>
        /// Creates a mock debugger window view model (design-time / preview).
        /// </summary>
        public DebuggerWindowViewModel()
            : this(null)
        {
        }

        /// <summary>
        /// Creates the debugger window view model: builds the session (live over the engine when one is
        /// supplied), the dock factory and the layout, and starts the refresh timer for live mode.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine to debug, or <c>null</c> for mock data.
        /// </param>
        public DebuggerWindowViewModel(EmulationEngine? engine)
            : this(engine, DebuggerPrefs.DefaultDirectory())
        {
        }

        /// <summary>
        /// Creates the debugger window view model with its preferences and saved layouts kept in a
        /// given folder.
        /// </summary>
        /// <param name="engine">
        /// The emulation engine to debug, or <c>null</c> for mock data.
        /// </param>
        /// <param name="storageDirectory">
        /// The folder holding <c>prefs.json</c> and the <c>Layouts</c> folder. The app passes the
        /// user's app-data folder; tests pass a temporary one so the user's files are never touched.
        /// </param>
        public DebuggerWindowViewModel(EmulationEngine? engine, string storageDirectory)
        {
            Session = engine != null ? new DapSession(engine) : new DapSession();
            // Re-evaluate command gating whenever the session state / capabilities change.
            Session.PropertyChanged += OnSessionPropertyChanged;

            // Restore the last preset. Nothing about the theme is read: an old prefs.json may still
            // hold a "Theme" key, and it is skipped on load and gone after the next save.
            _storageDirectory = storageDirectory;
            _layouts = new LayoutService(System.IO.Path.Combine(storageDirectory, "Layouts"));
            _prefs = DebuggerPrefs.Load(storageDirectory);
            _currentPreset = _prefs.Preset;
            _factory = new DebuggerDockFactory(Session);
            Layout = _factory.BuildPreset(_currentPreset);
            ReloadLayouts();

            if (engine != null)
            {
                // Poll the live engine like the legacy window (150 ms); fires on the UI thread, so
                // the snapshot read (under the engine lock) and the observable updates are safe.
                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _timer.Tick += OnRefreshTick;
                _timer.Start();
            }
        }

        /// <summary>Gets the shared debugger session bound across the window.</summary>
        public DapSession Session { get; }

        /// <summary>The dock layout bound to the window's <c>DockControl</c> (swapped on preset change).</summary>
        [ObservableProperty]
        private IRootDock? _layout;

        /// <summary>The user's saved layouts (shown in the Layouts flyout).</summary>
        public ObservableCollection<SavedLayout> SavedLayouts { get; } = new ObservableCollection<SavedLayout>();

        /// <summary>
        /// Stops the refresh timer and releases the debug gate (called when the window closes).
        /// </summary>
        public void Shutdown()
        {
            _timer?.Stop();
            _prefs.Preset = _currentPreset;
            _prefs.Save(_storageDirectory);
            Session.Shutdown();
        }

        private void OnRefreshTick(object? sender, EventArgs e)
        {
            Session.Refresh();
        }

        // ── Execution-control commands (AVALONIA_PORT_SPEC.md §3.3, gating §1.2/§10) ─────

        /// <summary>Continue / Run (F5).</summary>
        [RelayCommand(CanExecute = nameof(CanRun))]
        private void Continue()
        {
            Session.Continue();
        }

        /// <summary>Break / Pause (F6).</summary>
        [RelayCommand(CanExecute = nameof(IsRunning))]
        private void Break()
        {
            Session.Break();
        }

        /// <summary>Step Over (F10).</summary>
        [RelayCommand(CanExecute = nameof(IsStopped))]
        private void StepOver()
        {
            Session.StepOver();
        }

        /// <summary>Step In (F11).</summary>
        [RelayCommand(CanExecute = nameof(IsStopped))]
        private void StepIn()
        {
            Session.StepIn();
        }

        /// <summary>Step Out (Shift+F11).</summary>
        [RelayCommand(CanExecute = nameof(IsStopped))]
        private void StepOut()
        {
            Session.StepOut();
        }

        /// <summary>Step Back (F9) — only when the server supports reverse execution.</summary>
        [RelayCommand(CanExecute = nameof(CanStepBack))]
        private void StepBack()
        {
            Session.StepBack();
        }

        /// <summary>Switches the dock layout preset (<c>source</c> / <c>disasm</c> / <c>memory</c> / <c>triage</c>).</summary>
        /// <param name="name">The preset name.</param>
        [RelayCommand]
        private void SwitchPreset(string? name)
        {
            _currentPreset = name ?? "source";
            Layout = _factory.BuildPreset(_currentPreset);
        }

        /// <summary>Saves the current arrangement (the preset) as a named layout.</summary>
        [RelayCommand]
        private void SaveLayout()
        {
            if (string.IsNullOrWhiteSpace(NewLayoutName))
            {
                return;
            }

            _layouts.Save(NewLayoutName.Trim(), _currentPreset);
            NewLayoutName = string.Empty;
            ReloadLayouts();
        }

        /// <summary>Applies a saved layout (restores its preset; the app theme is left alone).</summary>
        /// <param name="layout">The saved layout to apply.</param>
        [RelayCommand]
        private void ApplyLayout(SavedLayout? layout)
        {
            if (layout == null)
            {
                return;
            }

            _currentPreset = layout.Preset;
            Layout = _factory.BuildPreset(_currentPreset);
        }

        /// <summary>Deletes a saved layout.</summary>
        /// <param name="layout">The saved layout to delete.</param>
        [RelayCommand]
        private void DeleteLayout(SavedLayout? layout)
        {
            if (layout == null)
            {
                return;
            }

            _layouts.Delete(layout.Id);
            ReloadLayouts();
        }

        private void ReloadLayouts()
        {
            SavedLayouts.Clear();
            System.Collections.Generic.IReadOnlyList<SavedLayout> list = _layouts.List();
            for (int i = 0; i < list.Count; i++)
            {
                SavedLayouts.Add(list[i]);
            }
        }

        private bool CanRun()
        {
            return Session.CanRun;
        }

        private bool IsRunning()
        {
            return Session.IsRunning;
        }

        private bool IsStopped()
        {
            return Session.IsStopped;
        }

        private bool CanStepBack()
        {
            return Session.IsStopped && Session.SupportsStepBack;
        }

        /// <summary>
        /// Re-evaluates command gating when the session state or capabilities change.
        /// </summary>
        /// <param name="sender">
        /// The session.
        /// </param>
        /// <param name="e">
        /// The changed property.
        /// </param>
        private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DapSession.State)
                || e.PropertyName == nameof(DapSession.CanRun)
                || e.PropertyName == nameof(DapSession.IsRunning)
                || e.PropertyName == nameof(DapSession.IsStopped)
                || e.PropertyName == nameof(DapSession.SupportsStepBack))
            {
                ContinueCommand.NotifyCanExecuteChanged();
                BreakCommand.NotifyCanExecuteChanged();
                StepOverCommand.NotifyCanExecuteChanged();
                StepInCommand.NotifyCanExecuteChanged();
                StepOutCommand.NotifyCanExecuteChanged();
                StepBackCommand.NotifyCanExecuteChanged();
            }
        }
    }
}
