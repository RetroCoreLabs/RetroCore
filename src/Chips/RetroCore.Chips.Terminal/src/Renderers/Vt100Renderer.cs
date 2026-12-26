//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Terminal.FontBitmaps;
using RetroCore.Chips.Terminal.Terminals;

namespace RetroCore.Chips.Terminal.Renderers
{
    /// <summary>
    /// <see cref="IConsoleRenderer"/> built on the existing
    /// <see cref="TerminalDisplay"/> / <see cref="TerminalAnsi"/> chip — a full
    /// DEC VT100 / VT102 ANSI emulator surfaced as an
    /// <see cref="IDisplayChip"/> framebuffer.
    /// </summary>
    /// <remarks>
    /// <para>Wraps the existing terminal chip instead of duplicating its
    /// decoder. Attaches to an <see cref="IMachineConsole"/> by subscribing
    /// to <see cref="IMachineConsole.OnByteOutput"/> (and
    /// <see cref="IMachineConsole.OnBytesOutput"/> when the port emits bulk
    /// bursts) and feeding each byte into the inner
    /// <see cref="TerminalDisplay.WriteByte"/>.</para>
    ///
    /// <para>Default geometry is 80×24 cells × 16×20 glyph pixels =
    /// 1280×480 pixel framebuffer. Override via the constructor parameters
    /// when a guest expects a different grid.</para>
    /// </remarks>
    public sealed class Vt100Renderer : IConsoleRenderer
    {
        private readonly TerminalDisplay _display;
        private readonly int _columns;
        private readonly int _rows;
        private IMachineConsole? _attached;
        private readonly ConsoleByteOutput _byteHandler;
        private readonly ConsoleBytesOutput _bytesHandler;

        /// <summary>
        /// Build a VT100 renderer with the given character-grid geometry.
        /// </summary>
        /// <param name="columns">Cells per row (default 80).</param>
        /// <param name="rows">Number of rows (default 24).</param>
        /// <param name="colorStyle">Foreground / background preset.</param>
        /// <param name="fontStyle">Bitmap font.</param>
        public Vt100Renderer(int columns = 80, int rows = 24, ColorStyle colorStyle = ColorStyle.GreenOnBlack, FontStyle fontStyle = FontStyle.TandbergTDV2200)
        {
            _columns = columns;
            _rows = rows;
            _display = new TerminalDisplay(columns, rows, colorStyle, fontStyle);
            _byteHandler = HandleByte;
            _bytesHandler = HandleBytes;
        }

        /// <inheritdoc/>
        public string Name => "VT100 (" + _columns + "×" + _rows + ")";

        /// <inheritdoc/>
        public IDisplayChip Surface => _display;

        /// <summary>The underlying terminal — exposed for tests and host wiring (paste, key events).</summary>
        public TerminalDisplay Display => _display;

        /// <inheritdoc/>
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (object.ReferenceEquals(_attached, console)) return; // idempotent
            if (_attached != null) Detach();

            _attached = console;

            // Replay any retained TX history BEFORE subscribing so the user
            // sees the full boot log even when the renderer attaches mid-
            // session (typical for dual-surface machines where `console.show`
            // happens after `machine.start`). Ports that don't implement
            // IConsoleHistory (default IMachineConsole) skip this — no
            // history, no replay.
            if (console is IConsoleHistory history && history.HistoryCount > 0)
            {
                history.ReplayHistory(_byteHandler);
            }

            console.OnByteOutput += _byteHandler;
            console.OnBytesOutput += _bytesHandler;
        }

        /// <inheritdoc/>
        public void Detach()
        {
            if (_attached == null) return;
            _attached.OnByteOutput -= _byteHandler;
            _attached.OnBytesOutput -= _bytesHandler;
            _attached = null;
        }

        // The renderer is the terminal: on a 7-bit line (ConsoleLineFormat) the parity bit in bit 7
        // is dropped before the byte is shown, as a real terminal of that format does.
        private void HandleByte(byte b)
        {
            _display.WriteByte(ConsoleLineFormats.Of(_attached).ToTerminal(b));
        }

        private void HandleBytes(ReadOnlySpan<byte> data)
        {
            ConsoleLineFormat line = ConsoleLineFormats.Of(_attached);
            for (int i = 0; i < data.Length; i++) _display.WriteByte(line.ToTerminal(data[i]));
        }
    }
}
