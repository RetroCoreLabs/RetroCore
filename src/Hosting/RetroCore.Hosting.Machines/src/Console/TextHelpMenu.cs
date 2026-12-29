//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Help;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Shows the help menu (<see cref="HelpMenu"/>) as text, on a terminal or in the command line over the
    /// machine's picture.
    /// </summary>
    /// <remarks>
    /// It takes the lines it needs once and draws in the same lines after every key, with the VT100 codes
    /// "cursor up", "erase line" and "reverse", as the script menus do. What was shown last stays on the
    /// screen when the help is left, so the text of the command can be read while its line is typed.
    /// </remarks>
    public sealed class TextHelpMenu
    {
        private const string Nl = "\r\n";

        // Title, blank line, blank line, the line with the keys.
        private const int OtherLines = 4;

        private readonly TextConsolePrompter.KeyWaiter _waitForKey;
        private readonly TextConsolePrompter.TextPrinter _write;
        private readonly int _width;
        private readonly int _rows;
        private int _top;
        private List<string> _text = new List<string>();

        /// <summary>
        /// Initializes a new instance of the <see cref="TextHelpMenu"/> class.
        /// </summary>
        /// <param name="waitForKey">Waits for the next key.</param>
        /// <param name="write">Prints text.</param>
        /// <param name="columns">The characters in a line of the screen.</param>
        /// <param name="lines">The lines of the screen.</param>
        public TextHelpMenu(TextConsolePrompter.KeyWaiter waitForKey, TextConsolePrompter.TextPrinter write, int columns, int lines)
        {
            _waitForKey = waitForKey ?? throw new ArgumentNullException(nameof(waitForKey));
            _write = write ?? throw new ArgumentNullException(nameof(write));

            // The last column stays empty: some terminals go to the next line when it is written.
            _width = Math.Clamp(columns - 1, 40, 120);
            _rows = Math.Clamp(lines - OtherLines - 2, 5, 20);
        }

        /// <summary>
        /// Shows the menu until it is left.
        /// </summary>
        /// <param name="menu">The menu.</param>
        /// <returns>The command wanted on the command line, or null when the help was only left.</returns>
        public ICommandDescriptor? Run(HelpMenu menu)
        {
            ArgumentNullException.ThrowIfNull(menu);
            NewPage(menu);
            Draw(menu, first: true);
            while (true)
            {
                ConsoleKeyInfo? pressed = _waitForKey(null);
                if (pressed == null)
                {
                    _write(Nl);
                    return null;
                }

                ConsoleKeyInfo key = TextConsolePrompter.ReadArrow(pressed.Value, _waitForKey);
                HelpMenuPage before = menu.Page;
                ICommandDescriptor? shown = menu.Command;
                HelpMenuStep step = Step(menu, key);
                switch (step)
                {
                    case HelpMenuStep.Taken:
                        _write(Nl);
                        return shown;

                    case HelpMenuStep.Closed:
                        _write(Nl);
                        return null;

                    case HelpMenuStep.Changed:
                        if (menu.Page != before) NewPage(menu);
                        Draw(menu, first: false);
                        break;
                }
            }
        }

        private HelpMenuStep Step(HelpMenu menu, ConsoleKeyInfo key)
        {
            if (key.KeyChar >= '0' && key.KeyChar <= '9') return menu.HandleDigit(key.KeyChar - '0');
            if (!TryMap(key, out HelpMenuKey menuKey)) return HelpMenuStep.None;
            HelpMenuStep step = menu.Handle(menuKey, _rows);
            if (step == HelpMenuStep.None && menu.Page == HelpMenuPage.Command) return MoveText(menuKey);
            return step;
        }

        private static bool TryMap(ConsoleKeyInfo key, out HelpMenuKey menuKey)
        {
            menuKey = HelpMenuKey.Close;
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: menuKey = HelpMenuKey.Up; return true;
                case ConsoleKey.DownArrow: menuKey = HelpMenuKey.Down; return true;
                case ConsoleKey.PageUp: menuKey = HelpMenuKey.PageUp; return true;
                case ConsoleKey.PageDown: menuKey = HelpMenuKey.PageDown; return true;
                case ConsoleKey.Home: menuKey = HelpMenuKey.First; return true;
                case ConsoleKey.End: menuKey = HelpMenuKey.Last; return true;
                case ConsoleKey.Enter: menuKey = HelpMenuKey.Enter; return true;
                case ConsoleKey.Escape:
                case ConsoleKey.Backspace: menuKey = HelpMenuKey.Back; return true;
                case TextConsoleSession.SwitchKey: menuKey = HelpMenuKey.Close; return true;
            }

            switch (key.KeyChar)
            {
                case '\r':
                case '\n': menuKey = HelpMenuKey.Enter; return true;
                case '\b':
                case '\u007F': menuKey = HelpMenuKey.Back; return true;
                default: return false;
            }
        }

        private HelpMenuStep MoveText(HelpMenuKey key)
        {
            int before = _top;
            switch (key)
            {
                case HelpMenuKey.Up: _top--; break;
                case HelpMenuKey.Down: _top++; break;
                case HelpMenuKey.PageUp: _top -= _rows; break;
                case HelpMenuKey.PageDown: _top += _rows; break;
                case HelpMenuKey.First: _top = 0; break;
                case HelpMenuKey.Last: _top = _text.Count; break;
            }

            _top = Math.Clamp(_top, 0, Math.Max(0, _text.Count - _rows));
            return _top == before ? HelpMenuStep.None : HelpMenuStep.Changed;
        }

        private void NewPage(HelpMenu menu)
        {
            _top = 0;
            _text = menu.Page == HelpMenuPage.Command ? HelpText.Wrap(menu.Text, _width) : new List<string>();
        }

        private void Draw(HelpMenu menu, bool first)
        {
            StringBuilder to = new StringBuilder();
            if (!first)
            {
                // The cursor is on the last line, the one with the keys.
                to.Append('\r').Append("\u001b[").Append((_rows + OtherLines - 1).ToString(CultureInfo.InvariantCulture)).Append('A');
            }

            int count = menu.Page == HelpMenuPage.Command ? _text.Count : menu.Items.Count;
            if (menu.Page != HelpMenuPage.Command)
            {
                // The marked line is always on the screen.
                if (menu.Selected < _top) _top = menu.Selected;
                if (menu.Selected >= _top + _rows) _top = menu.Selected - _rows + 1;
            }

            string where = count > _rows
                ? "  (" + (_top + 1).ToString(CultureInfo.InvariantCulture) + "-" + Math.Min(count, _top + _rows).ToString(CultureInfo.InvariantCulture)
                    + " of " + count.ToString(CultureInfo.InvariantCulture) + ")"
                : string.Empty;
            Line(to, Fit(menu.Title, _width - where.Length) + where, false);
            Line(to, string.Empty, false);
            int nameWidth = NameWidth(menu);
            for (int i = 0; i < _rows; i++)
            {
                int at = _top + i;
                if (at >= count) Line(to, string.Empty, false);
                else if (menu.Page == HelpMenuPage.Command) Line(to, _text[at], false);
                else Line(to, ItemLine(menu.Items[at], menu.Page, nameWidth), at == menu.Selected);
            }

            Line(to, string.Empty, false);
            to.Append("\u001b[2K").Append(Fit(menu.Keys, _width));
            _write(to.ToString());
        }

        private static void Line(StringBuilder to, string text, bool marked)
        {
            to.Append("\u001b[2K");
            if (marked) to.Append("\u001b[7m");
            to.Append(text);
            if (marked) to.Append("\u001b[0m");
            to.Append(Nl);
        }

        private int NameWidth(HelpMenu menu)
        {
            int widest = 0;
            for (int i = 0; i < menu.Items.Count; i++) widest = Math.Max(widest, menu.Items[i].Text.Length);
            return Math.Min(widest, _width * 2 / 3);
        }

        private string ItemLine(HelpMenuItem item, HelpMenuPage page, int nameWidth)
        {
            string start = item.Number.ToString(CultureInfo.InvariantCulture).PadLeft(4) + "  " + Fit(item.Text, nameWidth).PadRight(nameWidth) + "  ";
            int left = _width - start.Length;
            if (left < 8) return start.TrimEnd();
            return start + (page == HelpMenuPage.Groups ? Fit(item.Note, left) : HelpText.Short(item.Note, left));
        }

        private static string Fit(string text, int width)
        {
            if (text.Length <= width) return text;
            return width <= 3 ? text.Substring(0, Math.Max(0, width)) : text.Substring(0, width - 3) + "...";
        }
    }
}
