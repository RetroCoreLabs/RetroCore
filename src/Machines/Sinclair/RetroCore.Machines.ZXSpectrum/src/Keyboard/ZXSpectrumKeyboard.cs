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

namespace RetroCore.Machines.ZXSpectrum.Keyboard
{
    /// <summary>
    /// The ZX Spectrum 8×5 keyboard matrix, scanned via port $FE: the high
    /// address byte (A8-A15) selects one or more of 8 half-rows (active low) and
    /// the read returns 5 column bits (bits 0-4, active low) for the selected
    /// rows ANDed together.
    /// </summary>
    /// <remarks>
    /// Electrical matrix (column 0-4 × row 0-7), as wired to the address lines
    /// (lifted from the legacy port, SpeccyMachine.cs:386-404):
    /// <code>
    ///   Row (addr line)  col0        col1   col2  col3  col4
    ///   0  ($FEFE / A8)  CAPS SHIFT  Z      X     C     V
    ///   1  ($FDFE / A9)  A           S      D     F     G
    ///   2  ($FBFE / A10) Q           W      E     R     T
    ///   3  ($F7FE / A11) 1           2      3     4     5
    ///   4  ($EFFE / A12) 0           9      8     7     6
    ///   5  ($DFFE / A13) P           O      I     U     Y
    ///   6  ($BFFE / A14) ENTER       L      K     J     H
    ///   7  ($7FFE / A15) SPACE       SYM    M     N     B
    /// </code>
    /// The physical (on-screen) keyboard does NOT match the electrical matrix, so
    /// display coordinates are supplied for a faithful 4-row virtual keyboard.
    /// </remarks>
    // A key matrix, not a chip: no maker, part number or year is stated.
    // "The keyboard is divided up into 8 half-rows of 5 keys each", with the port address of each: ZX Spectrum +3 manual,
    // chapter 8, part 23. "an 8 x 5 matrix" between the ULA and the address lines A15 to A8: ZX Spectrum 48K Service Manual,
    // section 5.3.
    [Chip(0,
        Name = "Keyboard matrix",
        Description = "The key matrix of the ZX Spectrum, 8 half rows of 5 keys, read on port $FE: address lines A8 to A15 pick the half rows.")]
    public sealed class ZXSpectrumKeyboard : MatrixKeyboardBase
    {
        private const int ColumnCount = 5;
        private const int RowCount = 8;

        // Columns closed by a joystick interface wired to the keyboard lines (Interface 2, cursor
        // interface), one mask per half-row, bit N = column N closed. Read like a key.
        private readonly byte[] _joystickLines = new byte[RowCount];

