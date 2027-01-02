//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// BBC Micro Model B keyboard matrix — 10 columns x 8 rows, scanned by the
    /// system VIA. The CPU drives a column (PA0-3) and row (PA4-6) and reads the
    /// single addressed key on PA7; a free-running auto-scan raises CA2 when any
    /// key in rows 1-7 is down.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Defined the same way the C64 matrix is: every key carries BOTH the
    /// ELECTRICAL coordinate (matrix <c>column</c> = PA0-3, <c>row</c> = PA4-6 —
    /// internal key number <c>(row &lt;&lt; 4) | column</c>) AND its DISPLAY
    /// coordinate (physical key position used to render the on-screen keyboard via
    /// <see cref="MatrixKeyboardBase.LayoutByDisplayCoordinates"/>), because the
    /// electrical matrix does not match the physical key arrangement.
    /// </para>
    /// <para>
    /// Printable characters arrive layout-correct through
    /// <see cref="MatrixKeyboardBase.QueueChar(char)"/> (the SDL TEXTINPUT path), so
    /// the symbol cells carry full unshifted / shifted character metadata and the
    /// SHIFT cell is registered for the queue's shift-synthesis. Raw physical keys
    /// (RETURN, cursors, function keys, DELETE, modifiers) come through
    /// <see cref="MatrixKeyboardBase.KeyDown(HostKey)"/> / <c>KeyUp</c>.
    /// </para>
    /// <para>
    /// Matrix layout: key numbers in the Advanced User Guide, and the matrix drawn in the
    /// Advanced Reference Manual for the Master (page 40), which has the same columns 0-9.
    /// Row 0 col 0 is SHIFT, col 1 is CTRL; row 0 of columns
    /// 2-9 are the keyboard-link DIP switches (start-up options), driven separately
    /// by the machine, not registered as keys here. BBC shifted symbols differ from
    /// a PC: <c>:</c>→<c>*</c>, <c>;</c>→<c>+</c>, <c>-</c>→<c>=</c>, <c>@</c>→<c>'</c>,
    /// <c>[</c>→<c>@</c>, <c>0</c> has no shifted output, etc.
    /// </para>
    /// </remarks>
    // A key matrix, not a chip: no maker, part number or year is stated.
    // 10 columns by 8 rows: The Advanced User Guide for the BBC Micro, figure J.2 (keyboard circuit diagram, page 490). A
    // 74LS163 counter and a 7445 decoder drive the columns from PA0 to PA3, a 74LS251 picks the row from PA4 to PA6 and puts
    // the key on PA7, and a 74LS30 gives CA2.
    // 13 columns on the Master: "The keyboard is accessed as a matrix of 8 rows by 13 columns" (Advanced Reference Manual for
    // the BBC Master Series, page 33; the keyboard encoder is IC16, page 24).
    [Chip(0,
        Name = "Keyboard matrix",
        Description = "The key matrix of the BBC Micro, 10 columns by 8 rows (13 columns with the keypad of the Master), scanned through port A of the system VIA.")]
    public sealed class BbcKeyboardMatrix : MatrixKeyboardBase
    {
        /// <summary>Indicator id for the CAPS LOCK lamp (driven by addressable-latch output 6).</summary>
        public const string CapsLockIndicatorId = "capslock";

        /// <summary>Indicator id for the SHIFT LOCK lamp (driven by addressable-latch output 7).</summary>
        public const string ShiftLockIndicatorId = "shiftlock";

        /// <summary>Indicator id for the cassette-motor lamp (driven by the cassette motor relay).</summary>
        public const string CassetteIndicatorId = "cassette";

        // Lamp colours (0xAARRGGBB): a lit red LED and a dim unlit red.
        private const uint LedOn = 0xFFFF3030;
        private const uint LedOff = 0xFF3A1414;

        private readonly bool _masterKeypad;

        /// <summary>
        /// Build the BBC keyboard with its full electrical + display map. Pass
        /// <paramref name="masterKeypad"/> for the Master 128, which adds the numeric
        /// keypad on matrix columns 10-12 (so the matrix is 13 columns wide).
        /// </summary>
        /// <param name="masterKeypad">True for the Master 128 (adds the numeric keypad).</param>
        public BbcKeyboardMatrix(bool masterKeypad = false) : base(columns: masterKeypad ? 13 : 10, rows: 8)
        {
            _masterKeypad = masterKeypad;
            Name = masterKeypad ? "BBC Master Keyboard" : "BBC Micro Keyboard";

            // The BBC OS reads the real SHIFT / CTRL state from the matrix, so physical
            // shift must reach the matrix (live-shift, like the C64).
            PhysicalShiftReachesMatrix = true;
            OwnColumnObservationsRequired = 0;

            // The BBC is interrupt-scanned, not polled: the OS only reads the matrix
            // (via the CA2 keyboard interrupt) once it sees a key, and those reads PEEK
            // the matrix without advancing this queue. So the machine advances the
            // queue once per 50 Hz frame (a rate chosen here): a queued key is held
            // "pressed" for ScansPerQueuedKey frames — long enough for the OS to take
            // the interrupt, scan, and buffer it — then released for
            // IdleScansBetweenPresses frames so the next character reads as a fresh key.
            ScansPerQueuedKey = 5;
            IdleScansBetweenPresses = 3;

            // The electrical matrix scrambles the physical key arrangement, so render
            // the on-screen keyboard from each key's DisplayRow / DisplayColumn.
            LayoutByDisplayCoordinates = true;

            PopulateMatrix();
            if (masterKeypad) PopulateMasterKeypad();

            SetShiftKey(HostKey.LeftShift);
            SetCtrlKey(HostKey.LeftCtrl);
            // Right SHIFT is its own on-screen key but the SAME electrical cell ($00) — it
            // is added in PopulateMatrix, so no host-key alias is needed. Right CTRL has no
            // separate key, so it aliases the CTRL cell.
            AddHostKeyAlias(HostKey.RightCtrl, HostKey.LeftCtrl);

            // The three lower-left status lamps. These are STANDALONE (not built into the
            // keycaps) — exactly as on the real machine. Live state is pushed in by the
            // BBCMicroMachine from chip signals (addressable-latch outputs 6/7 + the
            // cassette motor relay). Placed below the keyboard, left to right:
            // cassette motor, caps lock, shift lock.
            AddIndicator(new KeyboardIndicator(CassetteIndicatorId, "CASSETTE MOTOR",
                IndicatorPlacement.Standalone, row: 6.6, column: 0.0, LedOn, LedOff));
            AddIndicator(new KeyboardIndicator(CapsLockIndicatorId, "CAPS LOCK",
                IndicatorPlacement.Standalone, row: 6.6, column: 4.0, LedOn, LedOff));
            AddIndicator(new KeyboardIndicator(ShiftLockIndicatorId, "SHIFT LOCK",
                IndicatorPlacement.Standalone, row: 6.6, column: 7.0, LedOn, LedOff));

            // BREAK is not in the scan matrix — it is wired straight to the CPU reset line,
            // which the machine raises from HostKey.Pause. Render it top-right of the red
            // function row as a non-matrix decoration key.
            AddDecorationKey(new KeyDefinition(
                row: 0, column: 12.1, width: 1.3, height: 1.0,
                KeyCategory.Special, KeyRenderMode.Text, "break", KeyModifier.None,
                new[] { new KeyLegend("BREAK", LegendPosition.Center) },
                new[] { KeyOutput.Host(HostKey.Pause) }, -1, -1));
        }

        /// <summary>
        /// Reads the MOS's keyboard status byte (OSBYTE 202, page D.2-64 of Acorn's BBC Master Reference Manual
        /// Part 1). Null counts as 0.
        /// </summary>
        public Func<byte>? KeyboardStatus { get; set; }

        // Bit 7: "normal key depressions produce SHIFTed characters and key depressions in conjunction with
        // SHIFT produce normal characters". The Master can start so (*CONFIGURE SHCAPS).
        private const byte ShiftEnabled = 0x80;

        /// <inheritdoc/>
        protected override bool QueuedCharNeedsShift(char c, bool shiftedOnKey)
            => shiftedOnKey != (char.IsAsciiLetter(c) && KeyboardStatus != null && (KeyboardStatus() & ShiftEnabled) != 0);

        /// <summary>Add one key: electrical (col,row) + char metadata + display (dRow,dCol,dWidth).</summary>
        private void K(int col, int row, HostKey host, char ch, char shifted, string label,
            int dRow, int dCol, int dWidth = 10)
        {
            AddKey(new MatrixKey((byte)col, (byte)row, host, ch, shifted, label,
                (byte)dRow, (byte)dCol, (byte)dWidth));
        }

        private void PopulateMatrix()
        {
            // ── Physical row 0: red function keys f0..f9 (mapped to PC F1..F10) ──
            // 1.0u keycaps like the real machine; BREAK sits far right (decoration key).
            K(0, 2, HostKey.F1, '\0', '\0', "f0", 0, 0, 10);
            K(1, 7, HostKey.F2, '\0', '\0', "f1", 0, 1, 10);
            K(2, 7, HostKey.F3, '\0', '\0', "f2", 0, 2, 10);
            K(3, 7, HostKey.F4, '\0', '\0', "f3", 0, 3, 10);
            K(4, 1, HostKey.F5, '\0', '\0', "f4", 0, 4, 10);
            K(4, 7, HostKey.F6, '\0', '\0', "f5", 0, 5, 10);
            K(5, 7, HostKey.F7, '\0', '\0', "f6", 0, 6, 10);
            K(6, 1, HostKey.F8, '\0', '\0', "f7", 0, 7, 10);
            K(6, 7, HostKey.F9, '\0', '\0', "f8", 0, 8, 10);
            K(7, 7, HostKey.F10, '\0', '\0', "f9", 0, 9, 10);

            // ── Physical row 1: ESC 1 2 3 4 5 6 7 8 9 0 - ^ \ ──
            K(0, 7, HostKey.Escape, (char)27, '\0', "ESC", 1, 0, 10);
            K(0, 3, HostKey.D1, '1', '!', "1", 1, 1);
            K(1, 3, HostKey.D2, '2', '"', "2", 1, 2);
            K(1, 1, HostKey.D3, '3', '#', "3", 1, 3);
            K(2, 1, HostKey.D4, '4', '$', "4", 1, 4);
            K(3, 1, HostKey.D5, '5', '%', "5", 1, 5);
            K(4, 3, HostKey.D6, '6', '&', "6", 1, 6);
            K(4, 2, HostKey.D7, '7', '\'', "7", 1, 7);
            K(5, 1, HostKey.D8, '8', '(', "8", 1, 8);
            K(6, 2, HostKey.D9, '9', ')', "9", 1, 9);
            K(7, 2, HostKey.D0, '0', '\0', "0", 1, 10);
            K(7, 1, HostKey.OemMinus, '-', '=', "-", 1, 11);     // BBC: SHIFT-- = =
            K(8, 1, HostKey.Oem6, '^', '~', "^", 1, 12);          // BBC: SHIFT-^ = ~
            K(8, 7, HostKey.Oem102, '\\', '|', "\\", 1, 13);      // BBC: SHIFT-\ = |
            // Cursor keys live top-right on the real machine: LEFT/RIGHT on the number row.
            K(9, 1, HostKey.Left, '\0', '\0', "←", 1, 14, 12);
            K(9, 7, HostKey.Right, '\0', '\0', "→", 1, 15, 12);

            // ── Physical row 2: TAB Q W E R T Y U I O P @ [ _ ──
            K(0, 6, HostKey.Tab, '\t', '\0', "TAB", 2, 0, 13);
            K(0, 1, HostKey.Q, 'q', 'Q', "Q", 2, 1);
            K(1, 2, HostKey.W, 'w', 'W', "W", 2, 2);
            K(2, 2, HostKey.E, 'e', 'E', "E", 2, 3);
            K(3, 3, HostKey.R, 'r', 'R', "R", 2, 4);
            K(3, 2, HostKey.T, 't', 'T', "T", 2, 5);
            K(4, 4, HostKey.Y, 'y', 'Y', "Y", 2, 6);
            K(5, 3, HostKey.U, 'u', 'U', "U", 2, 7);
            K(5, 2, HostKey.I, 'i', 'I', "I", 2, 8);
            K(6, 3, HostKey.O, 'o', 'O', "O", 2, 9);
            K(7, 3, HostKey.P, 'p', 'P', "P", 2, 10);
            K(7, 4, HostKey.Oem7, '@', '\'', "@", 2, 11);         // BBC: SHIFT-@ = '
            K(8, 3, HostKey.Oem4, '[', '@', "[", 2, 12);          // BBC: SHIFT-[ = @
            K(8, 2, HostKey.Oem8, '_', '£', "_", 2, 13);          // BBC: SHIFT-_ = £
            // UP/DOWN cursor keys below LEFT/RIGHT, forming the top-right cursor block.
            K(9, 3, HostKey.Up, '\0', '\0', "↑", 2, 14, 12);
            K(9, 2, HostKey.Down, '\0', '\0', "↓", 2, 15, 12);

            // ── Physical row 3: CAPS CTRL A S D F G H J K L ; : ] RETURN ──
            K(0, 4, HostKey.CapsLock, '\0', '\0', "CAPS\nLOCK", 3, 0, 10);
            K(1, 0, HostKey.LeftCtrl, '\0', '\0', "CTRL", 3, 1, 10);
            K(1, 4, HostKey.A, 'a', 'A', "A", 3, 2);
            K(1, 5, HostKey.S, 's', 'S', "S", 3, 3);
            K(2, 3, HostKey.D, 'd', 'D', "D", 3, 4);
            K(3, 4, HostKey.F, 'f', 'F', "F", 3, 5);
            K(3, 5, HostKey.G, 'g', 'G', "G", 3, 6);
            K(4, 5, HostKey.H, 'h', 'H', "H", 3, 7);
            K(5, 4, HostKey.J, 'j', 'J', "J", 3, 8);
            K(6, 4, HostKey.K, 'k', 'K', "K", 3, 9);
            K(6, 5, HostKey.L, 'l', 'L', "L", 3, 10);
            K(7, 5, HostKey.Oem1, ';', '+', ";", 3, 11);          // BBC: SHIFT-; = +
            K(8, 4, HostKey.Oem3, ':', '*', ":", 3, 12);          // BBC: SHIFT-: = *
            K(8, 5, HostKey.Oem5, ']', '}', "]", 3, 13);          // BBC: SHIFT-] = }
            K(9, 4, HostKey.Return, (char)13, '\0', "RETURN", 3, 14, 18);

            // ── Physical row 4: SHIFT-LOCK SHIFT Z X C V B N M , . / SHIFT DELETE COPY ──
            // SHIFT LOCK is a real matrix cell ($50 = col 0, row 5) with no standard PC
            // key, so it is bound to Left-Alt (a choice made here). To the
            // OS it is a momentary key: pressing it toggles the lock and lights the
            // shift-lock LED (addressable-latch output 7). Both SHIFT keys are the SAME
            // electrical cell ($00 = col 0, row 0); the right one is a wider second keycap.
            K(0, 5, HostKey.LeftAlt, '\0', '\0', "SHIFT\nLOCK", 4, 0, 10);
            K(0, 0, HostKey.LeftShift, '\0', '\0', "SHIFT", 4, 1, 13);
            K(1, 6, HostKey.Z, 'z', 'Z', "Z", 4, 2);
            K(2, 4, HostKey.X, 'x', 'X', "X", 4, 3);
            K(2, 5, HostKey.C, 'c', 'C', "C", 4, 4);
            K(3, 6, HostKey.V, 'v', 'V', "V", 4, 5);
            K(4, 6, HostKey.B, 'b', 'B', "B", 4, 6);
            K(5, 5, HostKey.N, 'n', 'N', "N", 4, 7);
            K(5, 6, HostKey.M, 'm', 'M', "M", 4, 8);
            K(6, 6, HostKey.OemComma, ',', '<', ",", 4, 9);       // BBC: SHIFT-, = <
            K(7, 6, HostKey.OemPeriod, '.', '>', ".", 4, 10);     // BBC: SHIFT-. = >
            K(8, 6, HostKey.Oem2, '/', '?', "/", 4, 11);          // BBC: SHIFT-/ = ?
            K(0, 0, HostKey.RightShift, '\0', '\0', "SHIFT", 4, 12, 13);   // same cell ($00), TAB-width keycap
            K(9, 5, HostKey.Back, (char)8, '\0', "DELETE", 4, 13, 16);
            K(9, 6, HostKey.End, '\0', '\0', "COPY", 4, 14, 16);

            // ── Physical row 5: SPACE bar only (cursor keys live top-right, above) ──
            // Width is overridden in BuildKeyboardLayout to span exactly X..'.'; this value
            // is only a fallback if the override is bypassed.
            K(2, 6, HostKey.Space, ' ', '\0', "SPACE", 5, 0, 80);
        }

        /// <summary>
        /// Add the Master 128 numeric keypad — matrix columns 10-12, rows 1-7 (Advanced
        /// Reference Manual, page 40, and Acorn drawing 0143,201). The keys carry no direct
        /// character (the MOS converts the keypad matrix position to the right code), so
        /// typing a digit still uses the MAIN number key, not the keypad. They are drawn
        /// as a calculator block below the main keyboard (display rows 6-9).
        /// </summary>
        private void PopulateMasterKeypad()
        {
            const int padRow = 6;   // display rows 6-9, below the main keyboard

            // Row 6: 7 8 9 / #
            K(11, 1, HostKey.NumPad7, '\0', '\0', "7", padRow, 0);
            K(10, 2, HostKey.NumPad8, '\0', '\0', "8", padRow, 1);
            K(11, 2, HostKey.NumPad9, '\0', '\0', "9", padRow, 2);
            K(10, 4, HostKey.Divide, '\0', '\0', "/", padRow, 3);
            K(10, 5, HostKey.NumPadClear, '\0', '\0', "#", padRow, 4);

            // Row 7: 4 5 6 * DELETE
            K(10, 7, HostKey.NumPad4, '\0', '\0', "4", padRow + 1, 0);
            K(11, 7, HostKey.NumPad5, '\0', '\0', "5", padRow + 1, 1);
            K(10, 1, HostKey.NumPad6, '\0', '\0', "6", padRow + 1, 2);
            K(11, 5, HostKey.Multiply, '\0', '\0', "*", padRow + 1, 3);
            K(11, 4, HostKey.NumPadBackspace, '\0', '\0', "DEL", padRow + 1, 4, 13);

            // Row 8: 1 2 3 - RETURN
            K(11, 6, HostKey.NumPad1, '\0', '\0', "1", padRow + 2, 0);
            K(12, 7, HostKey.NumPad2, '\0', '\0', "2", padRow + 2, 1);
            K(12, 6, HostKey.NumPad3, '\0', '\0', "3", padRow + 2, 2);
            K(11, 3, HostKey.Subtract, '\0', '\0', "-", padRow + 2, 3);
            K(12, 3, HostKey.NumPadEnter, '\0', '\0', "RET", padRow + 2, 4, 13);

            // Row 9: 0 . , +
            K(10, 6, HostKey.NumPad0, '\0', '\0', "0", padRow + 3, 0);
            K(12, 4, HostKey.Decimal, '\0', '\0', ".", padRow + 3, 1);
            K(12, 5, HostKey.Separator, '\0', '\0', ",", padRow + 3, 2);
            K(10, 3, HostKey.Add, '\0', '\0', "+", padRow + 3, 3);
        }

        // The function strip is indented so f0 sits over the "2" key (real-machine layout):
        // with ESC = 1u, "2" begins at x = 2.0.
        private const double FunctionRowIndent = 2.0;

        /// <summary>
        /// Builds the BBC on-screen keyboard with the real machine's exact geometry: a
        /// left-indented red function strip, the space bar spanning X..'.', the cursor block
        /// top-right, and the three status lamps. Per-key conversion (legends, outputs,
        /// colours, single-uppercase letters) is reused from the base
        /// <see cref="MatrixKeyboardBase.ToKeyDefinition"/>; only the positioning is bespoke.
        /// </summary>
        /// <param name="name">Display name for the layout (defaults to the chip name).</param>
        /// <returns>The positioned BBC keyboard layout.</returns>
        public override KeyboardLayout BuildKeyboardLayout(string? name = null)
        {
            string id = name ?? Name;

            // Bucket the matrix keys by their physical (display) row.
            int rowCount = 0;
            for (int i = 0; i < Keys.Count; i++)
            {
                if (Keys[i].DisplayRow + 1 > rowCount) rowCount = Keys[i].DisplayRow + 1;
            }

            List<List<MatrixKey>> rows = new List<List<MatrixKey>>(rowCount);
            for (int r = 0; r < rowCount; r++)
            {
                rows.Add(new List<MatrixKey>());
            }
            for (int i = 0; i < Keys.Count; i++)
            {
                rows[Keys[i].DisplayRow].Add(Keys[i]);
            }

            List<KeyDefinition> keys = new List<KeyDefinition>(Keys.Count + DecorationKeys.Count);
            MatrixKey? spaceKey = null;
            int spaceRow = 0;
            double xLeftOfX = -1.0;       // left edge of the X key
            double xRightOfPeriod = -1.0; // right edge of the '.' key

            for (int r = 0; r < rowCount; r++)
            {
                List<MatrixKey> bucket = rows[r];
                SortByDisplayColumn(bucket);

                // The function strip (display row 0) is indented; every other row starts flush left.
                double column = r == 0 ? FunctionRowIndent : 0.0;
                for (int i = 0; i < bucket.Count; i++)
                {
                    MatrixKey mk = bucket[i];

                    // The space bar is positioned explicitly after this pass (X..'.').
                    if (mk.Key == HostKey.Space)
                    {
                        spaceKey = mk;
                        spaceRow = r;
                        continue;
                    }

                    double width = mk.DisplayWidth > 0 ? mk.DisplayWidth / 10.0 : 1.0;
                    keys.Add(ToKeyDefinition(mk, r, column, width));

                    if (mk.Key == HostKey.X) xLeftOfX = column;
                    if (mk.Key == HostKey.OemPeriod) xRightOfPeriod = column + width;

                    column += width;
                }
            }

            // Space bar spans from the X key's left edge to the period key's right edge,
            // exactly as on the real machine.
            if (spaceKey is MatrixKey sk)
            {
                double spaceLeft = xLeftOfX >= 0.0 ? xLeftOfX : 3.0;
                double spaceWidth = (xRightOfPeriod > spaceLeft)
                    ? xRightOfPeriod - spaceLeft
                    : (sk.DisplayWidth > 0 ? sk.DisplayWidth / 10.0 : 8.0);
                keys.Add(ToKeyDefinition(sk, spaceRow, spaceLeft, spaceWidth));
            }

            // Non-matrix decoration keys (BREAK) carry their own absolute column.
            for (int i = 0; i < DecorationKeys.Count; i++)
            {
                keys.Add(DecorationKeys[i]);
            }

            KeyboardSection section = new KeyboardSection("main", 0, 0, keys.ToArray());
            KeyboardLayout layout = new KeyboardLayout(id, id, new[] { section }, Indicators);
            return _masterKeypad ? layout : PlaceModelB(layout);
        }

        // The key places and colours of the Model B, measured on the photograph "BBC Micro Front Restored.jpg" of Wikimedia
        // Commons: black keys, orange-red function keys, dark brown cursor keys and COPY. The Master 128 has
        // another keyboard.
        private static KeyboardLayout PlaceModelB(KeyboardLayout layout)
        {
            return new KeyTops(layout, "#2B2C2A")
                .Row(0, 2.5, "f0 f1 f2 f3 f4 f5 f6 f7 f8 f9 BREAK")
                .Key("ESC", 1, 0.25, print: "ESCAPE").Row(1, 1.25, "1 2 3 4 5 6 7 8 9 0 - ^ \\ ← →")
                .Key("TAB", 2, 0.25, 1.5).Row(2, 1.75, "Q W E R T Y U I O P @ [ _ ↑ ↓")
                .Key("CAPS LOCK", 3, 0).Row(3, 1, "CTRL A S D F G H J K L ; : ]").Key("RETURN", 3, 14, 2)
                .Key("SHIFT LOCK", 4, 0).Key("SHIFT", 4, 1, 1.5).Row(4, 2.5, "Z X C V B N M , . /")
                    .Key("SHIFT", 4, 12.5, 1.5).Row(4, 14, "DELETE COPY")
                .Key("SPACE", 5, 3.5, 8, print: string.Empty)
                .Paint("#B94F39", "f0 f1 f2 f3 f4 f5 f6 f7 f8 f9")
                .Paint("#3C3629", "← → ↑ ↓ COPY")
                .Look(new KeyboardLook("#D8D4C9", KeyLettering.Engraved) { PanelColor = "#594D47", ZeroWithStroke = true })
                .Build();
        }

        /// <summary>Insertion-sort a display-row bucket by ascending <see cref="MatrixKey.DisplayColumn"/>.</summary>
        /// <param name="keys">The keys in one display row.</param>
        private static void SortByDisplayColumn(List<MatrixKey> keys)
        {
            for (int i = 1; i < keys.Count; i++)
            {
                MatrixKey current = keys[i];
                int j = i - 1;
                while (j >= 0 && keys[j].DisplayColumn > current.DisplayColumn)
                {
                    keys[j + 1] = keys[j];
                    j--;
                }
                keys[j + 1] = current;
            }
        }
    }
}
