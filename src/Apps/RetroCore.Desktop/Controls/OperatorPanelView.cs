//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The drawn operator panel of the host's attached machine, live: the panel itself
    /// (<see cref="OperatorPanelControl"/>), scaled to fit, with a status line under it for the
    /// answer of the last click.
    /// </summary>
    /// <remarks>
    /// <para>Used in two places: the <see cref="OperatorPanelWindow"/> (View / Operator Panel, PANEL... and
    /// <c>panel.window</c>), and the main window's Display tab for a machine whose operator panel
    /// is its main display (<see cref="OperatorPanels.IsMainDisplay"/>, the S/360 and S/370).</para>
    /// <para>Every click runs a shared command (<c>panel.press</c>, <c>panel.set</c>) inside the
    /// engine's machine lock, the same command retrocore-cli, scripts and MCP use; the view then
    /// reads the machine again in that same lock, so a switch or key shows its effect at once.</para>
    /// <para>While running, the machine publishes a lamp snapshot at the end of each run slice;
    /// a timer here (30 per second) takes the newest. While the machine is paused nothing is
    /// published, so the timer reads the machine in the lock twice a second instead. Two views
    /// open at once (the tab and the window) share the published snapshots: one may take a
    /// snapshot the other then misses, and that one reads the machine itself after half a
    /// second.</para>
    /// <para>The timer runs only while the view is in a window (attached to the visual tree).
    /// While it is there the control counts itself as a watcher, which turns on the machine's
    /// lamp sampling (glow) and the instruction-address rows the <c>panel-running-address</c>
    /// setting allows.</para>
    /// </remarks>
    public sealed class OperatorPanelView : DockPanel
    {
        /// <summary>The host: engine and command stack.</summary>
        private readonly Hosting.RetroCoreHost _host;

        /// <summary>The drawn panel.</summary>
        private readonly OperatorPanelControl _panel = new OperatorPanelControl();

        /// <summary>The frame timer.</summary>
        private readonly DispatcherTimer _timer;

        /// <summary>The status line: the answer of the last click.</summary>
        private readonly TextBlock _status;

        /// <summary>A snapshot filled in the lock while the machine is paused.</summary>
        private OperatorPanelSnapshot? _paused;

        /// <summary>Counts the panel pictures drawn, the shared tracker the display chips use.</summary>
        private readonly RetroCore.Abstractions.Chips.FrameRateTracker _frames = new RetroCore.Abstractions.Chips.FrameRateTracker();

        /// <summary>When the last snapshot arrived.</summary>
        private DateTime _lastSnapshot = DateTime.MinValue;

        /// <summary>Make the view for a host; it shows the host's attached machine once it is in a window.</summary>
        /// <param name="host">The host.</param>
        /// <param name="scaleToFit">
        /// True to scale the panel to the space it is given (the Display tab); false to draw it at
        /// its own size, centred (the panel window, which is sized for it).
        /// </param>
        public OperatorPanelView(Hosting.RetroCoreHost host, bool scaleToFit)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _status = new TextBlock { Foreground = Themes.ThemeBrushes.SecondaryText, Margin = new Thickness(8, 4), TextWrapping = TextWrapping.Wrap };
            SetDock(_status, Avalonia.Controls.Dock.Bottom);
            Children.Add(_status);

            if (scaleToFit)
            {
                Viewbox box = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, Child = _panel };
                Children.Add(box);
            }
            else
            {
                _panel.HorizontalAlignment = HorizontalAlignment.Center;
                _panel.VerticalAlignment = VerticalAlignment.Center;
                Children.Add(_panel);
            }

            _panel.CommandRequested += OnCommand;
            // Not the constructor that takes the callback: in Avalonia 12 it also starts the timer, and
            // a timer running before the view is in a window never stops and keeps the closed window alive.
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += OnTick;
        }

        /// <summary>
        /// Gets the drawn panel (for tests).
        /// </summary>
        public OperatorPanelControl Panel => _panel;

        /// <summary>
        /// Gets the text of the status line (for tests).
        /// </summary>
        public string StatusText => _status.Text ?? string.Empty;

        /// <summary>
        /// Gets the title of the attached machine's drawn panel, or an empty string when it has none.
        /// </summary>
        public string PanelTitle => _panel.Layout?.Title ?? string.Empty;

        /// <summary>Gets how many new panel pictures per second are shown (the status bar's fps while the panel is the main display).</summary>
        public double CurrentFps => _frames.CurrentFPS;

        /// <summary>Show the attached machine's panel and read it once.</summary>
        public void ShowMachine()
        {
            _panel.ShowMachine(_host.Engine.CurrentMachine);
            ReadInLock();
        }

        /// <summary>Read the machine's panel in the machine lock and draw it (paused machine, after a click).</summary>
        public void ReadInLock()
        {
            if (_host.Engine.CurrentMachine is not IOperatorPanelLiveMachine live) return;
            if (_paused == null || _paused.Values.Length != live.PanelValues.Sources) _paused = new OperatorPanelSnapshot(live.PanelValues.Sources);
            OperatorPanelSnapshot target = _paused;
            _host.Engine.Invoke(() => live.CapturePanel(target));
            _panel.Update(target);
            _frames.RecordFrame();
            _lastSnapshot = DateTime.UtcNow;
        }

        /// <summary>
        /// Runs one tick of the view's 30 Hz timer now (for headless tests, whose clock never
        /// fires a DispatcherTimer; see MacFinderScreenshotTests).
        /// </summary>
        public void TickForTests()
        {
            OnTick(null, EventArgs.Empty);
        }

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            ShowMachine();
            _timer.Start();
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _timer.Stop();

            // No longer seen: stop counting as a watcher, so the machine can stop sampling.
            _panel.Detach();
        }

        /// <summary>Take the newest snapshot, or read the machine when none came for a while.</summary>
        /// <param name="sender">The timer.</param>
        /// <param name="e">Unused.</param>
        private void OnTick(object? sender, EventArgs e)
        {
            object? machine = _host.Engine.CurrentMachine;
            if (!ReferenceEquals(OperatorPanels.Of(machine), _panel.Elements)) ShowMachine();
            if (machine is not IOperatorPanelLiveMachine live) return;
            if (live.PanelValues.TryTake(out OperatorPanelSnapshot snap))
            {
                _panel.Update(snap);
                _frames.RecordFrame();
                _lastSnapshot = DateTime.UtcNow;
                return;
            }

            if ((DateTime.UtcNow - _lastSnapshot).TotalMilliseconds > 500) ReadInLock();
        }

        /// <summary>Run a click's command in the machine lock, then show its answer and the new state.</summary>
        /// <param name="commandLine">The command.</param>
        private void OnCommand(string commandLine)
        {
            long before = _host.ScrollbackCount;
            _host.Engine.Invoke(() => _host.RunCommand(commandLine));
            _status.Text = _host.LastLineSince(before) ?? commandLine;
            ShowMachine();
        }
    }
}