        /// <summary>Build the ZX Spectrum keyboard matrix with display metadata for the virtual keyboard.</summary>
        public ZXSpectrumKeyboard() : base(ColumnCount, RowCount)
        {
            Name = "ZX-Spectrum-Keyboard";

            // ── Display row 0: digit row 1 2 3 4 5 6 7 8 9 0 ──
            AddKey(0, 3, HostKey.D1, '1', '\0', "1", 0, 0, 10);
            AddKey(1, 3, HostKey.D2, '2', '\0', "2", 0, 1, 10);
            AddKey(2, 3, HostKey.D3, '3', '\0', "3", 0, 2, 10);
            AddKey(3, 3, HostKey.D4, '4', '\0', "4", 0, 3, 10);
            AddKey(4, 3, HostKey.D5, '5', '\0', "5", 0, 4, 10);
            AddKey(4, 4, HostKey.D6, '6', '\0', "6", 0, 5, 10);
            AddKey(3, 4, HostKey.D7, '7', '\0', "7", 0, 6, 10);
            AddKey(2, 4, HostKey.D8, '8', '\0', "8", 0, 7, 10);
            AddKey(1, 4, HostKey.D9, '9', '\0', "9", 0, 8, 10);
            AddKey(0, 4, HostKey.D0, '0', '\0', "0", 0, 9, 10);

            // ── Display row 1: Q W E R T Y U I O P ──
            AddKey(0, 2, HostKey.Q, 'q', '\0', "Q", 1, 0, 10);
            AddKey(1, 2, HostKey.W, 'w', '\0', "W", 1, 1, 10);
            AddKey(2, 2, HostKey.E, 'e', '\0', "E", 1, 2, 10);
            AddKey(3, 2, HostKey.R, 'r', '\0', "R", 1, 3, 10);
            AddKey(4, 2, HostKey.T, 't', '\0', "T", 1, 4, 10);
            AddKey(4, 5, HostKey.Y, 'y', '\0', "Y", 1, 5, 10);
            AddKey(3, 5, HostKey.U, 'u', '\0', "U", 1, 6, 10);
            AddKey(2, 5, HostKey.I, 'i', '\0', "I", 1, 7, 10);
            AddKey(1, 5, HostKey.O, 'o', '\0', "O", 1, 8, 10);
            AddKey(0, 5, HostKey.P, 'p', '\0', "P", 1, 9, 10);

            // ── Display row 2: A S D F G H J K L ENTER ──
            AddKey(0, 1, HostKey.A, 'a', '\0', "A", 2, 0, 10);
            AddKey(1, 1, HostKey.S, 's', '\0', "S", 2, 1, 10);
            AddKey(2, 1, HostKey.D, 'd', '\0', "D", 2, 2, 10);
            AddKey(3, 1, HostKey.F, 'f', '\0', "F", 2, 3, 10);
            AddKey(4, 1, HostKey.G, 'g', '\0', "G", 2, 4, 10);
            AddKey(4, 6, HostKey.H, 'h', '\0', "H", 2, 5, 10);
            AddKey(3, 6, HostKey.J, 'j', '\0', "J", 2, 6, 10);
            AddKey(2, 6, HostKey.K, 'k', '\0', "K", 2, 7, 10);
            AddKey(1, 6, HostKey.L, 'l', '\0', "L", 2, 8, 10);
            AddKey(0, 6, HostKey.Return, '\r', '\0', "ENTER", 2, 9, 15);

            // ── Display row 3: CAPS SHIFT, Z X C V B N M, SYMBOL SHIFT, SPACE ──
            AddKey(0, 0, HostKey.LeftShift, '\0', '\0', "CAPS", 3, 0, 15);
            AddKey(1, 0, HostKey.Z, 'z', '\0', "Z", 3, 1, 10);
            AddKey(2, 0, HostKey.X, 'x', '\0', "X", 3, 2, 10);
            AddKey(3, 0, HostKey.C, 'c', '\0', "C", 3, 3, 10);
            AddKey(4, 0, HostKey.V, 'v', '\0', "V", 3, 4, 10);
            AddKey(4, 7, HostKey.B, 'b', '\0', "B", 3, 5, 10);
            AddKey(3, 7, HostKey.N, 'n', '\0', "N", 3, 6, 10);
            AddKey(2, 7, HostKey.M, 'm', '\0', "M", 3, 7, 10);
            AddKey(1, 7, HostKey.RightCtrl, '\0', '\0', "SYM", 3, 8, 15);
            AddKey(0, 7, HostKey.Space, ' ', '\0', "SPACE", 3, 9, 20);

            // PC modifier mapping:
            //   Left Shift  -> CAPS SHIFT  (HostKey.LeftShift IS the CAPS cell, added above)
            //   Right Shift -> SYMBOL SHIFT
            //   PC Space    -> BREAK SPACE (HostKey.Space IS the space cell, added above)
            // The CTRL / Left-Alt keys also reach SYMBOL SHIFT as convenient extras.
            AddHostKeyAlias(HostKey.RightShift, HostKey.RightCtrl);   // Right Shift -> SYMBOL SHIFT cell
            AddHostKeyAlias(HostKey.LeftCtrl, HostKey.RightCtrl);
            AddHostKeyAlias(HostKey.LeftAlt, HostKey.RightCtrl);
            AddHostKeyAlias(HostKey.NumPadEnter, HostKey.Return);     // numpad Enter -> ENTER (main Enter already maps via HostKey.Return)

            // CAPS SHIFT is the SHIFT cell; uppercase letters paste via Shift synthesis.
            SetShiftKey(HostKey.LeftShift);
            AddUppercaseLetterAsShifted();

            // SYMBOL SHIFT is the matrix "ctrl" cell. Register the single-character
            // symbol-shift symbols so typing them on the PC (Shift+1 = '!', etc.)
            // maps to SYMBOL SHIFT + the base key — the chord the ZX needs.
            // Layout-independent: it keys off the produced CHARACTER, not the PC key.
            SetCtrlKey(HostKey.RightCtrl);
            AddSymbolShiftChar('!', HostKey.D1, 0, 3);
            AddSymbolShiftChar('@', HostKey.D2, 1, 3);
            AddSymbolShiftChar('#', HostKey.D3, 2, 3);
            AddSymbolShiftChar('$', HostKey.D4, 3, 3);
            AddSymbolShiftChar('%', HostKey.D5, 4, 3);
            AddSymbolShiftChar('&', HostKey.D6, 4, 4);
            AddSymbolShiftChar('\'', HostKey.D7, 3, 4);
            AddSymbolShiftChar('(', HostKey.D8, 2, 4);
            AddSymbolShiftChar(')', HostKey.D9, 1, 4);
            AddSymbolShiftChar('_', HostKey.D0, 0, 4);
            AddSymbolShiftChar(';', HostKey.O, 1, 5);
            AddSymbolShiftChar('"', HostKey.P, 0, 5);
            AddSymbolShiftChar(':', HostKey.Z, 1, 0);
            AddSymbolShiftChar('£', HostKey.X, 2, 0);
            AddSymbolShiftChar('?', HostKey.C, 3, 0);
            AddSymbolShiftChar('/', HostKey.V, 4, 0);
            AddSymbolShiftChar('*', HostKey.B, 4, 7);
            AddSymbolShiftChar(',', HostKey.N, 3, 7);
            AddSymbolShiftChar('.', HostKey.M, 2, 7);
            // The symbol-shift symbols of the R T and H J K L keys (the red legends, the qsym and
            // asym rows of the key layout below). Missing before 2026-11-18: a typed "+" was lost.
            AddSymbolShiftChar('<', HostKey.R, 3, 2);
            AddSymbolShiftChar('>', HostKey.T, 4, 2);
            AddSymbolShiftChar('^', HostKey.H, 4, 6);   // the up arrow, exponent
            AddSymbolShiftChar('-', HostKey.J, 3, 6);
            AddSymbolShiftChar('+', HostKey.K, 2, 6);
            AddSymbolShiftChar('=', HostKey.L, 1, 6);

            // The on-screen keyboard reads by physical position, not the scrambled matrix.
            LayoutByDisplayCoordinates = true;

            // Row-driven scan: the ZX ROM polls all 8 half-rows each keyboard pass.
            // Hold queued keys long enough for that slow poll to observe them.
            //
            // The same key typed twice needs the whole key-up gap (RequireFullIdleScans). Without
            // it the queue ends the gap as soon as the key's line is read again, which on the
            // Spectrum is the very next read (the ROM reads every half-row each pass), so the ROM
            // never sees the key up and the second press is lost: "1122" typed arrived as "12"
            // (measured 2026-11-18, test ZXSpectrumTypingTests.SameKeyTwice_ArrivesTwice). For a
            // repeated key the base class makes the gap at least ScansPerQueuedKey reads.
            OwnColumnObservationsRequired = 0;
            ScansPerQueuedKey = 40;
            IdleScansBetweenPresses = 16;
            RequireFullIdleScans = true;
        }

