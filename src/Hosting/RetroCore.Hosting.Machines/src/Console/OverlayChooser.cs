//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.Input;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Asks a script question in a window's command line (retrocore-cli's cli> overlay), key by key,
    /// as the old RetroCore menu did on its console.
    /// </summary>
    /// <remarks>
    /// The question is asked from a thread other than the window's (a typed command or a script runs
    /// on its own thread; the MCP port has its own). While it waits, the window thread hands it the
    /// keys pressed (<see cref="TryKey"/> for arrows, Enter, Esc and Backspace, <see cref="TryText"/>
    /// for the characters typed), so the arrows move the menu's highlight and a choice's key takes
    /// it. <see cref="TextConsolePrompter"/> does the asking and draws the menu with VT100 codes
    /// (cursor up, erase line); this class keeps the lines it drew and puts them in the command
    /// line's text, changing the lines already shown when the menu is drawn again.
    /// </remarks>
    public sealed class OverlayChooser
    {
        // ── Fields ──

        private readonly OverlayOpener _open;
        private readonly LineAdder _add;
        private readonly LineReplacer _replace;
        private readonly BlockingCollection<ConsoleKeyInfo> _keys = new BlockingCollection<ConsoleKeyInfo>();

        // The lines of the question being asked, as drawn so far; the row the drawing is on; how
        // many of the lines are already in the command line's text.
        private readonly List<string> _block = new List<string>();
        private readonly List<bool> _reverse = new List<bool>();
        private readonly StringBuilder _escape = new StringBuilder();
        private readonly object _drawLock = new object();
        private int _row;
        private int _shown;
        private volatile bool _waiting;
        // True as long as the help menu is shown, also between two keys.
        private volatile bool _helpShown;

        // ── Delegates ──

        /// <summary>
        /// Opens the window's command line, so the person sees the question and types there.
        /// </summary>
        public delegate void OverlayOpener();

        /// <summary>
        /// Adds a line at the end of the command line's text.
        /// </summary>
        /// <param name="text">
        /// The line.
        /// </param>
        /// <param name="highlighted">
        /// True for the highlighted line of a menu (drawn in reverse).
        /// </param>
        public delegate void LineAdder(string text, bool highlighted);

        /// <summary>
        /// Changes a line already in the command line's text.
        /// </summary>
        /// <param name="linesFromEnd">
        /// Which line: 0 is the last.
        /// </param>
        /// <param name="text">
        /// Its new text.
        /// </param>
        /// <param name="highlighted">
        /// True for the highlighted line of a menu (drawn in reverse).
        /// </param>
        public delegate void LineReplacer(int linesFromEnd, string text, bool highlighted);

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="OverlayChooser"/> class.
        /// </summary>
        /// <param name="open">
        /// Opens the command line.
        /// </param>
        /// <param name="add">
        /// Adds a line to the command line's text.
        /// </param>
        /// <param name="replace">
        /// Changes a line already in the command line's text.
        /// </param>
        public OverlayChooser(OverlayOpener open, LineAdder add, LineReplacer replace)
        {
            _open = open ?? throw new ArgumentNullException(nameof(open));
            _add = add ?? throw new ArgumentNullException(nameof(add));
            _replace = replace ?? throw new ArgumentNullException(nameof(replace));
            Prompter = new Asker(this, new TextConsolePrompter(WaitForKey, Write));
        }

        // ── Properties ──

        /// <summary>
        /// Gets the chooser to hand the script runner.
        /// </summary>
        public ICommandPrompter Prompter { get; }

        /// <summary>
        /// Gets a value indicating whether a question waits for a key now.
        /// </summary>
        public bool Waiting => _waiting;

        // ── Public methods ──

        /// <summary>
        /// Gives a pressed key to the question waiting for it: the arrows, Enter, Esc and Backspace.
        /// </summary>
        /// <param name="key">
        /// The key pressed.
        /// </param>
        /// <returns>
        /// True when a question was waiting (it takes every key then, so none reaches the command
        /// line or the machine); false when no question waits.
        /// </returns>
        public bool TryKey(HostKey key)
        {
            if (!_waiting && !_helpShown) return false;
            switch (key)
            {
                case HostKey.Up: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.UpArrow, false, false, false)); break;
                case HostKey.Down: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false)); break;
                case HostKey.Return: _keys.Add(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false)); break;
                case HostKey.Escape: _keys.Add(new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, false, false, false)); break;
                case HostKey.Back: _keys.Add(new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false)); break;
                case HostKey.PageUp: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.PageUp, false, false, false)); break;
                case HostKey.PageDown: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.PageDown, false, false, false)); break;
                case HostKey.Home: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.Home, false, false, false)); break;
                case HostKey.End: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.End, false, false, false)); break;
                case HostKey.F12: _keys.Add(new ConsoleKeyInfo('\0', ConsoleKey.F12, false, false, false)); break;
            }

            return true;
        }

        /// <summary>
        /// Gives the characters typed to the question waiting for them.
        /// </summary>
        /// <param name="text">
        /// The characters typed.
        /// </param>
        /// <returns>
        /// True when a question was waiting and took them; false when no question waits.
        /// </returns>
        public bool TryText(string text)
        {
            if (!_waiting && !_helpShown) return false;
            string typed = text ?? string.Empty;
            for (int i = 0; i < typed.Length; i++) _keys.Add(new ConsoleKeyInfo(typed[i], (ConsoleKey)0, false, false, false));
            return true;
        }

        /// <summary>
        /// Shows the help menu in the command line's text until it is left.
        /// </summary>
        /// <param name="menu">
        /// The menu.
        /// </param>
        /// <param name="columns">
        /// The characters in a line of the window.
        /// </param>
        /// <param name="lines">
        /// The lines of the window.
        /// </param>
        /// <returns>
        /// The command wanted on the command line, or null.
        /// </returns>
        public ICommandDescriptor? ShowHelp(RetroCore.Commands.Help.HelpMenu menu, int columns, int lines)
        {
            StartQuestion();
            _helpShown = true;
            try
            {
                return new TextHelpMenu(WaitForKey, Write, columns, lines).Run(menu);
            }
            finally
            {
                _helpShown = false;
            }
        }

        // ── Private methods ──

        private ConsoleKeyInfo? WaitForKey(TimeSpan? timeout)
        {
            _open();
            _waiting = true;
            try
            {
                return _keys.TryTake(out ConsoleKeyInfo key, timeout ?? Timeout.InfiniteTimeSpan) ? key : null;
            }
            finally
            {
                _waiting = false;
            }
        }

        // The asker's text: plain characters go on the current row; a line end goes to the next row;
        // ESC [ n A goes n rows up and ESC [ 2 K empties the row (how the menu is drawn again in
        // place); ESC [ 7 m marks the row as the highlighted one (drawn in reverse), ESC [ 0 m ends it.
        private void Write(string text)
        {
            lock (_drawLock)
            {
                if (_block.Count == 0) AddRow();
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (_escape.Length > 0)
                    {
                        _escape.Append(c);
                        if (char.IsLetter(c)) RunEscape();
                        continue;
                    }

                    switch (c)
                    {
                        case '\u001b':
                            _escape.Append(c);
                            break;
                        case '\r':
                            break;
                        case '\n':
                            _row++;
                            if (_row == _block.Count) AddRow();
                            break;
                        case '\b':
                            if (_block[_row].Length > 0) _block[_row] = _block[_row].Substring(0, _block[_row].Length - 1);
                            break;
                        default:
                            _block[_row] += c;
                            break;
                    }
                }

                Show();
            }
        }

        private void RunEscape()
        {
            string code = _escape.ToString();
            _escape.Clear();
            char final = code[code.Length - 1];
            if (final == 'A')
            {
                int n = 1;
                if (code.Length > 3) int.TryParse(code.AsSpan(2, code.Length - 3), out n);
                _row = _row - n < 0 ? 0 : _row - n;
            }
            else if (final == 'K')
            {
                _block[_row] = string.Empty;
                _reverse[_row] = false;
            }
            else if (final == 'm' && code == "\u001b[7m")
            {
                _reverse[_row] = true;
            }
        }

        // The block into the command line's text: lines already there are changed, new ones added.
        // The empty row the cursor sits on after the last line end is not shown until it gets text.
        private void Show()
        {
            int count = _block.Count;
            if (_row == count - 1 && _block[count - 1].Length == 0) count--;
            for (int i = 0; i < count; i++)
            {
                if (i < _shown) _replace(_shown - 1 - i, _block[i], _reverse[i]);
                else _add(_block[i], _reverse[i]);
            }

            if (count > _shown) _shown = count;
        }

        private void AddRow()
        {
            _block.Add(string.Empty);
            _reverse.Add(false);
        }

        // A new question: its lines go below everything shown before.
        private void StartQuestion()
        {
            lock (_drawLock)
            {
                _block.Clear();
                _reverse.Clear();
                _escape.Clear();
                _row = 0;
                _shown = 0;
            }
        }

        // ── Nested types ──

        // The asker, starting a fresh block of lines for each question.
        private sealed class Asker : ICommandPrompter
        {
            private readonly OverlayChooser _owner;
            private readonly TextConsolePrompter _inner;

            public Asker(OverlayChooser owner, TextConsolePrompter inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
            {
                _owner.StartQuestion();
                return _inner.Prompt(parameter, ctx);
            }

            public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
            {
                _owner.StartQuestion();
                return _inner.Choose(title, options, defaultIndex, timeout);
            }

            public int? ChooseWithValueLines(string title, IReadOnlyList<string> options, IReadOnlyList<bool> cycling, int defaultIndex, TimeSpan? timeout)
            {
                _owner.StartQuestion();
                return _inner.ChooseWithValueLines(title, options, cycling, defaultIndex, timeout);
            }

            public bool Confirm(string question, bool defaultAnswer)
            {
                _owner.StartQuestion();
                return _inner.Confirm(question, defaultAnswer);
            }
        }
    }
}
