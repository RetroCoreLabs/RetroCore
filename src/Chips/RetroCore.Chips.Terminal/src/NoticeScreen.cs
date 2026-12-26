//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Chips.Terminal.Terminals;

namespace RetroCore.Chips.Terminal
{
    /// <summary>
    /// Builds a <see cref="TerminalDisplay"/> carrying a plain human-readable message, so a host
    /// can put words on the screen when there is no machine output to show.
    ///
    /// <para>The case this exists for: a machine whose REQUIRED ROM is missing. It constructs, it
    /// attaches, it runs — and it paints a black rectangle, because the CPU is executing zeroed
    /// memory. The user is given no reason at all. A host that swaps in one of these instead gets
    /// to say what is wrong and what to do about it, on the same surface it was already
    /// blitting.</para>
    /// </summary>
    /// <remarks>
    /// The result is an ordinary <see cref="TerminalDisplay"/>, which is an ordinary
    /// <c>IDisplayChip</c> — no machine, no ROM and no per-machine support code involved. A host
    /// blits it exactly the way it blits a real framebuffer.
    /// </remarks>
    public static class NoticeScreen
    {
        /// <summary>Columns in a notice screen.</summary>
        public const int Columns = 80;

        /// <summary>Rows in a notice screen.</summary>
        public const int Rows = 25;

        /// <summary>
        /// Paint a titled notice onto a fresh display.
        /// </summary>
        /// <param name="title">Headline, shown in capitals under a rule. May be null or empty.</param>
        /// <param name="lines">Body lines. Each is wrapped to the screen width; null entries become blanks.</param>
        /// <returns>A display holding the painted message.</returns>
        public static TerminalDisplay Build(string title, IReadOnlyList<string>? lines)
        {
            // Light text on a dark ground: a host message, not emulated output, so it should not be
            // mistaken for a green/amber machine console — but nor should it be a glaring white
            // page where a black screen used to be.
            //
            // NOTE THE PRESET NAME. ColorStyle.WhiteOnBlack sets background=white, foreground=black
            // (TerminalBase.SetColor) — it is inverted with respect to its name, and
            // WhiteOnBlackReverse is the one that actually paints white on black. Using the
            // name-obvious value here made the notice 97% lit: a full white screen.
            TerminalDisplay display = new TerminalDisplay(Columns, Rows, ColorStyle.WhiteOnBlackReverse);
            Paint(display, title, lines);
            return display;
        }

        /// <summary>
        /// Paint a titled notice onto an existing display.
        /// </summary>
        /// <param name="display">Target display. Not cleared first — pass a fresh one for a clean screen.</param>
        /// <param name="title">Headline, shown in capitals under a rule. May be null or empty.</param>
        /// <param name="lines">Body lines. Each is wrapped to the screen width; null entries become blanks.</param>
        /// <param name="columns">
        /// Column count to wrap against. <see cref="TerminalDisplay"/> exposes its size only in
        /// pixels, so a caller painting onto a terminal it built with a non-default width must say
        /// so here; otherwise the default matches <see cref="Build"/>.
        /// </param>
        public static void Paint(TerminalDisplay display, string title, IReadOnlyList<string>? lines, int columns = Columns)
        {
            if (display == null) throw new ArgumentNullException(nameof(display));
            if (columns < 20) throw new ArgumentOutOfRangeException(nameof(columns), "A notice needs at least 20 columns to be readable.");

            int width = columns;

            if (!string.IsNullOrEmpty(title))
            {
                Write(display, Environment.NewLine);
                WriteLine(display, "  " + title.ToUpperInvariant());
                WriteLine(display, "  " + new string('=', Math.Min(title.Length, width - 4)));
                Write(display, Environment.NewLine);
            }

            if (lines == null) return;

            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i] ?? string.Empty;
                if (line.Length == 0)
                {
                    Write(display, Environment.NewLine);
                    continue;
                }

                // Wrap by hand rather than letting the terminal wrap: a hard wrap at column 80
                // splits a file path mid-word, and a path the user has to retype is the single
                // most important thing on this screen.
                WrapInto(display, "  " + line, width);
            }
        }

        /// <summary>Write text, then a line break.</summary>
        /// <param name="display">Target display.</param>
        /// <param name="text">Text to write.</param>
        private static void WriteLine(TerminalDisplay display, string text)
        {
            Write(display, text);
            Write(display, Environment.NewLine);
        }

        /// <summary>Write raw text one byte at a time, as the UART path would.</summary>
        /// <param name="display">Target display.</param>
        /// <param name="text">Text to write. Line breaks are normalised to CR+LF.</param>
        private static void Write(TerminalDisplay display, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r') continue;      // normalised below, so a lone CR never doubles up
                if (c == '\n')
                {
                    display.WriteByte(0x0D);
                    display.WriteByte(0x0A);
                    continue;
                }

                // Non-ASCII would decode as a random glyph in the terminal's code page; '?' is
                // honest about the substitution.
                display.WriteByte(c < 0x80 ? (byte)c : (byte)'?');
            }
        }

        /// <summary>Write a line, breaking it at spaces so it fits the screen width.</summary>
        /// <param name="display">Target display.</param>
        /// <param name="text">Line to write, already indented.</param>
        /// <param name="width">Screen width in columns.</param>
        private static void WrapInto(TerminalDisplay display, string text, int width)
        {
            int limit = width - 1;
            if (text.Length <= limit)
            {
                WriteLine(display, text);
                return;
            }

            // Continuation lines carry a 4-space indent, so they have that much less room. Cutting
            // every chunk at the full width instead produced indent + width characters, which the
            // terminal then hard-wrapped at column 80 — leaving a 3-character orphan row after each
            // full one (measured: rows of 80, 3, 80, 3, 46). That is the mid-word break this
            // hand wrapping exists to avoid, reintroduced by the wrapping itself.
            const int ContinuationIndent = 4;

            StringBuilder current = new StringBuilder(limit);
            int start = 0;
            bool firstLine = true;
            while (start < text.Length)
            {
                int room = firstLine ? limit : limit - ContinuationIndent;
                if (room < 1) room = 1;

                int take = text.Length - start;
                if (take > room) take = room;

                int end = start + take;
                if (end < text.Length)
                {
                    // Back up to the last space so a word (or a path segment) is not cut in half.
                    int space = text.LastIndexOf(' ', end - 1, take);
                    if (space > start) end = space;
                }

                current.Clear();
                current.Append(text, start, end - start);
                WriteLine(display, current.ToString());

                start = end;
                while (start < text.Length && text[start] == ' ') start++;

                // Continuation lines are indented so a wrapped path reads as one item.
                if (start < text.Length) Write(display, new string(' ', ContinuationIndent));
                firstLine = false;
            }
        }
    }
}