        // Register a single-character SYMBOL-SHIFT symbol: typing the character
        // (e.g. '!') presses the base key's cell AND the SYMBOL SHIFT (ctrl) cell,
        // exactly like SYMBOL SHIFT + <base> on the real keyboard. Re-uses the base
        // key's HostKey (same matrix cell), so KeyDown(base) and QueueChar(base char)
        // are unaffected.
        private void AddSymbolShiftChar(char symbol, HostKey baseKey, byte column, byte row)
        {
            AddKey(new MatrixKey(column, row, baseKey, '\0', '\0', symbol, string.Empty, 0, 0, 10));
        }

        /// <summary>
        /// Scan the matrix for a port $FE read. <paramref name="rowSelect"/> is the
        /// high address byte (A8-A15): each clear bit selects that half-row. Returns
        /// the 5 column bits (bits 0-4, active low) for every selected row ANDed
        /// together; bits 5-7 are returned as 0 here (the ULA adds the EAR / unused
        /// bits).
        /// </summary>
        /// <param name="rowSelect">High address byte; bit N clear selects row N.</param>
        /// <returns>Active-low column data in bits 0-4.</returns>
        public byte ReadRows(byte rowSelect)
        {
            NotifyScanned();

            int cols = 0x1F;   // all columns released (active low)
            for (int row = 0; row < RowCount; row++)
            {
                if ((rowSelect & (1 << row)) != 0) continue;   // row not selected

                int pressed = _joystickLines[row];
                for (int col = 0; col < ColumnCount; col++)
                {
                    if (IsCellPressed(col, row)) pressed |= (1 << col);
                }
                cols &= (~pressed) & 0x1F;
            }
            return (byte)(cols & 0x1F);
        }

