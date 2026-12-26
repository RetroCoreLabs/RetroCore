//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Logging;
using RetroCore.Desktop.Controls;
using RetroCore.Logging.Nats;
using EmuLogger = RetroCore.Common.Logger;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows the emulator's log messages — the debug / warning / error stream every machine, chip
    /// and controller writes to.
    /// </summary>
    /// <remarks>
    /// <para>Ported from the log window in the old <c>Emulated.UI.Avalon</c> front end, but built on
    /// the shared <see cref="LoggerLogBridge"/> rather than a UI-private log service, so a second
    /// front end gets the same window for the cost of its own layout.</para>
    /// <para>Opening the window replays the bridge's history ring first, so the boot messages are
    /// there even though the machine started long before anyone thought to look. It then follows
    /// live. Filtering re-reads the ring rather than hiding rows, so a filter can reveal older
    /// entries as well as hide newer ones.</para>
    /// </remarks>
    public sealed class LogWindow : Window
    {
        /// <summary>
        /// How many rows the list holds. Well under the bridge's own ring so a filter change can
        /// always be answered from history, and low enough that the list stays responsive.
        /// </summary>
        private const int MaxRows = 5000;

        /// <summary>
        /// The most detailed level the window collects while it is open, whatever filter is shown.
        /// More detailed levels (CPU, Opcodes) are collected only while picked.
        /// </summary>
        private const LogLevel CollectLevel = LogLevel.Machine;

        private readonly LoggerLogBridge _bridge;
        /// <summary>
        /// Rows currently shown. NOT readonly: a filter change replaces the whole collection in one
        /// go rather than clearing and re-adding thousands of items, which would raise one change
        /// notification per row on every keystroke in the search box.
        /// </summary>
        private ObservableCollection<LogRow> _rows = new ObservableCollection<LogRow>();

        private readonly ListBox _list;
        private readonly ComboBox _levelBox;
        private readonly TextBox _searchBox;
        private readonly CheckBox _follow;
        private readonly TextBlock _status;
        private readonly CheckBox _toConsole;
        private readonly CheckBox _toFile;
        private readonly CheckBox _toNats;
        private readonly TextBlock _outputStatus;
        private readonly DispatcherTimer _outputTimer;

        // True while the tick boxes are being set from the logger, so that does not count as a
        // user change.
        private bool _syncingOutputs;

        private LogLevel _minimum = LogLevel.Information;
        private LogLevel _subscribedLevel = CollectLevel;
        private string _search = string.Empty;
        private bool _subscribed;

        // Lines the logger wrote that the UI thread has not taken in yet, oldest first; a ring of
        // MaxRows, because older ones could not be shown anyway (the bridge keeps the longer
        // history). One posted UI job per line piled up without end when a part logged faster than
        // the window drew: 1,055,713 waiting jobs in a 643 MB heap, 18 GB in the end (2026-12-02).
        private readonly object _pendingGate = new object();
        private readonly LogRingEntry[] _pending = new LogRingEntry[MaxRows];
        private int _pendingStart;
        private int _pendingCount;
        private bool _takePosted;

        // Lines pushed out of the ring before the window could show them; said in the status text.
        private long _notShown;

        /// <summary>Build the window against a log bridge.</summary>
        /// <param name="bridge">The shared bridge whose stream and history this window renders.</param>
        public LogWindow(LoggerLogBridge bridge)
        {
            _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));

            Title = "RetroCore — Log Messages";
            Width = 1000;
            Height = 600;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ThemeBrush("WindowBackgroundBrush", Colors.Black);

            _levelBox = new ComboBox
            {
                Width = 120,
                ItemsSource = new List<string> { "Opcodes", "CPU", "Device", "Machine", "Trace", "Debug", "Information", "Warning", "Error", "Fatal" },
                SelectedIndex = (int)LogLevel.Information,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _levelBox.SelectionChanged += OnLevelChanged;

            _searchBox = new TextBox
            {
                Width = 260,
                PlaceholderText = "filter text…",
                VerticalAlignment = VerticalAlignment.Center,
            };
            _searchBox.TextChanged += OnSearchChanged;

            _follow = new CheckBox
            {
                Content = "Follow",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("PrimaryTextBrush", Colors.White),
            };

            Button clear = new Button { Content = "Clear" };
            clear.Click += (s, e) => ClearAll();

            Button copy = new Button { Content = "Copy all" };
            copy.Click += (s, e) => CopyAll();

            _status = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("SecondaryTextBrush", Colors.Gray),
            };

            StackPanel toolbar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(10, 8, 10, 8),
            };
            toolbar.Children.Add(Label("Level"));
            toolbar.Children.Add(_levelBox);
            toolbar.Children.Add(Label("Search"));
            toolbar.Children.Add(_searchBox);
            toolbar.Children.Add(_follow);
            toolbar.Children.Add(clear);
            toolbar.Children.Add(copy);
            toolbar.Children.Add(_status);

            // Where else the log goes. The window always gets the lines; these add other places,
            // and file and NATS keep running while the window is open.
            _toConsole = OutputBox("Console");
            _toFile = OutputBox("File");
            _toNats = OutputBox("NATS");
            _outputStatus = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("SecondaryTextBrush", Colors.Gray),
            };

            StackPanel outputs = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(10, 0, 10, 8),
            };
            outputs.Children.Add(Label("Also send to"));
            outputs.Children.Add(_toConsole);
            outputs.Children.Add(_toFile);
            outputs.Children.Add(_toNats);
            outputs.Children.Add(_outputStatus);

            // The NATS counters change on the sender thread; a slow poll shows them without
            // touching the logging path.
            _outputTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _outputTimer.Tick += (s, e) => UpdateOutputStatus();

            _list = new ListBox
            {
                ItemsSource = _rows,
                Background = ThemeBrush("PanelBackgroundBrush", Colors.Black),
                Margin = new Thickness(10, 0, 10, 10),
                ItemTemplate = BuildRowTemplate(),
            };

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            root.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            Grid.SetRow(toolbar, 0);
            Grid.SetRow(outputs, 1);
            Grid.SetRow(_list, 2);
            root.Children.Add(toolbar);
            root.Children.Add(outputs);
            root.Children.Add(_list);
            Content = root;

            Opened += OnOpened;
            Closed += OnClosed;
        }

        // ── Lifecycle ───────────────────────────────────────────────────────

        /// <summary>Replay the history, then follow live.</summary>
        /// <param name="sender">Event source.</param>
        /// <param name="e">Event args.</param>
        private void OnOpened(object? sender, EventArgs e)
        {
            // Subscribe at Machine, not at the level shown: the ring must keep collecting everything
            // while the window is open, or raising the filter later would show gaps rather than
            // the entries that were happening all along. CPU and Opcodes are only asked for while
            // picked, because they cost the machine speed.
            _subscribedLevel = SubscribeLevelFor(_minimum);
            _bridge.Subscribe(_subscribedLevel);
            _subscribed = true;
            _bridge.OnEntry += OnBridgeEntry;

            Reload();
            SyncOutputBoxes();
            _outputTimer.Start();
        }

        /// <summary>Stop following and hand the source logger back.</summary>
        /// <param name="sender">Event source.</param>
        /// <param name="e">Event args.</param>
        private void OnClosed(object? sender, EventArgs e)
        {
            _outputTimer.Stop();
            _bridge.OnEntry -= OnBridgeEntry;
            if (_subscribed)
            {
                _bridge.Unsubscribe();
                _subscribed = false;
            }
        }

        // ── Data ────────────────────────────────────────────────────────────

        /// <summary>Rebuild the visible rows from the bridge's history under the current filter.</summary>
        private void Reload()
        {
            // The waiting lines are in the history too; taken in as well they would show twice.
            lock (_pendingGate)
            {
                Array.Clear(_pending);
                _pendingStart = 0;
                _pendingCount = 0;
            }

            LogRingEntry[] history = _bridge.Snapshot(_minimum, _search);

            // Only the tail can be shown; the ring itself keeps the rest.
            int start = history.Length > MaxRows ? history.Length - MaxRows : 0;

            List<LogRow> fresh = new List<LogRow>(history.Length - start);
            for (int i = start; i < history.Length; i++)
            {
                fresh.Add(new LogRow(history[i]));
            }

            // One swap, one notification. Filtering re-reads the whole ring, so this runs on every
            // keystroke in the search box; adding rows one at a time made that visibly stutter.
            _rows = new ObservableCollection<LogRow>(fresh);
            _list.ItemsSource = _rows;

            UpdateStatus();
            ScrollToEnd();
        }

        /// <summary>Take in the lines that arrived since the last time, on the UI thread.</summary>
        /// <remarks>
        /// Few lines are added as rows; as many as the window can show replace the whole list in
        /// one swap, so a flood costs one list notification, not one per line.
        /// </remarks>
        private void TakePending()
        {
            LogRingEntry[] taken;
            lock (_pendingGate)
            {
                _takePosted = false;
                taken = new LogRingEntry[_pendingCount];
                for (int i = 0; i < taken.Length; i++)
                {
                    int at = (_pendingStart + i) % _pending.Length;
                    taken[i] = _pending[at];
                    _pending[at] = default;
                }

                _pendingStart = 0;
                _pendingCount = 0;
            }

            List<LogRow> fresh = new List<LogRow>(taken.Length);
            for (int i = 0; i < taken.Length; i++)
            {
                if (taken[i].Level < _minimum) continue;
                if (_search.Length > 0 && taken[i].Message.IndexOf(_search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                fresh.Add(new LogRow(taken[i]));
            }

            if (fresh.Count == 0)
            {
                UpdateStatus();
                return;
            }

            if (fresh.Count < 100)
            {
                for (int i = 0; i < fresh.Count; i++) _rows.Add(fresh[i]);
                while (_rows.Count > MaxRows) _rows.RemoveAt(0);
            }
            else
            {
                List<LogRow> all = new List<LogRow>(MaxRows);
                int keep = Math.Min(_rows.Count, MaxRows - Math.Min(fresh.Count, MaxRows));
                for (int i = _rows.Count - keep; i < _rows.Count; i++) all.Add(_rows[i]);
                all.AddRange(fresh);
                _rows = new ObservableCollection<LogRow>(all);
                _list.ItemsSource = _rows;
            }

            UpdateStatus();
            ScrollToEnd();
        }

        /// <summary>Append one live entry, if it passes the filter.</summary>
        /// <param name="level">Severity.</param>
        /// <param name="category">Subsystem tag.</param>
        /// <param name="message">Message text.</param>
        /// <param name="at">Capture time.</param>
        private void OnBridgeEntry(LogLevel level, string category, string message, DateTimeOffset at)
        {
            // The logger fires on the emulation thread; touching the collection there would race
            // the UI thread rendering it. One job at most waits, whatever the number of lines;
            // Background, so typing and drawing go first during a flood.
            lock (_pendingGate)
            {
                _pending[(_pendingStart + _pendingCount) % _pending.Length] = new LogRingEntry(level, category, message, at);
                if (_pendingCount < _pending.Length) _pendingCount++;
                else
                {
                    _pendingStart = (_pendingStart + 1) % _pending.Length;
                    _notShown++;
                }

                if (_takePosted) return;
                _takePosted = true;
            }

            Dispatcher.UIThread.Post(TakePending, DispatcherPriority.Background);
        }

        /// <summary>Empty the view and the bridge's history together.</summary>
        private void ClearAll()
        {
            _bridge.ClearHistory();
            lock (_pendingGate)
            {
                Array.Clear(_pending);
                _pendingStart = 0;
                _pendingCount = 0;
                _notShown = 0;
            }

            _rows.Clear();
            UpdateStatus();
        }

        /// <summary>Put every visible line on the clipboard as plain text.</summary>
        private void CopyAll()
        {
            StringBuilder sb = new StringBuilder(_rows.Count * 80);
            for (int i = 0; i < _rows.Count; i++)
            {
                sb.AppendLine(_rows[i].FullText);
            }

            IClipboard? clipboard = Clipboard;
            if (clipboard != null)
            {
                // Fire-and-forget: the clipboard API is async and there is nothing useful to do
                // with the result, but the exception must not escape onto the UI thread.
                _ = clipboard.SetTextAsync(sb.ToString());
            }
        }

        /// <summary>Keep the newest line in view while Follow is ticked.</summary>
        private void ScrollToEnd()
        {
            if (_follow.IsChecked != true) return;
            if (_rows.Count == 0) return;

            _list.ScrollIntoView(_rows.Count - 1);
        }

        /// <summary>Refresh the row-count readout.</summary>
        private void UpdateStatus()
        {
            _status.Text = _rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " shown, " + _bridge.HistoryCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " kept";
            long notShown;
            lock (_pendingGate)
            {
                notShown = _notShown;
            }

            if (notShown > 0)
            {
                _status.Text += ", " + notShown.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " not shown (they came faster than this window draws; the log file gets every line)";
            }
        }

        // ── Log destinations ────────────────────────────────────────────────

        /// <summary>
        /// Set the tick boxes from where the log goes now.
        /// </summary>
        private void SyncOutputBoxes()
        {
            EmuLogger.LogDestination now = LogOutputs.Current();
            _syncingOutputs = true;
            _toConsole.IsChecked = (now & EmuLogger.LogDestination.Console) != 0;
            _toFile.IsChecked = (now & EmuLogger.LogDestination.File) != 0;
            _toNats.IsChecked = (now & EmuLogger.LogDestination.Nats) != 0;
            _syncingOutputs = false;
            UpdateOutputStatus();
        }

        /// <summary>
        /// Send the log where the tick boxes say, and save the choice.
        /// </summary>
        /// <param name="sender">
        /// The tick box.
        /// </param>
        /// <param name="e">
        /// Event args.
        /// </param>
        private void OnOutputChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_syncingOutputs) return;

            // Trace (DebugView) has no box; keep it as it is.
            EmuLogger.LogDestination wanted = LogOutputs.Current() & EmuLogger.LogDestination.Trace;
            if (_toConsole.IsChecked == true) wanted |= EmuLogger.LogDestination.Console;
            if (_toFile.IsChecked == true) wanted |= EmuLogger.LogDestination.File;
            if (_toNats.IsChecked == true) wanted |= EmuLogger.LogDestination.Nats;

            // The saved server and topic are used when NATS is first turned on; a sender already
            // running (perhaps from --nats-server) keeps its own.
            Themes.ThemeManager prefs = Themes.ThemeManager.Instance;
            bool natsRunning = EmuLogger.GetNatsSink() != null;
            LogOutputs.Apply(
                wanted,
                null,
                natsRunning ? null : prefs.NatsServer,
                natsRunning ? null : prefs.NatsSubject);

            prefs.LogTo = EmuLogger.FormatDestinations(wanted);
            // Never under the headless tests: they must not overwrite the real preferences file.
            if (!Hosting.RetroCoreHost.SuppressBackgroundServices) prefs.SavePreferences();
            UpdateOutputStatus();
        }

        /// <summary>
        /// Show the log file and the NATS server, topic and counters.
        /// </summary>
        private void UpdateOutputStatus()
        {
            StringBuilder sb = new StringBuilder();
            if (_toFile.IsChecked == true)
            {
                sb.Append("file ").Append(EmuLogger.GetLogFile());
            }

            if (EmuLogger.GetNatsSink() is NatsLogSink nats)
            {
                if (sb.Length > 0) sb.Append("   ");
                sb.Append(nats.Server).Append(" topic ").Append(nats.Subject)
                  .Append(nats.IsConnected ? ", connected" : ", not connected")
                  .Append(", sent ").Append(nats.Sent.ToString(System.Globalization.CultureInfo.InvariantCulture))
                  .Append(", dropped ").Append(nats.Dropped.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (nats.LastError != null) sb.Append(" - ").Append(nats.LastError);
            }

            _outputStatus.Text = sb.ToString();
        }

        // ── Filter controls ─────────────────────────────────────────────────

        /// <summary>Apply a new minimum level.</summary>
        /// <param name="sender">Event source.</param>
        /// <param name="e">Event args.</param>
        private void OnLevelChanged(object? sender, SelectionChangedEventArgs e)
        {
            int index = _levelBox.SelectedIndex;
            if (index < 0) return;

            _minimum = (LogLevel)index;

            LogLevel wanted = SubscribeLevelFor(_minimum);
            if (_subscribed && wanted != _subscribedLevel)
            {
                _bridge.Unsubscribe();
                _bridge.Subscribe(wanted);
                _subscribedLevel = wanted;
            }

            Reload();
        }

        /// <summary>Apply a new search string.</summary>
        /// <param name="sender">Event source.</param>
        /// <param name="e">Event args.</param>
        private void OnSearchChanged(object? sender, TextChangedEventArgs e)
        {
            _search = _searchBox.Text ?? string.Empty;
            Reload();
        }

        // ── Layout helpers ──────────────────────────────────────────────────

        /// <summary>One row: time, level, category, message.</summary>
        /// <returns>The item template.</returns>
        private static FuncDataTemplate<LogRow> BuildRowTemplate()
        {
            return new FuncDataTemplate<LogRow>((row, _) =>
            {
                StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };

                panel.Children.Add(new TextBlock
                {
                    Text = row?.Time ?? string.Empty,
                    FontFamily = UiParts.MonoFont,
                    Width = 90,
                    Foreground = ThemeBrush("SecondaryTextBrush", Colors.Gray),
                });

                panel.Children.Add(new TextBlock
                {
                    Text = row?.Level ?? string.Empty,
                    FontFamily = UiParts.MonoFont,
                    Width = 62,
                    Foreground = LevelBrush(row),
                });

                panel.Children.Add(new TextBlock
                {
                    Text = row?.Category ?? string.Empty,
                    FontFamily = UiParts.MonoFont,
                    Width = 150,
                    Foreground = ThemeBrush("AccentBrush", Colors.Orange),
                });

                panel.Children.Add(new TextBlock
                {
                    Text = row?.Message ?? string.Empty,
                    FontFamily = UiParts.MonoFont,
                    Foreground = ThemeBrush("PrimaryTextBrush", Colors.White),
                    TextWrapping = TextWrapping.NoWrap,
                });

                return panel;
            });
        }

        /// <summary>Colour a row by severity so errors are findable at a glance.</summary>
        /// <param name="row">The row, possibly null while the template is being probed.</param>
        /// <returns>The brush for that severity.</returns>
        private static IBrush LevelBrush(LogRow? row)
        {
            if (row == null) return ThemeBrush("SecondaryTextBrush", Colors.Gray);

            switch (row.Severity)
            {
                case LogLevel.Fatal: return ThemeBrush("ErrorBrush", Colors.Red);
                case LogLevel.Error: return ThemeBrush("ErrorBrush", Colors.Red);
                case LogLevel.Warning: return ThemeBrush("WarningBrush", Colors.Goldenrod);
                case LogLevel.Information: return ThemeBrush("PrimaryTextBrush", Colors.White);
                default: return ThemeBrush("SecondaryTextBrush", Colors.Gray);
            }
        }

        /// <summary>
        /// The level the window subscribes at for a chosen filter level.
        /// </summary>
        /// <param name="shown">
        /// The level picked in the window.
        /// </param>
        /// <returns>
        /// Machine, or the picked level when it is more detailed than Machine.
        /// </returns>
        private static LogLevel SubscribeLevelFor(LogLevel shown)
        {
            return shown < CollectLevel ? shown : CollectLevel;
        }

        /// <summary>
        /// A tick box for one log destination.
        /// </summary>
        /// <param name="text">
        /// The destination's name.
        /// </param>
        /// <returns>
        /// The tick box, wired to <see cref="OnOutputChanged"/>.
        /// </returns>
        private CheckBox OutputBox(string text)
        {
            CheckBox box = new CheckBox
            {
                Content = text,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("PrimaryTextBrush", Colors.White),
            };
            box.IsCheckedChanged += OnOutputChanged;
            return box;
        }

        /// <summary>A toolbar caption.</summary>
        /// <param name="text">Caption text.</param>
        /// <returns>The label.</returns>
        private static TextBlock Label(string text)
        {
            return new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeBrush("SecondaryTextBrush", Colors.Gray),
            };
        }

        /// <summary>
        /// Look up a theme brush, falling back to a fixed colour.
        /// </summary>
        /// <param name="key">Resource key set by the theme manager.</param>
        /// <param name="fallback">Colour to use when the resource is absent.</param>
        /// <returns>The brush to paint with.</returns>
        /// <remarks>
        /// <para>The fallback matters: this window is built in code, so a missing resource would
        /// otherwise leave a control with a null brush and render it invisible rather than merely
        /// off-theme.</para>
        /// <para>Goes through <see cref="Themes.ThemeBrushes.Get"/>, the one lookup every code-built
        /// window uses, so this window gets the app's shared brush for the key and follows a live
        /// theme change like the rest.</para>
        /// </remarks>
        private static IBrush ThemeBrush(string key, Color fallback)
        {
            return Themes.ThemeBrushes.Get(key, fallback);
        }

        /// <summary>One displayed log line.</summary>
        private sealed class LogRow
        {
            /// <summary>Build a row from a ring entry.</summary>
            /// <param name="entry">The captured entry.</param>
            public LogRow(LogRingEntry entry)
            {
                Time = entry.TimeText;
                Level = entry.LevelText;
                Category = entry.Category;
                Message = entry.Message;
                Severity = entry.Level;
                FullText = entry.ToString();
            }

            /// <summary>Wall-clock time.</summary>
            public string Time { get; }

            /// <summary>Severity as text.</summary>
            public string Level { get; }

            /// <summary>Subsystem tag.</summary>
            public string Category { get; }

            /// <summary>Message body.</summary>
            public string Message { get; }

            /// <summary>Severity, for colouring.</summary>
            public LogLevel Severity { get; }

            /// <summary>The whole line as one string, for copy-to-clipboard.</summary>
            public string FullText { get; }
        }
    }
}
