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

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Asks script questions (a SHOWMENU menu, a missing parameter, a yes/no) on a text terminal:
    /// prints the question and reads the answer from the keys the person types.
    /// </summary>
    /// <remarks>
    /// The keys come from a <see cref="KeyWaiter"/> and the text goes to a <see cref="TextPrinter"/>,
    /// so the same chooser works on retrocore-cli's no-window terminal (keys from the
    /// <see cref="TextConsoleSession"/> queue) and before that session exists (keys read from the
    /// console itself, for a start script). A menu answers with one key: its number, or its own
    /// key (the text before the first ". "); Enter, a key that names no choice, or the menu's time
    /// running out takes the default, and the terminal is told so. When no key can come any more
    /// (the input ended, the program stops) the menu is cancelled.
    /// </remarks>
    public sealed class TextConsolePrompter : ICommandPrompter
    {
        // ── Fields ──

        // A read of piped input still waiting from an earlier wait that ran out of time: the next
        // wait takes its character instead of starting a second read.
        private static System.Threading.Tasks.Task<int>? s_pendingPipedRead;

        private readonly KeyWaiter _waitForKey;
        private readonly TextPrinter _write;

        // ── Constants ──

        // How often a menu with a time limit looks at the clock (the old menu: every 100 ms).
        private const int TickMs = 100;

        // How long the bytes after a raw ESC may take to count as one arrow key.
        private const int EscapeFollowMs = 50;

        // The escape character that starts a VT100 control sequence.
        private const char Esc = '\u001b';

        // A line end for a terminal.
        private const string Nl = "\r\n";

        // ── Delegates ──

        /// <summary>
        /// Waits for the next key the person types.
        /// </summary>
        /// <param name="timeout">
        /// How long to wait, or null to wait until a key comes.
        /// </param>
        /// <returns>
        /// The key, or null when the time ran out or no key can come any more.
        /// </returns>
        public delegate ConsoleKeyInfo? KeyWaiter(TimeSpan? timeout);

        /// <summary>
        /// Prints text on the terminal; the text carries its own line ends.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        public delegate void TextPrinter(string text);

        // ── Constructors ──

        /// <summary>
        /// Initializes a new instance of the <see cref="TextConsolePrompter"/> class.
        /// </summary>
        /// <param name="waitForKey">
        /// Gives the keys.
        /// </param>
        /// <param name="write">
        /// Prints the questions.
        /// </param>
        public TextConsolePrompter(KeyWaiter waitForKey, TextPrinter write)
        {
            _waitForKey = waitForKey ?? throw new ArgumentNullException(nameof(waitForKey));
            _write = write ?? throw new ArgumentNullException(nameof(write));
        }

        // ── Public methods ──

        /// <summary>
        /// Waits for a key on the program's own console, for a question asked before the no-window
        /// session reads the keys (a start script).
        /// </summary>
        /// <remarks>
        /// A terminal gives keys; piped input (a script, a container) gives characters, CR or LF
        /// being Enter, and its end means no key can come any more. Never call it while the
        /// session's key reader runs: both would read the same input.
        /// </remarks>
        /// <param name="timeout">
        /// How long to wait, or null to wait until a key comes.
        /// </param>
        /// <returns>
        /// The key, or null when the time ran out or the input ended.
        /// </returns>
        public static ConsoleKeyInfo? WaitForConsoleKey(TimeSpan? timeout)
        {
            long deadline = timeout.HasValue ? DateTime.UtcNow.Ticks + timeout.Value.Ticks : long.MaxValue;
            if (System.Console.IsInputRedirected)
            {
                System.Threading.Tasks.Task<int> read = s_pendingPipedRead ?? System.Threading.Tasks.Task.Run(System.Console.In.Read);
                s_pendingPipedRead = null;
                if (timeout.HasValue && !read.Wait(timeout.Value))
                {
                    s_pendingPipedRead = read;
                    return null;
                }

                int c = read.Result;
                if (c < 0) return null;
                char ch = (char)c;
                ConsoleKey key = ch == '\r' || ch == '\n' ? ConsoleKey.Enter : (ConsoleKey)0;
                return new ConsoleKeyInfo(ch, key, false, false, false);
            }

            while (!System.Console.KeyAvailable)
            {
                if (DateTime.UtcNow.Ticks >= deadline) return null;
                System.Threading.Thread.Sleep(TextConsoleSession.ChooserPollMs);
            }

            return System.Console.ReadKey(intercept: true);
        }

        /// <summary>
        /// Asks for a parameter value as a line of text; an empty line takes the default.
        /// </summary>
        /// <param name="parameter">
        /// The parameter asked for.
        /// </param>
        /// <param name="ctx">
        /// The command context (not used).
        /// </param>
        /// <returns>
        /// The text typed, the default for an empty line, or null when no key can come any more.
        /// </returns>
        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
        {
            if (parameter == null) throw new ArgumentNullException(nameof(parameter));
            string defaultText = parameter.DefaultValue == null ? string.Empty : parameter.DefaultValue.ToString() ?? string.Empty;
            _write(parameter.Name
                + (string.IsNullOrEmpty(parameter.Description) ? string.Empty : " (" + parameter.Description + ")")
                + (defaultText.Length > 0 ? " [" + defaultText + "]" : string.Empty)
                + ": ");
            string? line = ReadLine();
            if (line == null) return null;
            if (line.Trim().Length == 0) return parameter.DefaultValue;
            return line;
        }

        /// <summary>
        /// Shows a menu and reads one key for the choice.
        /// </summary>
        /// <param name="title">
        /// The menu's title.
        /// </param>
        /// <param name="options">
        /// The choices in order, each as "key. description".
        /// </param>
        /// <param name="defaultIndex">
        /// The choice taken on Enter, on a key that names no choice, and when the time runs out.
        /// </param>
        /// <param name="timeout">
        /// How long to wait, or null to wait for a key.
        /// </param>
        /// <returns>
        /// The chosen index, or null when there are no choices or no key can come any more.
        /// </returns>
        public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
        {
            return ChooseWithValueLines(title, options, Array.Empty<bool>(), defaultIndex, timeout);
        }

        /// <summary>
        /// Shows a menu in which Space steps a value line, and waits for a choice.
        /// </summary>
        /// <param name="title">
        /// The menu title.
        /// </param>
        /// <param name="options">
        /// The choices, each "K. caption" or a plain caption.
        /// </param>
        /// <param name="cycling">
        /// For each choice, true when it is a value line.
        /// </param>
        /// <param name="defaultIndex">
        /// The line highlighted first.
        /// </param>
        /// <param name="timeout">
        /// How long to wait, or null to wait for a key.
        /// </param>
        /// <returns>
        /// The chosen index, or null when there are no choices or no key can come any more.
        /// </returns>
        public int? ChooseWithValueLines(string title, IReadOnlyList<string> options, IReadOnlyList<bool> cycling, int defaultIndex, TimeSpan? timeout)
        {
            if (options == null || options.Count == 0) return null;
            string[] keys = new string[options.Count];
            string[] captions = new string[options.Count];
            for (int i = 0; i < options.Count; i++)
            {
                SplitOption(options[i], i, out keys[i], out captions[i]);
            }

            int seconds = timeout.HasValue ? (int)Math.Ceiling(timeout.Value.TotalSeconds) : 0;
            MenuNavigator nav = new MenuNavigator(keys, cycling, defaultIndex, seconds);
            DrawMenu(title, keys, captions, nav, first: true);
            int shownSeconds = nav.SecondsLeft;

            while (true)
            {
                DateTime before = DateTime.UtcNow;
                ConsoleKeyInfo? key = _waitForKey(nav.HasTimeout ? TimeSpan.FromMilliseconds(TickMs) : (TimeSpan?)null);
                TimeSpan waited = DateTime.UtcNow - before;
                if (key == null)
                {
                    // No key. Without a time limit the wait only ends when no key can come any more:
                    // the menu is left. With one, a wait that ended at once also means the input has
                    // ended, and the highlighted choice is taken; otherwise the time counts down.
                    if (!nav.HasTimeout)
                    {
                        _write("(no input: menu left)" + Nl);
                        return null;
                    }

                    if (waited.TotalMilliseconds < TickMs / 2)
                    {
                        _write("(no input: " + keys[nav.Selected] + ")" + Nl);
                        return nav.Selected;
                    }

                    nav.Tick(waited);
                    if (nav.TimedOut)
                    {
                        _write(Nl);
                        return nav.Selected;
                    }

                    if (nav.SecondsLeft != shownSeconds)
                    {
                        shownSeconds = nav.SecondsLeft;
                        DrawMenu(title, keys, captions, nav, first: false);
                    }

                    continue;
                }

                switch (nav.HandleKey(ReadArrow(key.Value, _waitForKey)))
                {
                    case MenuStep.Chosen:
                        DrawMenu(title, keys, captions, nav, first: false);
                        _write(Nl);
                        return nav.Selected;

                    case MenuStep.Back:
                        _write(Nl);
                        return null;

                    default:
                        shownSeconds = nav.SecondsLeft;
                        DrawMenu(title, keys, captions, nav, first: false);
                        break;
                }
            }
        }

        /// <summary>
        /// Asks a yes/no question; an empty line or another answer takes the default.
        /// </summary>
        /// <param name="question">
        /// The question.
        /// </param>
        /// <param name="defaultAnswer">
        /// The answer for an empty line, and when no key can come any more.
        /// </param>
        /// <returns>
        /// The answer.
        /// </returns>
        public bool Confirm(string question, bool defaultAnswer)
        {
            _write((question ?? string.Empty) + (defaultAnswer ? " [Y/n] " : " [y/N] "));
            string? line = ReadLine();
            if (line == null) return defaultAnswer;
            string answer = line.Trim();
            if (answer.Length == 0) return defaultAnswer;
            char first = char.ToLowerInvariant(answer[0]);
            if (first == 'y') return true;
            if (first == 'n') return false;
            return defaultAnswer;
        }

        // ── Private methods ──

        // A raw ESC character (piped input or a telnet terminal, where nothing turned the bytes into
        // a key) may start a VT100 arrow: ESC [ A is up, ESC [ B down. The two bytes after it come
        // at once; when they do not, it was the Esc key itself.
        internal static ConsoleKeyInfo ReadArrow(ConsoleKeyInfo key, KeyWaiter waitForKey)
        {
            if (key.Key != (ConsoleKey)0 || key.KeyChar != Esc) return key;
            ConsoleKeyInfo? bracket = waitForKey(TimeSpan.FromMilliseconds(EscapeFollowMs));
            if (bracket == null || bracket.Value.KeyChar != '[') return new ConsoleKeyInfo(Esc, ConsoleKey.Escape, false, false, false);
            ConsoleKeyInfo? final = waitForKey(TimeSpan.FromMilliseconds(EscapeFollowMs));
            if (final == null) return new ConsoleKeyInfo(Esc, ConsoleKey.Escape, false, false, false);
            switch (final.Value.KeyChar)
            {
                case 'A': return new ConsoleKeyInfo('\0', ConsoleKey.UpArrow, false, false, false);
                case 'B': return new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, false, false, false);
                default: return new ConsoleKeyInfo('\0', (ConsoleKey)0, false, false, false);
            }
        }

        // A choice "K. caption" split into its key and caption; with no key, its number is the key.
        private static void SplitOption(string option, int index, out string key, out string caption)
        {
            string text = option ?? string.Empty;
            int dot = text.IndexOf(". ", StringComparison.Ordinal);
            if (dot > 0)
            {
                key = text.Substring(0, dot);
                caption = text.Substring(dot + 2);
                return;
            }

            key = (index + 1).ToString(CultureInfo.InvariantCulture);
            caption = text;
        }

        // Draws the menu as the old RetroCore menu did: the title, an underline, a blank line, one
        // line per choice ("   K  caption", the highlighted one " > K  caption" in reverse video),
        // a blank line and the time left. Drawn again in place: the cursor goes back up over the
        // lines drawn before (VT100 cursor-up and erase-line, which a telnet terminal and the
        // Windows console both read).
        private void DrawMenu(string title, string[] keys, string[] captions, MenuNavigator nav, bool first)
        {
            StringBuilder text = new StringBuilder();
            // Drawn again from the first choice: the cursor is on the last line (the time left), so
            // up over the blank line and the choices.
            int lines = keys.Length + 1;
            if (first)
            {
                text.Append(Nl);
                if (!string.IsNullOrEmpty(title)) text.Append(title).Append(Nl).Append('=', title.Length).Append(Nl);
                text.Append(Nl);
            }
            else
            {
                text.Append('\r').Append(Esc).Append('[').Append(lines.ToString(CultureInfo.InvariantCulture)).Append('A');
            }

            for (int i = 0; i < keys.Length; i++)
            {
                text.Append(Esc).Append("[2K");
                if (i == nav.Selected) text.Append(Esc).Append("[7m").Append(" > ");
                else text.Append("   ");
                text.Append(keys[i]).Append("  ").Append(captions[i]);
                if (i == nav.Selected) text.Append(Esc).Append("[0m");
                text.Append(Nl);
            }

            text.Append(Esc).Append("[2K").Append(Nl);
            text.Append(Esc).Append("[2K");
            text.Append(nav.HasTimeout
                ? "Timeout in " + nav.SecondsLeft.ToString(CultureInfo.InvariantCulture) + "s  (arrows, key, Enter; Esc = back)"
                : "Arrows, key, Enter; Esc = back");
            _write(text.ToString());
        }

        // A line typed key by key, echoed, with Backspace; null when no key can come any more.
        private string? ReadLine()
        {
            StringBuilder line = new StringBuilder();
            while (true)
            {
                ConsoleKeyInfo? key = _waitForKey(null);
                if (key == null)
                {
                    _write("\r\n");
                    return null;
                }

                char c = key.Value.KeyChar;
                if (key.Value.Key == ConsoleKey.Enter || c == '\r' || c == '\n')
                {
                    _write("\r\n");
                    return line.ToString();
                }

                if (key.Value.Key == ConsoleKey.Backspace || c == '\b' || c == (char)0x7F)
                {
                    if (line.Length > 0)
                    {
                        line.Length--;
                        _write("\b \b");
                    }

                    continue;
                }

                if (c >= ' ')
                {
                    line.Append(c);
                    _write(c.ToString());
                }
            }
        }
    }
}