        // ── Virtual keyboard — the full ZX Spectrum 48K face ────────────────
        //
        // Every key carries up to five legend zones, matching the iconic rubber
        // keyboard: the Extended-mode token ABOVE the cap, the main character +
        // BASIC keyword + red Symbol-Shift symbol ON the cap, and the
        // Extended+Symbol-Shift token BELOW the cap. The number row additionally
        // shows the ink-colour name (in its own colour) and the CAPS-SHIFT editing
        // function above the cap.

        private const uint White = 0xFFE8E8E8;
        private const uint Red = 0xFFE05050;

        // The red on the keys themselves. On the photograph it is the same ink as on the black case and
        // hard to read against the blue-grey; here it is darker, so that it can be read.
        private const uint RedOnKey = 0xFF7C1008;
        private const uint Green = 0xFF5BC85B;

        private static KeyLegend Main(string t) => new KeyLegend(t, LegendPosition.Center, KeyModifier.None, LegendStyle.Normal, null, White);
        private static KeyLegend Letter(string t) => new KeyLegend(t, LegendPosition.TopLeft, KeyModifier.None, LegendStyle.Normal, null, White);

        // The block graphics of keys 1 to 8 as they are printed: a white square in a white frame, without
        // the quarters the graphic fills with ink. Bit 0 is the upper right quarter, bit 1 the upper left,
        // bit 2 the lower right, bit 3 the lower left, as in the character codes 129 to 135; key 8 has none.
        private static byte[] BlockGraphic(int number)
        {
            int ink = number & 7;
            byte[] rows = new byte[8];
            rows[0] = rows[7] = 0xFF;
            for (int row = 1; row < 7; row++)
            {
                int half = row < 4 ? ink : ink >> 2;
                rows[row] = (byte)(0x81 | ((half & 1) == 0 ? 0x0E : 0) | ((half & 2) == 0 ? 0x70 : 0));
            }
            return rows;
        }

        private static KeyLegend Keyword(string t) => new KeyLegend(t, LegendPosition.BottomRight, KeyModifier.None, LegendStyle.Small, null, White);
        private static KeyLegend SymShift(string t) => new KeyLegend(t, LegendPosition.TopRight, KeyModifier.SymbolShift, LegendStyle.Small, null, RedOnKey);
        private static KeyLegend Above(string t, uint colour) => new KeyLegend(t, LegendPosition.AboveKey, KeyModifier.None, LegendStyle.Small, null, colour);
        private static KeyLegend Below(string t, uint colour) => new KeyLegend(t, LegendPosition.BelowKey, KeyModifier.None, LegendStyle.Small, null, colour);

        // Row Y positions (key-units) leave a gap above + below each cap for the
        // outside legends. Row 0 starts at 0.6 so its two above-lines clear the top.
        // The places from left to right and the blue-grey of the keys are measured on the photograph
        // "ZXSpectrum48k.jpg" of Wikimedia Commons.
        private const string KeyColour = "#617F77";
        private const double RowNum = 0.6;
        private const double RowQ = 2.45;
        private const double RowA = 4.30;
        private const double RowZ = 6.15;

