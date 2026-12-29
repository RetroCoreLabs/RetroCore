//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Receives a command line typed in the console.
    /// </summary>
    /// <param name="commandLine">
    /// The command text entered (without the trailing newline).
    /// </param>
    public delegate void ConsoleCommandEntered(string commandLine);

    /// <summary>
    /// Returns completion candidates for the word at the caret.
    /// </summary>
    /// <param name="text">
    /// The current input text.
    /// </param>
    /// <param name="caret">
    /// The caret position within <paramref name="text"/>.
    /// </param>
    /// <returns>
    /// The full-token completion candidates.
    /// </returns>
    public delegate IReadOnlyList<string> ConsoleCompleter(string text, int caret);

    /// <summary>
    /// A simple command console: a read-only scrollback above a single-line input.
    /// </summary>
    /// <remarks>
    /// Output (including command echoes and errors) is appended through <see cref="AppendLine"/>;
    /// the shell feeds it from the same command output sink the menus use. Pressing Enter raises
    /// <see cref="CommandEntered"/> so the shell can run the line through the one shared command
    /// dispatcher — there is no second command path. Up / Down recall history. Because the input is
    /// a text box, the main window's focus guard routes keystrokes here (not to the machine) while
    /// it is focused.
    /// </remarks>
    public sealed class ConsoleControl : UserControl
    {
        /// <summary>Maximum scrollback characters kept before trimming from the top.</summary>
        private const int MaxScrollback = 40_000;

        /// <summary>Monospace font stack for the console.</summary>
        private static readonly FontFamily Mono = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace");

        /// <summary>Read-only scrollback text box.</summary>
        private readonly TextBox _output;

        /// <summary>Single-line command input.</summary>
        private readonly TextBox _input;

        /// <summary>Entered command history for Up / Down recall.</summary>
        private readonly List<string> _history = new List<string>();

        /// <summary>Current index into <see cref="_history"/> while recalling, or the count when not.</summary>
        private int _historyIndex;

        /// <summary>Candidates being cycled by repeated Tab, or <c>null</c> when not cycling.</summary>
        private List<string>? _cycleItems;

        /// <summary>Current index into <see cref="_cycleItems"/>.</summary>
        private int _cycleIndex;

        /// <summary>Token start column of the word being cycled.</summary>
        private int _cycleStart;

        /// <summary>The input text produced by the last cycle insert (to detect continuation).</summary>
        private string? _cycleText;

        /// <summary>
        /// Raised when the user submits a command line with Enter.
        /// </summary>
        public event ConsoleCommandEntered? CommandEntered;

        /// <summary>
        /// Supplies Tab completion candidates, or <c>null</c> to disable completion.
        /// </summary>
        public ConsoleCompleter? Completer;

        /// <summary>
        /// Initializes the console control.
        /// </summary>
        public ConsoleControl()
        {
            _output = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = Mono,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top,
                // Leave room at the right / bottom so the scrollbars do not cover the text.
                Padding = new Avalonia.Thickness(6, 6, 18, 22),
            };
            ScrollViewer.SetVerticalScrollBarVisibility(_output, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(_output, ScrollBarVisibility.Auto);

            _input = new TextBox
            {
                FontFamily = Mono,
                FontSize = 12,
                PlaceholderText = "type a command (e.g. machine.list, machine.mount floppy disk.dsk) …",
            };
            _input.KeyDown += OnInputKeyDown;

            DockPanel dock = new DockPanel();
            // Fully qualify the Dock enum — the Dock.Avalonia package also defines a 'Dock' namespace.
            DockPanel.SetDock(_input, Avalonia.Controls.Dock.Bottom);
            dock.Children.Add(_input);
            dock.Children.Add(_output);
            Content = dock;
        }

        /// <summary>
        /// Appends a line to the scrollback.
        /// </summary>
        /// <param name="line">
        /// The line text.
        /// </param>
        /// <param name="isError">
        /// Whether the line is an error (prefixed for visibility).
        /// </param>
        public void AppendLine(string line, bool isError)
        {
            string text = _output.Text ?? string.Empty;
            StringBuilder builder = new StringBuilder(text.Length + line.Length + 4);
            builder.Append(text);
            if (text.Length > 0)
            {
                builder.Append('\n');
            }

            builder.Append(isError ? "! " : string.Empty);
            builder.Append(line);

            string combined = builder.ToString();
            if (combined.Length > MaxScrollback)
            {
                combined = combined.Substring(combined.Length - MaxScrollback);
            }

            _output.Text = combined;
            _output.CaretIndex = combined.Length;
        }

        /// <summary>
        /// Gets what stands on the command line now.
        /// </summary>
        public string InputText => _input.Text ?? string.Empty;

        /// <summary>
        /// Puts a text on the command line, with the cursor after it, and focuses it.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        public void SetInput(string text)
        {
            _input.Text = text;
            _input.CaretIndex = text.Length;
            FocusInput();
        }

        /// <summary>
        /// Focuses the command input.
        /// </summary>
        public void FocusInput()
        {
            if (_input.Focus()) return;

            // The panel was opened just now and is not on the screen yet, so it cannot have the focus.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _input.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Handles Enter (submit) and Up / Down (history) in the input box.
        /// </summary>
        /// <param name="sender">
        /// The input text box.
        /// </param>
        /// <param name="e">
        /// Key event data.
        /// </param>
        private void OnInputKeyDown(object? sender, KeyEventArgs e)
        {
            // Any key other than Tab breaks an in-progress completion cycle.
            if (e.Key != Key.Tab)
            {
                EndCycle();
            }

            switch (e.Key)
            {
                case Key.Enter:
                    Submit();
                    e.Handled = true;
                    break;

                case Key.Up:
                    RecallHistory(-1);
                    e.Handled = true;
                    break;

                case Key.Down:
                    RecallHistory(1);
                    e.Handled = true;
                    break;

                case Key.Tab:
                    // Handle here and mark handled so the TextBox does not move focus or insert a tab.
                    Complete();
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>
        /// Completes the word at the caret using the supplied completer, mirroring the SDL host.
        /// </summary>
        /// <remarks>
        /// A single candidate replaces the partial token; several candidates extend to their
        /// longest common prefix, and if they already diverge at the caret the candidates are
        /// listed in the scrollback.
        /// </remarks>
        private void Complete()
        {
            // Continuing an active cycle: advance to the next candidate without re-listing.
            if (_cycleItems != null && string.Equals(_input.Text, _cycleText, System.StringComparison.Ordinal))
            {
                _cycleIndex = (_cycleIndex + 1) % _cycleItems.Count;
                ApplyCycle();
                return;
            }

            ConsoleCompleter? completer = Completer;
            if (completer == null)
            {
                return;
            }

            string text = _input.Text ?? string.Empty;
            int caret = _input.CaretIndex;
            IReadOnlyList<string> items = completer(text, caret);
            if (items == null || items.Count == 0)
            {
                return;
            }

            // Find the start of the partial token under the caret (back to a space / tab).
            int start = caret;
            while (start > 0 && text[start - 1] != ' ' && text[start - 1] != '\t')
            {
                start--;
            }

            int partialLen = caret - start;

            if (items.Count == 1)
            {
                ReplaceToken(text, start, partialLen, items[0]);
                EndCycle();
                return;
            }

            string prefix = LongestCommonPrefix(items);
            if (prefix.Length > partialLen)
            {
                ReplaceToken(text, start, partialLen, prefix);
                EndCycle();
                return;
            }

            // Candidates diverge at the caret: list them (wrapped into columns) and begin cycling
            // through them so repeated Tab fills each in turn instead of re-listing.
            AppendColumns(items);
            _cycleItems = new List<string>(items);
            _cycleIndex = 0;
            _cycleStart = start;
            ReplaceToken(text, start, partialLen, items[0]);
            _cycleText = _input.Text;
        }

        /// <summary>
        /// Replaces the cycled token with the current candidate.
        /// </summary>
        private void ApplyCycle()
        {
            if (_cycleItems == null)
            {
                return;
            }

            string text = _input.Text ?? string.Empty;
            int end = _input.CaretIndex;
            int len = end - _cycleStart;
            if (len < 0)
            {
                len = 0;
            }

            ReplaceToken(text, _cycleStart, len, _cycleItems[_cycleIndex]);
            _cycleText = _input.Text;
        }

        /// <summary>
        /// Ends any in-progress completion cycle.
        /// </summary>
        private void EndCycle()
        {
            _cycleItems = null;
            _cycleText = null;
        }

        /// <summary>
        /// Appends the candidates laid out in columns, wrapping to multiple lines.
        /// </summary>
        /// <param name="items">
        /// The completion candidates.
        /// </param>
        private void AppendColumns(IReadOnlyList<string> items)
        {
            // Target a comfortable text width; lay candidates out row-major in equal-width columns.
            const int TargetWidth = 100;
            int widest = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Length > widest)
                {
                    widest = items[i].Length;
                }
            }

            int columnWidth = widest + 2;
            int columns = TargetWidth / columnWidth;
            if (columns < 1)
            {
                columns = 1;
            }

            StringBuilder line = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                line.Append(items[i]);
                bool endOfRow = (i % columns) == columns - 1 || i == items.Count - 1;
                if (endOfRow)
                {
                    AppendLine(line.ToString(), false);
                    line.Clear();
                }
                else
                {
                    int pad = columnWidth - items[i].Length;
                    for (int p = 0; p < pad; p++)
                    {
                        line.Append(' ');
                    }
                }
            }
        }

        /// <summary>
        /// Replaces the partial token in the input with the completion and moves the caret.
        /// </summary>
        /// <param name="text">
        /// The current input text.
        /// </param>
        /// <param name="start">
        /// Start index of the partial token.
        /// </param>
        /// <param name="partialLen">
        /// Length of the partial token.
        /// </param>
        /// <param name="replacement">
        /// The completion text.
        /// </param>
        private void ReplaceToken(string text, int start, int partialLen, string replacement)
        {
            string updated = text.Remove(start, partialLen).Insert(start, replacement);
            _input.Text = updated;
            _input.CaretIndex = start + replacement.Length;
        }

        /// <summary>
        /// Returns the case-insensitive longest common prefix of the candidates.
        /// </summary>
        /// <param name="items">
        /// The completion candidates.
        /// </param>
        /// <returns>
        /// The longest common prefix.
        /// </returns>
        private static string LongestCommonPrefix(IReadOnlyList<string> items)
        {
            string first = items[0] ?? string.Empty;
            int len = first.Length;
            for (int i = 1; i < items.Count; i++)
            {
                string s = items[i] ?? string.Empty;
                int k = 0;
                while (k < len && k < s.Length && char.ToLowerInvariant(first[k]) == char.ToLowerInvariant(s[k]))
                {
                    k++;
                }

                len = k;
                if (len == 0)
                {
                    return string.Empty;
                }
            }

            return first.Substring(0, len);
        }

        /// <summary>
        /// Submits the current input as a command.
        /// </summary>
        private void Submit()
        {
            string line = _input.Text ?? string.Empty;
            if (line.Length == 0)
            {
                return;
            }

            AppendLine("> " + line, false);
            _history.Add(line);
            _historyIndex = _history.Count;
            _input.Text = string.Empty;

            CommandEntered?.Invoke(line);
        }

        /// <summary>
        /// Recalls a previous or next history entry into the input box.
        /// </summary>
        /// <param name="direction">
        /// -1 for the previous entry, +1 for the next.
        /// </param>
        private void RecallHistory(int direction)
        {
            if (_history.Count == 0)
            {
                return;
            }

            int index = _historyIndex + direction;
            if (index < 0)
            {
                index = 0;
            }

            if (index >= _history.Count)
            {
                // Past the newest entry — clear the input.
                _historyIndex = _history.Count;
                _input.Text = string.Empty;
                return;
            }

            _historyIndex = index;
            _input.Text = _history[index];
            _input.CaretIndex = _input.Text.Length;
        }
    }
}
