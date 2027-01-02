//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Tiki100.Keyboard
{
    /// <summary>
    /// TIKI-100 keyboard — a 12-column × 8-row matrix scanned via I/O
    /// ports 0x00–0x03.  Write to the port resets the column counter
    /// to 0.  Each read returns the 8-bit state of the current column
    /// (pressed bits pulled low) and auto-increments the column
    /// counter.  Column 12+ returns 0xFF (all N/A).
    ///
    /// <para>Built on top of <see cref="MatrixKeyboardBase"/>, which
    /// provides the reusable scan machinery, paste queue with
    /// scan-aware hold (so the CP/M BIOS's slow key-poll loop doesn't
    /// miss queued keys) and virtual-keyboard-ready
    /// <see cref="MatrixKeyboardBase.Keys"/> catalogue.  This subclass
    /// only has to define <c>AddKey</c> calls — one per physical key
    /// — plus the TIKI-specific auto-increment-column scan mode.</para>
    ///
    /// <para><b>Hardware matrix layout</b> (column × row):</para>
    /// <code>
    ///          Row 0    Row 1    Row 2    Row 3       Row 4    Row 5    Row 6    Row 7
    /// Col  0:  CTRL     SHIFT    BRYT     RETUR       SPACE    NP/      SLETT    —
    /// Col  1:  GRAFIKK  1        ANGRE    a           (lt)     z        q        LOCK
    /// Col  2:  2        w        s        x           3        e        d        c
    /// Col  3:  4        r        f        v           5        t        g        b
    /// Col  4:  6        y        h        n           7        u        j        m
    /// Col  5:  8        i        k        ,           9        o        l        .
    /// Col  6:  0        p        ø        -           +        å        æ        HJELP
    /// Col  7:  @        ^        '        LEFT        UTVID    F1       F4       PGUP
    /// Col  8:  F2       F3       F5       F6          UP       PGDOWN   TABLEFT  DOWN
    /// Col  9:  NP+      NP-      NP*      NP7         NP8      NP9      NP%      NP=
    /// Col 10:  NP4      NP5      NP6      TABRIGHT    NP1      NP0      NP.      —
    /// Col 11:  HOME     RIGHT    NP2      NP3         ENTER    —        —        —
    /// </code>
    /// </summary>
    // A key matrix, not a chip: no maker, part number or year is stated.
    // 8 rows, and a write to the port that starts the reading again at column 0, then one column for each read: "KONTIKI-100
    // teknisk beskrivelse", revision C, section 3.1 (page 1.8) and table 5 (page 1.9, ports 00-03).
    // The number of columns is not the same in the two sources: that book says "8 rader og 13 kolonner", and "Tastaturet i
    // TIKI-100 Rev. C" (Asbjorn Djupdal, 2000) says "8 rader og 12 kolonner" and that 12 reads fetch them all. This class
    // has 12. So the description names no number of columns.
    [Chip(0,
        Name = "Keyboard matrix",
        Description = "The key matrix of the TIKI-100, 8 rows, read one column at a time on I/O ports $00-$03.")]
    public sealed class KeyboardMapper : MatrixKeyboardBase
    {
        private const int ColumnCount = 12;
        private const int RowCount = 8;
        private const byte NoKeysPressed = 0xFF;

        private int _scanColumn;

        /// <summary>Build the TIKI-100 keyboard matrix with all 96 physical keys in place.</summary>
        public KeyboardMapper()
            : base(ColumnCount, RowCount)
        {
            Name = "TIKI-100-Keyboard";
            // The second sign of a key is the one it gives with SHIFT, read off the screen of TIKO 2.08r with
            // every key pressed on this machine.
            // ── Column 0 ── modifiers + control keys
            AddKey(0, 0, HostKey.LeftCtrl,  '\0');
            AddKey(0, 0, HostKey.RightCtrl, '\0');
            AddKey(0, 1, HostKey.LeftShift, '\0');
            AddKey(0, 1, HostKey.RightShift, '\0');
            AddKey(0, 2, HostKey.Escape,    '\0');      // BRYT
            AddKey(0, 3, HostKey.Return,    '\r');      // RETUR
            AddKey(0, 4, HostKey.Space,     ' ');
            AddKey(0, 5, HostKey.Divide,    '/');       // NP /
            AddKey(0, 6, HostKey.Back,      '\b');      // SLETT
            AddKey(0, 6, HostKey.Delete,    '\0');

            // ── Column 1 ── Grafikk / 1 / Angre / A / < / Z / Q / Lock
            AddKey(1, 0, HostKey.Oem3,         '\0');   // GRAFIKK (| / §)
            AddKey(1, 0, HostKey.NordicPipeSection, '\0');
            AddKey(1, 1, HostKey.D1,           '1', '!');
            AddKey(1, 2, HostKey.Insert,       '\0');   // ANGRE (Undo)
            AddKey(1, 3, HostKey.A,            'a');
            AddKey(1, 4, HostKey.Oem102,       '<', '>');    // < / >
            AddKey(1, 5, HostKey.Z,            'z');
            AddKey(1, 6, HostKey.Q,            'q');
            AddKey(1, 7, HostKey.CapsLock,     '\0');   // LOCK

            // ── Column 2 ── 2 / W / S / X / 3 / E / D / C
            AddKey(2, 0, HostKey.D2, '2', '"');
            AddKey(2, 1, HostKey.W,  'w');
            AddKey(2, 2, HostKey.S,  's');
            AddKey(2, 3, HostKey.X,  'x');
            AddKey(2, 4, HostKey.D3, '3', '#');
            AddKey(2, 5, HostKey.E,  'e');
            AddKey(2, 6, HostKey.D,  'd');
            AddKey(2, 7, HostKey.C,  'c');

            // ── Column 3 ── 4 / R / F / V / 5 / T / G / B
            AddKey(3, 0, HostKey.D4, '4', '$');
            AddKey(3, 1, HostKey.R,  'r');
            AddKey(3, 2, HostKey.F,  'f');
            AddKey(3, 3, HostKey.V,  'v');
            AddKey(3, 4, HostKey.D5, '5', '%');
            AddKey(3, 5, HostKey.T,  't');
            AddKey(3, 6, HostKey.G,  'g');
            AddKey(3, 7, HostKey.B,  'b');

            // ── Column 4 ── 6 / Y / H / N / 7 / U / J / M
            AddKey(4, 0, HostKey.D6, '6', '&');
            AddKey(4, 1, HostKey.Y,  'y');
            AddKey(4, 2, HostKey.H,  'h');
            AddKey(4, 3, HostKey.N,  'n');
            AddKey(4, 4, HostKey.D7, '7', '/');
            AddKey(4, 5, HostKey.U,  'u');
            AddKey(4, 6, HostKey.J,  'j');
            AddKey(4, 7, HostKey.M,  'm');

            // ── Column 5 ── 8 / I / K / , / 9 / O / L / .
            AddKey(5, 0, HostKey.D8,        '8', '(');
            AddKey(5, 1, HostKey.I,         'i');
            AddKey(5, 2, HostKey.K,         'k');
            AddKey(5, 3, HostKey.OemComma,  ',', ';');
            AddKey(5, 4, HostKey.D9,        '9', ')');
            AddKey(5, 5, HostKey.O,         'o');
            AddKey(5, 6, HostKey.L,         'l');
            AddKey(5, 7, HostKey.OemPeriod, '.', ':');

            // ── Column 6 ── 0 / P / Ø / - / + / Å / Æ / Hjelp
            AddKey(6, 0, HostKey.D0,        '0', '=');
            AddKey(6, 1, HostKey.P,         'p');
            AddKey(6, 2, HostKey.NordicOE,  (char)0xF8);   // ø
            AddKey(6, 3, HostKey.OemMinus,  '-', '_');
            AddKey(6, 4, HostKey.OemPlus,   '+', '?');
            AddKey(6, 5, HostKey.NordicAA,  (char)0xE5);   // å
            AddKey(6, 6, HostKey.NordicAE,  (char)0xE6);   // æ
            AddKey(6, 7, HostKey.Apps,      '\0');         // HJELP

            // ── Column 7 ── @ / ^ / ' / Left / Utvid / F1 / F4 / PgUp
            AddKey(7, 0, HostKey.Oem7,      '@', '`');
            AddKey(7, 1, HostKey.Oem4,      '^', '|');           // ¨/^
            AddKey(7, 2, HostKey.Oem5,      '\'', '*');          // '/*
            AddKey(7, 3, HostKey.Left,      '\0');
            AddKey(7, 4, HostKey.Oem2,      '\0');          // UTVID
            AddKey(7, 5, HostKey.F1,        '\0');
            AddKey(7, 6, HostKey.F4,        '\0');
            AddKey(7, 7, HostKey.PageUp,    '\0');

            // ── Column 8 ── F2 / F3 / F5 / F6 / Up / PgDn / TabLeft / Down
            AddKey(8, 0, HostKey.F2,    '\0');
            AddKey(8, 1, HostKey.F3,    '\0');
            AddKey(8, 2, HostKey.F5,    '\0');
            AddKey(8, 3, HostKey.F6,    '\0');
            AddKey(8, 4, HostKey.Up,    '\0');
            AddKey(8, 5, HostKey.PageDown, '\0');
            AddKey(8, 6, HostKey.Tab,   '\t');              // TABLEFT reached via Shift+Tab upstream
            AddKey(8, 7, HostKey.Down,  '\0');

            // ── Column 9 ── NP+ / NP- / NP* / NP7 / NP8 / NP9 / NP% / NP=
            AddKey(9, 0, HostKey.Add,      '+');
            AddKey(9, 1, HostKey.Subtract, '-');
            AddKey(9, 2, HostKey.Multiply, '*');
            AddKey(9, 3, HostKey.NumPad7,  '7');
            AddKey(9, 4, HostKey.NumPad8,  '8');
            AddKey(9, 5, HostKey.NumPad9,  '9');
            AddKey(9, 6, HostKey.Separator, '%');           // percent sign
            AddKey(9, 7, HostKey.NumPadEquals, '=');

            // ── Column 10 ── NP4 / NP5 / NP6 / TabRight / NP1 / NP0 / NP.
            AddKey(10, 0, HostKey.NumPad4,  '4');
            AddKey(10, 1, HostKey.NumPad5,  '5');
            AddKey(10, 2, HostKey.NumPad6,  '6');
            AddKey(10, 3, HostKey.Tab,      '\0');          // TABRIGHT (redundant with col 8 row 6)
            AddKey(10, 4, HostKey.NumPad1,  '1');
            AddKey(10, 5, HostKey.NumPad0,  '0');
            AddKey(10, 6, HostKey.Decimal,  '.');

            // ── Column 11 ── Home / Right / NP2 / NP3 / Enter
            AddKey(11, 0, HostKey.Home,     '\0');
            AddKey(11, 1, HostKey.Right,    '\0');
            AddKey(11, 2, HostKey.NumPad2,  '2');
            AddKey(11, 3, HostKey.NumPad3,  '3');
            AddKey(11, 4, HostKey.NumPadEnter, '\r');

            // Register the Shift cell for paste-queue shift synthesis and
            // add uppercase aliases — Tiki-100's default is lowercase, so
            // pasting / typing uppercase text needs a way to synthesise
            // the Shift press at the matrix level.
            SetShiftKey(HostKey.LeftShift);
            SetCtrlKey(HostKey.LeftCtrl);
            AddUppercaseLetterAsShifted();

            // Matrix-queue scan tuning. Tiki's 12-column auto-scan model
            // (ReadKeyboard() increments _scanColumn internally rather
            // than strobing via _columnMask) doesn't fit the column-
            // observation gate I wrote for Dragon — that one expects the
            // guest to set the mask so the base class knows which column
            // is currently strobed. Tiki never sets it, so every
            // NotifyScanned would bump every observation counter → key
            // released too fast (what the user saw: single kb.type "B"
            // missed, kb.paste flooded KONTIKI). Disable observation-gate
            // and rely on a straight scan count instead.
            //
            // 60 NotifyScanned = ~5 full 12-column scan cycles. KONTIKI's
            // keyboard-polling routine reads all 12 cols per cycle at
            // roughly 50 Hz, so each queued char is visible across 5
            // cycles ≈ 100 ms — matches real-key-press duration. 12-scan
            // idle gap = one clean off-cycle before the next press, so
            // KONTIKI's debounce sees a proper release/re-press.
            OwnColumnObservationsRequired = 0;
            ScansPerQueuedKey = 60;
            IdleScansBetweenPresses = 12;
            // SHIFT, in the first column, for one whole pass before the key: a key that comes down half way
            // through a pass would be seen there without it.
            ModifierLeadScans = ColumnCount;
        }

        // ─── TIKI-specific scan interface ───────────────────────────────────

        /// <summary>Read keyboard column data (I/O port 0x00–0x03 read). Returns the 8-bit row state for the current column and auto-increments. Bit N = 0 means row N key is pressed. Returns 0xFF for columns beyond the matrix (col 12+).</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte ReadKeyboard()
        {
            NotifyScanned();

            int col = _scanColumn++;
            if (col >= ColumnCount)
                return NoKeysPressed;

            return ScanColumn((byte)col);
        }

        /// <summary>
        /// Gives the byte the next <see cref="ReadKeyboard"/> gives, for the debugger: the scan stays at
        /// its column and typed text does not move on.
        /// </summary>
        /// <returns>The column's rows; a pressed key is 0.</returns>
        public byte PeekKeyboard() => _scanColumn >= ColumnCount ? NoKeysPressed : ScanColumn((byte)_scanColumn);

        /// <inheritdoc/>
        public override void Reset()
        {
            base.Reset();
            _scanColumn = 0;
        }

        /// <summary>Reset the keyboard column counter (I/O port 0x00–0x03 write). Equivalent to a guest-side scan reset — does NOT clear all pressed keys. For full power-on reset use <see cref="Reset"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ResetKeyboard()
        {
            _scanColumn = 0;
        }

        /// <summary>Scan one column — pressed bits set, released bits clear. Returned "as seen on the wire" where the Tiki matrix uses active-low signalling, so the port-read code XORs with 0xFF before returning.</summary>
        private byte ScanColumn(byte col)
        {
            // The matrix keeps 1 for a pressed key; the Tiki's lines are low for one.
            return (byte)~PressedInColumn(col);
        }

        private void AddKey(byte column, byte row, HostKey host, char ansiChar, char shiftedChar)
            => AddKey(column, row, host, ansiChar, shiftedChar, ansiChar.ToString(), displayRow: 0, displayColumn: 0, displayWidth: 10);
    }
}
