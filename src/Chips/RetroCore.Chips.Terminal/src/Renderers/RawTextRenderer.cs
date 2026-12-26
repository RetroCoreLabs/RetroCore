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
    /// <see cref="IConsoleRenderer"/> for teletype-style guests — plain
    /// fixed-grid text, CR / LF / BS / TAB / BEL handled as the only control
    /// characters, every other byte either printed as-is or silently dropped
    /// when outside the printable ASCII range. ANSI escape sequences are
    /// stripped before they reach the grid.
    /// </summary>
    /// <remarks>
    /// <para>Phase-1 implementation reuses the
    /// <see cref="TerminalDisplay"/> grid for rendering but filters the byte
    /// stream through a tiny state machine that drops ESC + CSI bodies so
    /// the underlying decoder never sees them. This is the smaller of the
    /// "two renderer flavours" (the other being <see cref="Vt100Renderer"/>
    /// which honours every CSI). For Apple I, ASR-33, or any guest that
    /// would otherwise emit "garbage" on a VT100 surface (Apple I's
    /// non-standard CR / LF pairing, teletype's 7-bit ASCII), this is what
    /// you want.</para>
    /// </remarks>
    public sealed class RawTextRenderer : IConsoleRenderer
    {
        private enum FilterState
        {
            Normal,
            Escape,
            Csi,
        }

        private readonly TerminalDisplay _display;
        private readonly int _columns;
        private readonly int _rows;
        private IMachineConsole? _attached;
        private FilterState _state;
        private readonly ConsoleByteOutput _byteHandler;
        private readonly ConsoleBytesOutput _bytesHandler;

        /// <summary>Build a raw-text renderer with the given grid geometry.</summary>
        /// <param name="columns">Cells per row (default 80).</param>
        /// <param name="rows">Rows (default 24).</param>
        /// <param name="colorStyle">Foreground / background preset.</param>
        /// <param name="fontStyle">Bitmap font.</param>
        public RawTextRenderer(int columns = 80, int rows = 24, ColorStyle colorStyle = ColorStyle.WhiteOnBlack, FontStyle fontStyle = FontStyle.TandbergTDV2200)
        {
            _columns = columns;
            _rows = rows;
            _display = new TerminalDisplay(columns, rows, colorStyle, fontStyle);
            _state = FilterState.Normal;
            _byteHandler = HandleByte;
            _bytesHandler = HandleBytes;
        }

        /// <inheritdoc/>
        public string Name => "Raw text (" + _columns + "×" + _rows + ")";

        /// <inheritdoc/>
        public IDisplayChip Surface => _display;

        /// <summary>The underlying terminal — exposed for tests + host wiring.</summary>
        public TerminalDisplay Display => _display;

        /// <inheritdoc/>
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (object.ReferenceEquals(_attached, console)) return; // idempotent
            if (_attached != null) Detach();

            _attached = console;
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

        // On a 7-bit line (ConsoleLineFormat) the parity bit in bit 7 is dropped before the byte is
        // shown, as a real terminal of that format does.
        private void HandleByte(byte b) => FeedFiltered(ConsoleLineFormats.Of(_attached).ToTerminal(b));

        private void HandleBytes(ReadOnlySpan<byte> data)
        {
            ConsoleLineFormat line = ConsoleLineFormats.Of(_attached);
            for (int i = 0; i < data.Length; i++) FeedFiltered(line.ToTerminal(data[i]));
        }

        private void FeedFiltered(byte b)
        {
            switch (_state)
            {
                case FilterState.Normal:
                    if (b == 0x1B) // ESC — start swallow
                    {
                        _state = FilterState.Escape;
                        return;
                    }
                    _display.WriteByte(b);
                    break;

                case FilterState.Escape:
                    if (b == (byte)'[') { _state = FilterState.Csi; return; }
                    // Two-byte ESC sequence; consume and return to normal.
                    _state = FilterState.Normal;
                    break;

                case FilterState.Csi:
                    // CSI parameter bytes 0x30..0x3F, intermediates 0x20..0x2F,
                    // final 0x40..0x7E. Return to normal on the final byte.
                    if (b >= 0x40 && b <= 0x7E) _state = FilterState.Normal;
                    break;
            }
        }
    }
}
