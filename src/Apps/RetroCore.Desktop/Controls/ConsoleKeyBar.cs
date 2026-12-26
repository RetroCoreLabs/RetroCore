//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The operator keys of one console as a row of buttons: REQUEST, END and CANCEL of an IBM 3215
    /// and the like. Hidden for a console without keys.
    /// </summary>
    /// <remarks>
    /// <para>Used under a console's terminal tab, and only there. A click asks for <c>console.key &lt;port&gt; &lt;key&gt;</c>
    /// (<see cref="CommandRequested"/>), the same command retrocore-cli, scripts and MCP use.</para>
    /// <para>A key that has no effect now is disabled: dimmed, no hover, no hand, its tooltip says
    /// why. <see cref="Refresh"/> brings that up to date.</para>
    /// </remarks>
    public sealed class ConsoleKeyBar : WrapPanel
    {
        /// <summary>The cursor over a key that works now.</summary>
        private static readonly Cursor HandCursor = new Cursor(StandardCursorType.Hand);

        /// <summary>The keys, one per button.</summary>
        private readonly List<OperatorKey> _keys = new List<OperatorKey>();

        /// <summary>The buttons, one per key.</summary>
        private readonly List<Button> _buttons = new List<Button>();

        /// <summary>Raised when a key is clicked, with the command line to run.</summary>
        public event OperatorPanelCommandRequested? CommandRequested;

        /// <summary>Make an empty, hidden bar.</summary>
        public ConsoleKeyBar()
        {
            Orientation = Orientation.Horizontal;
            Margin = new Thickness(6, 3);
            IsVisible = false;
        }

        /// <summary>Gets the number of keys shown.</summary>
        public int KeyCount => _keys.Count;

        /// <summary>Show the keys of a console, or nothing.</summary>
        /// <param name="machine">The machine, or null to empty the bar.</param>
        /// <param name="console">The console, or null.</param>
        /// <param name="label">Text in front of the keys, or null.</param>
        public void Show(object? machine, IMachineConsole? console, string? label)
        {
            Children.Clear();
            _keys.Clear();
            _buttons.Clear();
            IReadOnlyList<OperatorKey> keys = OperatorPanels.ConsoleKeysOf(machine, console);
            IsVisible = keys.Count > 0;
            if (keys.Count == 0) return;
            if (label != null)
            {
                TextBlock text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable("PrimaryTextBrush"));
                Children.Add(text);
            }

            string port = console!.Name;
            for (int i = 0; i < keys.Count; i++)
            {
                OperatorKey key = keys[i];

                // Not focusable: the keyboard stays with the terminal after a click.
                Button b = new Button { Content = key.Label, Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 6, 0), Focusable = false };
                ToolTip.SetShowOnDisabled(b, true);
                b.Click += (_, _) =>
                {
                    OperatorPanelCommandRequested? h = CommandRequested;
                    if (h != null) h("console.key " + port + " " + key.Name);
                };
                _keys.Add(key);
                _buttons.Add(b);
                Children.Add(b);
            }

            Refresh();
        }

        /// <summary>Bring every key's active or inactive look up to date; call from a timer and after a click.</summary>
        public void Refresh()
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                string? why = _keys[i].InactiveReason;
                Button b = _buttons[i];
                string tip = why == null ? _keys[i].Help : "No effect now: " + why;
                if (b.IsEnabled != (why == null)) b.IsEnabled = why == null;
                b.Cursor = why == null ? HandCursor : null;
                if (!string.Equals(ToolTip.GetTip(b) as string, tip, StringComparison.Ordinal)) ToolTip.SetTip(b, tip);
            }
        }

        /// <summary>The button of a key, or null (for tests).</summary>
        /// <param name="name">The key's name.</param>
        /// <returns>The button, or null.</returns>
        public Button? ButtonForTests(string name)
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                if (_keys[i].Name == name) return _buttons[i];
            }

            return null;
        }
    }
}
