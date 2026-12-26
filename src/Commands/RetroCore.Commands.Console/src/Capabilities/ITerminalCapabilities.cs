//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Console.Capabilities
{
    /// <summary>
    /// Reports what the current terminal supports so sinks and line readers
    /// can degrade gracefully on pipes, dumb terminals, and redirected I/O.
    /// </summary>
    public interface ITerminalCapabilities
    {
        /// <summary><see langword="true"/> when the standard output is redirected (piped to a file).</summary>
        bool IsOutputRedirected { get; }

        /// <summary><see langword="true"/> when the standard input is redirected.</summary>
        bool IsInputRedirected { get; }

        /// <summary>
        /// <see langword="true"/> when the terminal is interactive (input and
        /// output both attached to a tty). Used to decide whether overlay
        /// prompts and interactive help are usable.
        /// </summary>
        bool IsInteractive { get; }

        /// <summary>
        /// Current terminal width in columns, or a fallback value when the
        /// buffer width is not readable (piped output).
        /// </summary>
        int Width { get; }
    }
}
