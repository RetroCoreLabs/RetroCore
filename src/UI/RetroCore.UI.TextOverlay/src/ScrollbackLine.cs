//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.UI.TextOverlay
{
    /// <summary>
    /// Classification of a <see cref="ScrollbackLine"/>. Lets the renderer
    /// colour / prefix lines based on where they came from.
    /// </summary>
    public enum ScrollbackLineKind
    {
        /// <summary>Output produced by a command handler (the default — what `ping → pong` writes).</summary>
        CommandOutput = 0,

        /// <summary>Error output from a command handler (red / stderr-ish).</summary>
        CommandError = 1,

        /// <summary>Text the user typed and submitted. Echoed verbatim for transcript purposes.</summary>
        UserEcho = 2,

        /// <summary>Machine I/O bridged from <c>IConsoleHost</c> — tagged so it doesn't visually compete with command output.</summary>
        MachineIo = 3,

        /// <summary>Log / trace entry bridged from <c>ILogBridge</c>. Usually grey.</summary>
        Trace = 4,

        /// <summary>Command-adjacent async event (breakpoint hit, machine pause, DAP connection). Prefixed with <c>[async]</c> by convention.</summary>
        Async = 5,

        /// <summary>
        /// The highlighted line of a script menu: drawn in reverse (dark text on a light bar), as the
        /// old RetroCore menu drew it on its console.
        /// </summary>
        Highlighted = 6,
    }

    /// <summary>
    /// A single line in the overlay's scrollback. Immutable once appended.
    /// </summary>
    public readonly struct ScrollbackLine
    {
        /// <summary>Constructs a line.</summary>
        /// <param name="text">Line text (never <see langword="null"/>).</param>
        /// <param name="kind">Classification tag.</param>
        public ScrollbackLine(string text, ScrollbackLineKind kind)
        {
            Text = text ?? string.Empty;
            Kind = kind;
        }

        /// <summary>The text as it should appear (no trailing newline).</summary>
        public string Text { get; }

        /// <summary>Classification tag the renderer uses to style the line.</summary>
        public ScrollbackLineKind Kind { get; }
    }
}