        /// <summary>
        /// Builds the full ZX Spectrum 48K on-screen keyboard with every printed
        /// legend (keyword, symbol-shift, extended-mode, extended+symbol-shift, and
        /// the number-row colour / editing labels), colour-coded like the real
        /// rubber keyboard.
        /// </summary>
        /// <param name="name">Display name for the layout (defaults to "ZX Spectrum").</param>
        /// <returns>A richly-legended <see cref="KeyboardLayout"/>.</returns>
        public override KeyboardLayout BuildKeyboardLayout(string? name = null)
        {
            List<KeyDefinition> keys = new List<KeyDefinition>(40);

            // ── Number row ──
            string[] dig = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
            char[] digc = { '1', '2', '3', '4', '5', '6', '7', '8', '9', '0' };
            int[] nrow = { 3, 3, 3, 3, 3, 4, 4, 4, 4, 4 };
            int[] ncol = { 0, 1, 2, 3, 4, 4, 3, 2, 1, 0 };
            string[] colName = { "BLUE", "RED", "MAGENTA", "GREEN", "CYAN", "YELLOW", "WHITE", "", "", "BLACK" };
            uint[] colCol = { 0xFF5070FF, 0xFFE04040, 0xFFD050E0, 0xFF50C050, 0xFF50C0C0, 0xFFE0D040, 0xFFFFFFFF, 0, 0, 0xFF000000 };   // BLACK is black in a white field
            string[] edit = { "EDIT", "CAPS LOCK", "TRUE VIDEO", "INV. VIDEO", "⇦", "⇩", "⇧", "⇨", "GRAPHICS", "DELETE" };
            string[] nsym = { "!", "@", "#", "$", "%", "&", "'", "(", ")", "_" };
            string[] nbel = { "DEF FN", "FN", "LINE", "OPEN #", "CLOSE #", "MOVE", "ERASE", "POINT", "CAT", "FORMAT" };
            for (int i = 0; i < 10; i++)
            {
                List<KeyLegend> lg = new List<KeyLegend> { Letter(dig[i]), new KeyLegend(nsym[i], LegendPosition.BottomRight, KeyModifier.SymbolShift, LegendStyle.Small, null, RedOnKey) };
                if (i < 8) lg.Add(new KeyLegend("block graphic", LegendPosition.TopRight, KeyModifier.None, LegendStyle.Graphic, BlockGraphic(i + 1), White));
                lg.Add(Above(edit[i], White));                                  // closest above line
                if (colName[i].Length > 0) lg.Add(Above(colName[i], colCol[i])); // colour name, higher
                lg.Add(Below(nbel[i], Red));
                keys.Add(new KeyDefinition(RowNum, i, 1.0, 1.0, KeyCategory.Alphanumeric, KeyRenderMode.MultiLegend,
                    null, KeyModifier.None, lg, new[] { KeyOutput.Char(digc[i]) }, nrow[i], ncol[i]));
            }

            // ── Q row ──
            string[] qch = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P" };
            char[] qc = { 'q', 'w', 'e', 'r', 't', 'y', 'u', 'i', 'o', 'p' };
            int[] qrow = { 2, 2, 2, 2, 2, 5, 5, 5, 5, 5 };
            int[] qcol = { 0, 1, 2, 3, 4, 4, 3, 2, 1, 0 };
            string[] qkw = { "PLOT", "DRAW", "REM", "RUN", "RAND", "RETURN", "IF", "INPUT", "POKE", "PRINT" };
            string[] qsym = { "<=", "<>", ">=", "<", ">", "AND", "OR", "AT", ";", "\"" };
            string[] qabv = { "SIN", "COS", "TAN", "INT", "RND", "STR$", "CHR$", "CODE", "PEEK", "TAB" };
            string[] qbel = { "ASN", "ACS", "ATN", "VERIFY", "MERGE", "[", "]", "IN", "OUT", "(C)" };
            AddLetterRow(keys, RowQ, 0.5, qch, qc, qrow, qcol, qkw, qsym, qabv, Red, qbel);

            // ── A row (A..L + ENTER) ──
            string[] ach = { "A", "S", "D", "F", "G", "H", "J", "K", "L" };
            char[] acc = { 'a', 's', 'd', 'f', 'g', 'h', 'j', 'k', 'l' };
            int[] arow = { 1, 1, 1, 1, 1, 6, 6, 6, 6 };
            int[] acol = { 0, 1, 2, 3, 4, 4, 3, 2, 1 };
            string[] akw = { "NEW", "SAVE", "DIM", "FOR", "GOTO", "GOSUB", "LOAD", "LIST", "LET" };
            string[] asym = { "STOP", "NOT", "STEP", "TO", "THEN", "↑", "-", "+", "=" };
            string[] aabv = { "READ", "RESTORE", "DATA", "SGN", "ABS", "SQR", "VAL", "LEN", "USR" };
            string[] abel = { "~", "|", "\\", "{", "}", "CIRCLE", "VAL$", "SCREEN$", "ATTR" };
            AddLetterRow(keys, RowA, 0.75, ach, acc, arow, acol, akw, asym, aabv, Green, abel);
            // ENTER emits the carriage-return CHARACTER (not a HostKey) so it takes
            // the same Text -> QueueChar path the letter keys use — which is the one
            // that actually reaches this matrix machine. The matrix maps '\r' to the
            // ENTER cell (row 6, col 0).
            keys.Add(new KeyDefinition(RowA, 9.75, 1.25, 1.0, KeyCategory.Special, KeyRenderMode.Text,
                null, KeyModifier.None, new List<KeyLegend> { Main("ENTER") }, new[] { KeyOutput.Char('\r') }, 6, 0));

            // ── Z row (CAPS SHIFT + Z..M + SYM SHIFT + BREAK SPACE) ──
            keys.Add(new KeyDefinition(RowZ, 0.0, 1.25, 1.0, KeyCategory.Modifier, KeyRenderMode.Text,
                null, KeyModifier.Shift, new List<KeyLegend> { new KeyLegend("CAPS\nSHIFT", LegendPosition.Center, KeyModifier.None, LegendStyle.Normal, null, White) },
                new[] { KeyOutput.Host(HostKey.LeftShift) }, 0, 0));   // Host output -> latch holds the CAPS cell

            string[] zch = { "Z", "X", "C", "V", "B", "N", "M" };
            char[] zc = { 'z', 'x', 'c', 'v', 'b', 'n', 'm' };
            int[] zrow = { 0, 0, 0, 0, 7, 7, 7 };
            int[] zcol = { 1, 2, 3, 4, 4, 3, 2 };
            string[] zkw = { "COPY", "CLEAR", "CONT", "CLS", "BORDER", "NEXT", "PAUSE" };
            string[] zsym = { ":", "£", "?", "/", "*", ",", "." };
            string[] zabv = { "LN", "EXP", "LPRINT", "LLIST", "BIN", "INKEY$", "PI" };
            string[] zbel = { "BEEP", "INK", "PAPER", "FLASH", "BRIGHT", "OVER", "INVERSE" };
            for (int i = 0; i < 7; i++)
            {
                List<KeyLegend> lg = new List<KeyLegend> { Letter(zch[i]), Keyword(zkw[i]), SymShift(zsym[i]), Above(zabv[i], Green), Below(zbel[i], Red) };
                keys.Add(new KeyDefinition(RowZ, 1.25 + i, 1.0, 1.0, KeyCategory.Alphanumeric, KeyRenderMode.MultiLegend,
                    null, KeyModifier.None, lg, new[] { KeyOutput.Char(zc[i]) }, zrow[i], zcol[i]));
            }

            keys.Add(new KeyDefinition(RowZ, 8.25, 1.0, 1.0, KeyCategory.Modifier, KeyRenderMode.Text,
                null, KeyModifier.SymbolShift, new List<KeyLegend> { new KeyLegend("SYM\nSHIFT", LegendPosition.Center, KeyModifier.None, LegendStyle.Normal, null, RedOnKey) },
                new[] { KeyOutput.Host(HostKey.RightCtrl) }, 7, 1));   // Host output -> latch holds the SYMBOL SHIFT cell
            keys.Add(new KeyDefinition(RowZ, 9.25, 1.75, 1.0, KeyCategory.System, KeyRenderMode.Text,
                null, KeyModifier.None, new List<KeyLegend> { new KeyLegend("BREAK\nSPACE", LegendPosition.Center, KeyModifier.None, LegendStyle.Normal, null, White) },
                new[] { KeyOutput.Char(' ') }, 7, 0));

            KeyboardSection section = new KeyboardSection("main", 0, 0, keys.ToArray());
            return new KeyTops(new KeyboardLayout(name ?? "ZX Spectrum", name ?? "ZX Spectrum", new[] { section }), KeyColour)
                .Look(new KeyboardLook("#1B1B1D", KeyLettering.PlainBold)
                {
                    CapStyle = KeyCapStyle.Flat,
                    ZeroWithStroke = true,
                    Stripes = new[] { "#D8232A", "#F5D90A", "#3FAE49", "#29ABE2" },
                })
                .Build();
        }

