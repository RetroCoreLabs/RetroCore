//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// The clipboard of a program started with no window: text copied in the program (for example
    /// with <c>console.copy</c>) can be pasted in the same program, and nowhere else.
    /// </summary>
    /// <remarks>
    /// With no window there is no desktop clipboard to reach (a program in a container has none at
    /// all), so the program keeps its own. The commands that use the clipboard work the same way;
    /// only the text does not leave the program.
    /// </remarks>
    public sealed class ProgramClipboard : IClipboardSource
    {
        // ── Fields ──

        private readonly object _lock = new object();
        private string _text = string.Empty;

        // ── Properties ──

        /// <inheritdoc />
        public bool HasText
        {
            get { lock (_lock) { return _text.Length > 0; } }
        }

        // ── Public methods ──

        /// <inheritdoc />
        public string GetText()
        {
            lock (_lock) { return _text; }
        }

        /// <inheritdoc />
        public void SetText(string text)
        {
            lock (_lock) { _text = text ?? string.Empty; }
        }
    }
}
