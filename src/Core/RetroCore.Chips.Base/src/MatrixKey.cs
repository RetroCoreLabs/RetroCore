//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// One cell in a matrix keyboard — bundles the host-side
    /// <see cref="HostKey"/> that triggers the key, the matrix
    /// (column, row) position that the emulated machine's scan
    /// hardware sees, the ANSI character the key produces (used by
    /// the paste-queue so typed text can be replayed by looking up
    /// the right matrix cell per character), and enough display
    /// metadata for a virtual on-screen keyboard to render the key.
    /// </summary>
    public sealed class MatrixKey
    {
        /// <summary>Matrix column (0-based).</summary>
        public byte Column { get; }

        /// <summary>Matrix row (0-based).</summary>
        public byte Row { get; }

        /// <summary>The UI-neutral host key that drives this matrix cell.</summary>
        public HostKey Key { get; }

        /// <summary>The ANSI character produced when the key is typed unshifted, or <c>'\0'</c> for non-printable keys (modifiers, arrows, function keys, etc.).</summary>
        public char AnsiChar { get; }

        /// <summary>The ANSI character produced when the key is typed with Shift held, or <c>'\0'</c> if shift does not produce a printable character.</summary>
        public char ShiftedChar { get; }

        /// <summary>The ASCII character produced when the key is typed with Ctrl held, or <c>'\0'</c> if Ctrl + this key has no defined meaning on the target machine. Typical values: <c>$01..$1A</c> for letters A..Z (Apple II, CP/M, classic ASCII terminals). Paste / scripted input uses this to decide whether the queue should synthesise a Ctrl press alongside the key.</summary>
        public char ControlChar { get; }

        /// <summary>Human-readable key label for virtual-keyboard rendering (e.g. "A", "SHIFT", "F1", "Æ"). Defaults to <see cref="AnsiChar"/> for printable keys and the <see cref="HostKey"/> name otherwise.</summary>
        public string Label { get; }

        /// <summary>Visual row on the physical keyboard (0 = number row, 1 = QWERTY row, 2 = ASDF row, 3 = ZXCV row, 4 = space-bar row). Optional — UI may default from <see cref="Key"/> if zero.</summary>
        public byte DisplayRow { get; }

        /// <summary>Visual column within <see cref="DisplayRow"/>, expressed in tenths of a key-unit so half-width / 1.5-width keys fit (e.g. Tab = 15 ≈ 1.5 keys wide starts at column 0).</summary>
        public byte DisplayColumn { get; }

        /// <summary>Visual width in tenths of a key-unit (10 = one standard key, 15 = Tab, 20 = Shift, 25 = left Shift/Enter, 70 = Space).</summary>
        public byte DisplayWidth { get; }

        /// <summary>Construct a keyboard-matrix cell descriptor with full display metadata.</summary>
        public MatrixKey(byte column, byte row, HostKey key, char ansiChar, char shiftedChar,
            string label, byte displayRow, byte displayColumn, byte displayWidth)
            : this(column, row, key, ansiChar, shiftedChar, '\0',
                   label, displayRow, displayColumn, displayWidth)
        {
        }

        /// <summary>Construct a keyboard-matrix cell descriptor with full display metadata AND a Ctrl-char mapping — used when the cell produces a distinct ASCII code under Ctrl (typical: letter keys generating <c>$01..$1A</c>).</summary>
        public MatrixKey(byte column, byte row, HostKey key, char ansiChar, char shiftedChar, char controlChar,
            string label, byte displayRow, byte displayColumn, byte displayWidth)
        {
            Column = column;
            Row = row;
            Key = key;
            AnsiChar = ansiChar;
            ShiftedChar = shiftedChar;
            ControlChar = controlChar;
            Label = label;
            DisplayRow = displayRow;
            DisplayColumn = displayColumn;
            DisplayWidth = displayWidth;
        }

        /// <summary>Shorthand constructor for keys that don't need custom display metadata — the virtual keyboard UI can infer a default layout from <see cref="Key"/>.</summary>
        public MatrixKey(byte column, byte row, HostKey key, char ansiChar)
            : this(column, row, key, ansiChar, '\0', '\0',
                  ansiChar != '\0' ? ansiChar.ToString() : key.ToString(),
                  displayRow: 0, displayColumn: 0, displayWidth: 10)
        {
        }
    }
}