        // Build one letter row: main char + keyword + red symbol-shift + above
        // extended token (aboveColour) + below extended+symbol-shift token (red).
        private static void AddLetterRow(List<KeyDefinition> keys, double row, double indent,
            string[] ch, char[] outc, int[] mrow, int[] mcol, string[] kw, string[] sym, string[] abv, uint aboveColour, string[] bel)
        {
            for (int i = 0; i < ch.Length; i++)
            {
                List<KeyLegend> lg = new List<KeyLegend>
                {
                    Letter(ch[i]), Keyword(kw[i]), SymShift(sym[i]), Above(abv[i], aboveColour), Below(bel[i], Red)
                };
                keys.Add(new KeyDefinition(row, indent + i, 1.0, 1.0, KeyCategory.Alphanumeric, KeyRenderMode.MultiLegend,
                    null, KeyModifier.None, lg, new[] { KeyOutput.Char(outc[i]) }, mrow[i], mcol[i]));
            }
        }

        /// <summary>
        /// Like <see cref="ReadRows"/> but WITHOUT calling <c>NotifyScanned</c> —
        /// a debug-safe peek for the Cli <c>chip.read</c> browser that must not
        /// advance the paste queue.
        /// </summary>
        /// <param name="rowSelect">High address byte; bit N clear selects row N.</param>
        /// <returns>Active-low column data in bits 0-4.</returns>
        public byte PeekRows(byte rowSelect)
        {
            int cols = 0x1F;
            for (int row = 0; row < RowCount; row++)
            {
                if ((rowSelect & (1 << row)) != 0) continue;

                int pressed = _joystickLines[row];
                for (int col = 0; col < ColumnCount; col++)
                {
                    if (IsCellPressed(col, row)) pressed |= (1 << col);
                }
                cols &= (~pressed) & 0x1F;
            }
            return (byte)(cols & 0x1F);
        }

        /// <summary>
        /// Sets the columns a joystick interface closes on one half-row, the way a switch wired
        /// between the row and the column lines would.
        /// </summary>
        /// <param name="row">
        /// The half-row, 0 ($FEFE) to 7 ($7FFE).
        /// </param>
        /// <param name="columns">
        /// Bit N set = column N closed (bits 0 to 4).
        /// </param>
        public void SetJoystickLines(int row, byte columns)
        {
            _joystickLines[row] = (byte)(columns & 0x1F);
        }

        /// <summary>True when any host key mapped to matrix cell (<paramref name="col"/>, <paramref name="row"/>) is currently pressed.</summary>
        private bool IsCellPressed(int col, int row)
        {
            for (int i = 0; i < Keys.Count; i++)
            {
                MatrixKey k = Keys[i];
                if (k.Column == col && k.Row == row && IsPressed(k.Key)) return true;
            }
            return false;
        }
    }
}
