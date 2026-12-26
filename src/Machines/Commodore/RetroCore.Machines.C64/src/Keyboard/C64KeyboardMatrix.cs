//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.C64.Keyboard
{
    /// <summary>
    /// Commodore 64 keyboard matrix — 8 columns (CIA1 Port A outputs, <c>$DC00</c>)
    /// by 8 rows (CIA1 Port B inputs, <c>$DC01</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The KERNAL's SCNKEY routine drives one column low on Port A and reads the
    /// row byte back from Port B; a pressed key pulls its row bit to 0. This class
    /// models that with <see cref="MatrixKeyboardBase.SetKeyboardColumn(byte)"/>
    /// (fed from Port A writes) and <see cref="MatrixKeyboardBase.ReadKeyboardRow"/>
    /// (returned on Port B reads), so <c>column</c> = the Port A bit and
    /// <c>row</c> = the Port B bit.
    /// </para>
    /// <para><b>Matrix (column = PA select, row = PB sense):</b></para>
    /// <code>
    ///        PA0    PA1    PA2    PA3    PA4    PA5    PA6    PA7
    ///  PB0  DEL     3      5      7      9      +      £      1
    ///  PB1  RETN    W      R      Y      I      P      *      ←
    ///  PB2  CSR→    A      D      G      J      L      ;     CTRL
    ///  PB3  F7      4      6      8      0      -     HOME    2
    ///  PB4  F1      Z      C      B      M      .    RSHIFT SPACE
    ///  PB5  F3      S      F      H      K      :      =     C=
    ///  PB6  F5      E      T      U      O      @      ↑      Q
    ///  PB7  CSR↓  LSHIFT   X      V      N      ,      /   RUN/STOP
    /// </code>
    /// <para>
    /// Layout reference: <c>http://sta.c64.org/cbm64kbdlay.html</c> /
    /// <c>https://www.c64-wiki.com/wiki/Keyboard</c>.
    /// </para>
    /// <para>
    /// Printable characters typed on the host arrive layout-correct through
    /// <see cref="MatrixKeyboardBase.QueueChar(char)"/> (the SDL TEXTINPUT path),
    /// so the symbol cells carry full unshifted / shifted character metadata and
    /// the Shift cell is registered for the queue's shift-synthesis. Raw physical
    /// keys (Return, cursor, function keys, Backspace, modifiers) come through
    /// <see cref="MatrixKeyboardBase.KeyDown(HostKey)"/> / <c>KeyUp</c>.
    /// </para>
    /// </remarks>
    public sealed class C64KeyboardMatrix : MatrixKeyboardBase
    {
        // C64 character ROM (uppercase/graphics charset in the first 2 KB), used to
        // draw the PETSCII graphic symbols on the front of the letter keys. Null
        // when no chargen was supplied (the keys then show only their letter).
        private readonly byte[]? _charGen;

        // SCREEN CODE of the Commodore (C=) graphic on each letter key A..Z.
        // Shift graphics are contiguous (Shift+letter screen code = letter+$40), but
        // the C= graphics are scattered per key in the KERNAL's commodore decode
        // table — these are C=+letter PETSCII ($A0-$BF) converted to a screen code
        // (subtract $40). E.g. C=+A = PETSCII $B0 → screen $70.
        private static readonly byte[] CommodoreScreenCode =
        {
            0x70, 0x7F, 0x7C, 0x6C, 0x71, 0x7B, 0x65, 0x74, 0x62, 0x75, 0x61, 0x76, 0x67,
            0x6A, 0x79, 0x6F, 0x6B, 0x72, 0x6E, 0x63, 0x78, 0x7E, 0x73, 0x7D, 0x77, 0x6D
            //  A     B     C     D     E     F     G     H     I     J     K     L     M
            //  N     O     P     Q     R     S     T     U     V     W     X     Y     Z
        };

        /// <summary>
        /// Construct the C64 8x8 matrix with the default host-to-matrix mapping.
        /// </summary>
        public C64KeyboardMatrix(byte[]? charGen = null)
            : base(columns: 8, rows: 8)
        {
            Name = "C64 Keyboard";
            _charGen = charGen;

            // The KERNAL's SCNKEY scans all 8 columns in one rapid IRQ burst
            // (8+ CIA1 Port B reads back-to-back), then idles ~1/60 s. The
            // per-column observation gate is the WRONG model here: it releases a
            // queued key inside the very NotifyScanned that satisfies it — before
            // that same read returns the row — so the KERNAL can miss the key on
            // the exact scan it would have registered it. Instead hold each queued
            // key by raw scan count across ~2 whole SCNKEY frames (≈9 reads/frame),
            // guaranteeing the KERNAL reads its column while pressed. Held only ~2
            // frames so the ~0.5 s auto-repeat never trips.
            OwnColumnObservationsRequired = 0;
            ScansPerQueuedKey = 20;
            // Release gap of ~1.3 frames so back-to-back identical cells (the "LL"
            // in "HELLO", "OO" in "BOOT") give the KERNAL a full all-keys-up scan
            // between the two presses.
            IdleScansBetweenPresses = 12;

            // The electrical matrix scrambles the physical key arrangement (matrix
            // row PB0 is DEL/3/5/7/9/+/£/1), so render the on-screen keyboard from
            // each key's physical DisplayRow / DisplayColumn instead.
            LayoutByDisplayCoordinates = true;

            PopulateMatrix();

            // Shift / Ctrl cells for the paste-queue modifier synthesis.
            SetShiftKey(HostKey.LeftShift);
            SetCtrlKey(HostKey.LeftCtrl);

            // The C64's default (uppercase/graphics) character set renders A–Z
            // from the unshifted letter cells. Alias lowercase a–z to the same
            // cells so pasting mixed-case text types the same keystrokes — the
            // glyph is uppercase either way in the power-on character set.
            AddLowercaseLetterAliases();
        }

        /// <summary>
        /// The rows that the pressed keys pull low, without counting as a scan of the keyboard.
        /// </summary>
        /// <param name="columnMask">The column lines (0 = selected).</param>
        /// <returns>One bit per row, 0 = key down.</returns>
        public byte PeekRows(byte columnMask)
        {
            int pressed = 0;
            for (int column = 0; column < 8; column++)
            {
                if ((columnMask & (1 << column)) != 0) continue;
                for (int row = 0; row < 8; row++)
                {
                    if (PeekKey(column, row)) pressed |= 1 << row;
                }
            }
            return (byte)~pressed;
        }

        private void PopulateMatrix()
        {
            // Each key carries BOTH coordinate systems:
            //   electrical (column = PA select bit on $DC00, row = PB sense bit on
            //     $DC01) — drives the scan; the KERNAL decodes column*8 + row.
            //   display (DisplayRow, DisplayColumn) — the physical key position used
            //     to render the on-screen keyboard (see LayoutByDisplayCoordinates).
            // MatrixKey ctor args: (column, row, host, ansi, shifted, label,
            //   displayRow, displayColumn, displayWidth).

            // ── Physical row 0: ← 1 2 3 4 5 6 7 8 9 0 + - £ HOME INST/DEL  F1 ──
            AddKey(new MatrixKey(7, 1, HostKey.Oem102, '_', '\0', "←", 0, 0, 10));
            AddKey(new MatrixKey(7, 0, HostKey.D1, '1', '!', "1", 0, 1, 10));
            AddKey(new MatrixKey(7, 3, HostKey.D2, '2', '"', "2", 0, 2, 10));
            AddKey(new MatrixKey(1, 0, HostKey.D3, '3', '#', "3", 0, 3, 10));
            AddKey(new MatrixKey(1, 3, HostKey.D4, '4', '$', "4", 0, 4, 10));
            AddKey(new MatrixKey(2, 0, HostKey.D5, '5', '%', "5", 0, 5, 10));
            AddKey(new MatrixKey(2, 3, HostKey.D6, '6', '&', "6", 0, 6, 10));
            AddKey(new MatrixKey(3, 0, HostKey.D7, '7', '\'', "7", 0, 7, 10));
            AddKey(new MatrixKey(3, 3, HostKey.D8, '8', '(', "8", 0, 8, 10));
            AddKey(new MatrixKey(4, 0, HostKey.D9, '9', ')', "9", 0, 9, 10));
            AddKey(new MatrixKey(4, 3, HostKey.D0, '0', '\0', "0", 0, 10, 10));
            AddKey(new MatrixKey(5, 0, HostKey.Add, '+', '\0', "+", 0, 11, 10));
            AddKey(new MatrixKey(5, 3, HostKey.OemMinus, '-', '\0', "-", 0, 12, 10));
            AddKey(new MatrixKey(6, 0, HostKey.Oem5, '\0', '\0', "£", 0, 13, 10));
            // CLR/HOME and INST/DEL carry their PETSCII control codes as ansi
            // (unshifted) / shifted chars — HOME $13 / CLR $93, DEL $14 / INST $94 —
            // so the on-screen keyboard plays them through the held QueueChar path
            // (the momentary host-key path is too brief for the KERNAL to register on
            // the C64; the cursor keys above use the same technique). Shift is decoded
            // by the KERNAL from the held Shift cell (HOME->CLR, DEL->INST).
            AddKey(new MatrixKey(6, 3, HostKey.Home, (char)0x13, (char)0x93, "CLR\nHOME", 0, 14, 13));
            AddKey(new MatrixKey(0, 0, HostKey.Back, (char)0x14, (char)0x94, "INST\nDEL", 0, 15, 13));
            // Function keys carry their PETSCII codes (F1=$85..F7=$88, shifted
            // F2=$89..F8=$8C) so the on-screen rail can play F2/F4/F6/F8 via Shift.
            AddKey(new MatrixKey(0, 4, HostKey.F1, (char)0x85, (char)0x89, "F1", 0, 16, 12));

            // ── Physical row 1: CTRL Q W E R T Y U I O P @ * ↑  F3 ──
            AddKey(new MatrixKey(7, 2, HostKey.LeftCtrl, '\0', '\0', "CTRL", 1, 0, 14));
            AddKey(new MatrixKey(7, 6, HostKey.Q, 'Q', '\0', "Q", 1, 1, 10));
            AddKey(new MatrixKey(1, 1, HostKey.W, 'W', '\0', "W", 1, 2, 10));
            AddKey(new MatrixKey(1, 6, HostKey.E, 'E', '\0', "E", 1, 3, 10));
            AddKey(new MatrixKey(2, 1, HostKey.R, 'R', '\0', "R", 1, 4, 10));
            AddKey(new MatrixKey(2, 6, HostKey.T, 'T', '\0', "T", 1, 5, 10));
            AddKey(new MatrixKey(3, 1, HostKey.Y, 'Y', '\0', "Y", 1, 6, 10));
            AddKey(new MatrixKey(3, 6, HostKey.U, 'U', '\0', "U", 1, 7, 10));
            AddKey(new MatrixKey(4, 1, HostKey.I, 'I', '\0', "I", 1, 8, 10));
            AddKey(new MatrixKey(4, 6, HostKey.O, 'O', '\0', "O", 1, 9, 10));
            AddKey(new MatrixKey(5, 1, HostKey.P, 'P', '\0', "P", 1, 10, 10));
            AddKey(new MatrixKey(5, 6, HostKey.Oem3, '@', '\0', "@", 1, 11, 10));
            AddKey(new MatrixKey(6, 1, HostKey.Multiply, '*', '\0', "*", 1, 12, 10));
            AddKey(new MatrixKey(6, 6, HostKey.Oem6, '^', '\0', "↑", 1, 13, 10));
            AddKey(new MatrixKey(0, 5, HostKey.F3, (char)0x86, (char)0x8A, "F3", 1, 14, 12));

            // ── Physical row 2: RUN/STOP A S D F G H J K L : ; = RETURN  F5 ──
            AddKey(new MatrixKey(7, 7, HostKey.Escape, '\0', '\0', "RUN\nSTOP", 2, 0, 12));
            AddKey(new MatrixKey(1, 2, HostKey.A, 'A', '\0', "A", 2, 1, 10));
            AddKey(new MatrixKey(1, 5, HostKey.S, 'S', '\0', "S", 2, 2, 10));
            AddKey(new MatrixKey(2, 2, HostKey.D, 'D', '\0', "D", 2, 3, 10));
            AddKey(new MatrixKey(2, 5, HostKey.F, 'F', '\0', "F", 2, 4, 10));
            AddKey(new MatrixKey(3, 2, HostKey.G, 'G', '\0', "G", 2, 5, 10));
            AddKey(new MatrixKey(3, 5, HostKey.H, 'H', '\0', "H", 2, 6, 10));
            AddKey(new MatrixKey(4, 2, HostKey.J, 'J', '\0', "J", 2, 7, 10));
            AddKey(new MatrixKey(4, 5, HostKey.K, 'K', '\0', "K", 2, 8, 10));
            AddKey(new MatrixKey(5, 2, HostKey.L, 'L', '\0', "L", 2, 9, 10));
            AddKey(new MatrixKey(5, 5, HostKey.Oem8, ':', '[', ":", 2, 10, 10));
            AddKey(new MatrixKey(6, 2, HostKey.Oem1, ';', ']', ";", 2, 11, 10));
            AddKey(new MatrixKey(6, 5, HostKey.OemPlus, '=', '\0', "=", 2, 12, 10));
            AddKey(new MatrixKey(0, 1, HostKey.Return, '\r', '\0', "RETURN", 2, 13, 18));
            AddKey(new MatrixKey(0, 6, HostKey.F5, (char)0x87, (char)0x8B, "F5", 2, 14, 12));

            // ── Physical row 3: C= SHIFT Z X C V B N M , . / SHIFT CSR↓ CSR→  F7 ──
            AddKey(new MatrixKey(7, 5, HostKey.Tab, '\0', '\0', "C=", 3, 0, 12));
            AddKey(new MatrixKey(1, 7, HostKey.LeftShift, '\0', '\0', "SHIFT", 3, 1, 16));
            AddKey(new MatrixKey(1, 4, HostKey.Z, 'Z', '\0', "Z", 3, 2, 10));
            AddKey(new MatrixKey(2, 7, HostKey.X, 'X', '\0', "X", 3, 3, 10));
            AddKey(new MatrixKey(2, 4, HostKey.C, 'C', '\0', "C", 3, 4, 10));
            AddKey(new MatrixKey(3, 7, HostKey.V, 'V', '\0', "V", 3, 5, 10));
            AddKey(new MatrixKey(3, 4, HostKey.B, 'B', '\0', "B", 3, 6, 10));
            AddKey(new MatrixKey(4, 7, HostKey.N, 'N', '\0', "N", 3, 7, 10));
            AddKey(new MatrixKey(4, 4, HostKey.M, 'M', '\0', "M", 3, 8, 10));
            AddKey(new MatrixKey(5, 7, HostKey.OemComma, ',', '<', ",", 3, 9, 10));
            AddKey(new MatrixKey(5, 4, HostKey.OemPeriod, '.', '>', ".", 3, 10, 10));
            AddKey(new MatrixKey(6, 7, HostKey.Oem2, '/', '?', "/", 3, 11, 10));
            // RIGHT SHIFT is a wide key on the real C64 (≈2.4 letter-key widths),
            // sitting between / and the cursor keys.
            AddKey(new MatrixKey(6, 4, HostKey.RightShift, '\0', '\0', "SHIFT", 3, 12, 24));
            // CSR cells carry the PETSCII cursor codes as ansi (unshifted) / shifted
            // chars so the on-screen keyboard plays them through the held QueueChar
            // path, and Shift flips direction (down↔up, right↔left).
            AddKey(new MatrixKey(0, 7, HostKey.Down, (char)0x11, (char)0x91, "↑↓", 3, 13, 11));
            AddKey(new MatrixKey(0, 2, HostKey.Right, (char)0x1D, (char)0x9D, "←→", 3, 14, 11));
            AddKey(new MatrixKey(0, 3, HostKey.F7, (char)0x88, (char)0x8C, "F7", 3, 15, 12));

            // ── Physical row 4: SPACE bar ──
            AddKey(new MatrixKey(7, 4, HostKey.Space, ' ', '\0', "SPACE", 4, 0, 80));

            // Right Ctrl is an alias of the CTRL cell — accepted by KeyDown but not
            // rendered as a second key on the virtual keyboard.
            AddHostKeyAlias(HostKey.RightCtrl, HostKey.LeftCtrl);

            // PC Backspace already maps to the C64 DEL cell via HostKey.Back.
        }

        /// <summary>
        /// Builds the C64 virtual keyboard as two sections: the main typewriter
        /// block and the four function keys stacked in a column on the far right —
        /// the way they sit on a real C64.
        /// </summary>
        /// <remarks>
        /// The generic single-section projection flows every key (including the
        /// function keys) inline at the end of its matrix row, so the F-keys land
        /// at different x positions per row and never line up. Splitting them into
        /// their own right-hand section, vertically aligned to the top four rows,
        /// reproduces the hardware. Shifted-symbol legends (the PETSCII <c>!</c>
        /// <c>"</c> <c>#</c> … on the number/symbol keys) come through unchanged
        /// because the per-key conversion is reused from the base.
        /// </remarks>
        /// <param name="name">Display name for the layout (defaults to the chip name).</param>
        /// <returns>A two-section layout reproducing the C64 keyboard.</returns>
        public override KeyboardLayout BuildKeyboardLayout(string? name = null)
        {
            string id = name ?? Name;

            int maxRow = 0;
            for (int i = 0; i < Keys.Count; i++)
            {
                if (Keys[i].DisplayRow > maxRow) maxRow = Keys[i].DisplayRow;
            }

            // Bucket the main keys by physical row; pull the function keys and the
            // space bar aside (they are positioned specially below).
            List<List<MatrixKey>> rows = new List<List<MatrixKey>>(maxRow + 1);
            for (int r = 0; r <= maxRow; r++)
            {
                rows.Add(new List<MatrixKey>());
            }
            MatrixKey?[] functionKeys = new MatrixKey?[4];   // F1, F3, F5, F7
            MatrixKey? spaceKey = null;

            for (int i = 0; i < Keys.Count; i++)
            {
                MatrixKey k = Keys[i];
                int fIndex = FunctionRailIndex(k.Key);
                if (fIndex >= 0)
                {
                    functionKeys[fIndex] = k;
                    continue;
                }
                if (k.Key == HostKey.Space)
                {
                    spaceKey = k;
                    continue;
                }
                rows[k.DisplayRow].Add(k);
            }

            // Main block: auto-flow each row left to right by key width, injecting
            // the two non-matrix keys (SHIFT LOCK after RUN/STOP, RESTORE after ↑).
            List<KeyDefinition> mainKeys = new List<KeyDefinition>(Keys.Count + 2);
            double mainWidth = 0.0;
            for (int r = 0; r <= maxRow; r++)
            {
                List<MatrixKey> bucket = rows[r];
                SortByDisplayColumn(bucket);

                double column = 0.0;
                for (int i = 0; i < bucket.Count; i++)
                {
                    MatrixKey mk = bucket[i];
                    double width = mk.DisplayWidth > 0 ? mk.DisplayWidth / 10.0 : 1.0;
                    mainKeys.Add(BuildMainKey(mk, r, column, width));
                    column += width;

                    if (r == 2 && mk.Key == HostKey.Escape)   // RUN/STOP → SHIFT LOCK
                    {
                        mainKeys.Add(BuildShiftLock(r, column, 1.2));
                        column += 1.2;
                    }
                }

                if (r == 1)   // right of ↑
                {
                    mainKeys.Add(BuildRestore(r, column, 1.6));
                    column += 1.6;
                }

                if (column > mainWidth) mainWidth = column;
            }

            // Space bar spans from under Z to under '.', centred below the block.
            if (spaceKey is MatrixKey sk)
            {
                mainKeys.Add(BuildSpace(sk, maxRow, 3.0, 8.0));
            }

            // Function rail: F1/F3/F5/F7 with F2/F4/F6/F8 sub-labels, stacked right.
            string[] shiftLabels = { "F2", "F4", "F6", "F8" };
            List<KeyDefinition> railKeys = new List<KeyDefinition>(4);
            for (int i = 0; i < functionKeys.Length; i++)
            {
                if (functionKeys[i] is MatrixKey fk)
                {
                    railKeys.Add(BuildFunctionKey(fk, i, shiftLabels[i]));
                }
            }

            KeyboardSection mainSection = new KeyboardSection("main", 0, 0, mainKeys.ToArray());
            KeyboardSection functionSection = new KeyboardSection("function", 0, mainWidth + 0.5, railKeys.ToArray());
            return new KeyboardLayout(id, id, new[] { mainSection, functionSection });
        }

        // F1→0, F3→1, F5→2, F7→3 (the rail order, top to bottom); -1 for any other key.
        private static int FunctionRailIndex(HostKey key) => key switch
        {
            HostKey.F1 => 0,
            HostKey.F3 => 1,
            HostKey.F5 => 2,
            HostKey.F7 => 3,
            _ => -1
        };

        // Builds one main-block key. The C64 model is fully matrix-driven: SHIFT,
        // CTRL and the Commodore key are MODIFIERS that hold their matrix cell, so
        // the KERNAL itself decodes every combination (Shift+A = spade, C=+A = the
        // Commodore graphic, Shift+CSR = up/left, Ctrl+key, Shift+number = symbol).
        // Ordinary keys therefore carry only their unshifted output — no per-key
        // Shift output — and the held modifier cell does the rest.
        private KeyDefinition BuildMainKey(MatrixKey mk, int row, double column, double width)
        {
            // ── Modifiers: latch and hold their matrix cell ──
            if (mk.Key == HostKey.LeftShift || mk.Key == HostKey.RightShift)
            {
                return Modifier(mk, row, column, width, KeyModifier.Shift, mk.Key);
            }
            if (mk.Key == HostKey.LeftCtrl)
            {
                return Modifier(mk, row, column, width, KeyModifier.Ctrl, HostKey.LeftCtrl);
            }
            if (mk.Key == HostKey.Tab)   // the Commodore (C=) key
            {
                return Modifier(mk, row, column, width, KeyModifier.Commodore, HostKey.Tab);
            }
            if (mk.Key == HostKey.Escape)   // RUN/STOP — sticky so RUN/STOP + RESTORE works with a mouse
            {
                return Modifier(mk, row, column, width, KeyModifier.Sticky, HostKey.Escape);
            }

            // ── Letters: the two character-ROM front graphics. On a real C64 keycap
            //    the SHIFT graphic is printed on the LEFT of the key front and the
            //    Commodore (C=) graphic on the RIGHT — so the spade (Shift+A) sits
            //    front-left and the C=+A graphic front-right. ──
            if (mk.AnsiChar >= 'A' && mk.AnsiChar <= 'Z')
            {
                List<KeyLegend> legends = new List<KeyLegend>(3)
                {
                    new KeyLegend(mk.Label, LegendPosition.Center)
                };
                int baseCode = mk.AnsiChar - 0x40;          // screen code of the letter (A=$01)
                byte[]? commodore = GlyphForScreenCode(CommodoreScreenCode[mk.AnsiChar - 'A']);
                byte[]? shifted = GlyphForScreenCode(baseCode + 0x40);
                if (commodore != null && shifted != null)
                {
                    // Shift graphic LEFT, Commodore graphic RIGHT (matches the hardware keycap).
                    legends.Add(new KeyLegend(string.Empty, LegendPosition.BottomLeft, KeyModifier.None, LegendStyle.Small, shifted));
                    legends.Add(new KeyLegend(string.Empty, LegendPosition.BottomRight, KeyModifier.None, LegendStyle.Small, commodore));
                }
                return new KeyDefinition(row, column, width, 1.0, KeyCategory.Alphanumeric,
                    KeyRenderMode.Text, null, KeyModifier.None, legends.ToArray(),
                    new[] { KeyOutput.Char(mk.AnsiChar) }, mk.Row, mk.Column);
            }

            // ── Any other char-producing key: one unshifted output. The symbol keys
            //    @ * ↑ + - carry PETSCII GRAPHICS on their key front (Shift graphic
            //    left, C= graphic right — same convention as the letters). Keys whose
            //    Shift simply yields another printable symbol (: → '[', ; → ']') show
            //    that symbol as a small top legend instead. There is deliberately no
            //    Shift output here — the held Shift / C= cell produces the graphic. ──
            if (mk.AnsiChar != '\0')
            {
                List<KeyLegend> legends = new List<KeyLegend>(3)
                {
                    new KeyLegend(mk.Label, LegendPosition.Center)
                };

                if (TryGetSymbolGraphics(mk.AnsiChar, out int shiftCode, out int cmdrCode))
                {
                    // Front graphics discovered from the booted KERNAL (Shift / C=).
                    byte[]? shiftGlyph = GlyphForScreenCode(shiftCode);
                    byte[]? cmdrGlyph = GlyphForScreenCode(cmdrCode);
                    if (shiftGlyph != null)
                    {
                        legends.Add(new KeyLegend(string.Empty, LegendPosition.BottomLeft, KeyModifier.None, LegendStyle.Small, shiftGlyph));
                    }
                    // ↑ produces π for both Shift and C=, so only show the second glyph
                    // when it actually differs from the Shift graphic.
                    if (cmdrGlyph != null && cmdrCode != shiftCode)
                    {
                        legends.Add(new KeyLegend(string.Empty, LegendPosition.BottomRight, KeyModifier.None, LegendStyle.Small, cmdrGlyph));
                    }
                }
                else if (mk.ShiftedChar >= 0x20 && mk.ShiftedChar < 0x7F)
                {
                    legends.Add(new KeyLegend(mk.ShiftedChar.ToString(), LegendPosition.Top, KeyModifier.Shift, LegendStyle.Small));
                }

                return new KeyDefinition(row, column, width, 1.0, KeyCategory.Alphanumeric,
                    KeyRenderMode.Text, null, KeyModifier.None, legends.ToArray(),
                    new[] { KeyOutput.Char(mk.AnsiChar) }, mk.Row, mk.Column);
            }

            // ── No character (RETURN, INST/DEL, CLR/HOME): a momentary host-key press ──
            return new KeyDefinition(row, column, width, 1.0, KeyCategory.Special,
                KeyRenderMode.Text, null, KeyModifier.None,
                new[] { new KeyLegend(mk.Label, LegendPosition.Center) },
                new[] { KeyOutput.Host(mk.Key) }, mk.Row, mk.Column);
        }

        // A modifier key (Shift / Ctrl / Commodore): latches the modifier AND holds
        // the matrix cell named by <paramref name="heldHostKey"/> so the guest's
        // keyboard decode sees the modifier pressed alongside the next key.
        private static KeyDefinition Modifier(MatrixKey mk, int row, double column, double width, KeyModifier modifier, HostKey heldHostKey)
        {
            return new KeyDefinition(row, column, width, 1.0, KeyCategory.Modifier,
                KeyRenderMode.Text, null, modifier,
                new[] { new KeyLegend(mk.Label, LegendPosition.Center) },
                new[] { KeyOutput.Host(heldHostKey) }, mk.Row, mk.Column);
        }

        // Front-graphic SCREEN CODES for the symbol keys that carry PETSCII graphics
        // on a real C64 keycap front (the keys @ * ↑ + - to the right of / below the
        // letter block). Values were read back from the booted KERNAL's keyboard
        // decode (Shift+key and C=+key), then converted to screen codes:
        //   @ : Shift $7A, C= $64        ↑ : Shift/C= $5E (π — both modifiers)
        //   * : Shift $40, C= $5F        + : Shift $5B, C= $66
        //   - : Shift $5D, C= $5C
        // Keys whose Shift yields an ordinary symbol (: → '[', ; → ']') are NOT here
        // — they show that symbol as a text legend instead.
        private static bool TryGetSymbolGraphics(char ansi, out int shiftCode, out int cmdrCode)
        {
            switch (ansi)
            {
                case '@': shiftCode = 0x7A; cmdrCode = 0x64; return true;
                case '*': shiftCode = 0x40; cmdrCode = 0x5F; return true;
                case '^': shiftCode = 0x5E; cmdrCode = 0x5E; return true;   // ↑ → π (both)
                case '+': shiftCode = 0x5B; cmdrCode = 0x66; return true;
                case '-': shiftCode = 0x5D; cmdrCode = 0x5C; return true;
                default: shiftCode = 0; cmdrCode = 0; return false;
            }
        }

        // Copy the 8x8 glyph (8 bytes, 1bpp, MSB = leftmost pixel) for a screen code
        // out of the uppercase/graphics charset (first 2 KB of the character ROM).
        private byte[]? GlyphForScreenCode(int screenCode)
        {
            if (_charGen == null) return null;
            int offset = screenCode * 8;
            if (offset < 0 || offset + 8 > _charGen.Length) return null;
            byte[] glyph = new byte[8];
            for (int i = 0; i < 8; i++) glyph[i] = _charGen[offset + i];
            return glyph;
        }

        // Wide, centred space bar (its matrix cell still backs the keystroke).
        private static KeyDefinition BuildSpace(MatrixKey mk, int row, double column, double width)
        {
            return new KeyDefinition(row, column, width, 1.0, KeyCategory.Special,
                KeyRenderMode.Text, null, KeyModifier.None,
                new[] { new KeyLegend("SPACE", LegendPosition.Center) },
                new[] { KeyOutput.Char(' ') }, mk.Row, mk.Column);
        }

        // RESTORE is not in the keyboard matrix — it is wired to the CPU NMI line,
        // which the machine raises from this host key.
        private static KeyDefinition BuildRestore(int row, double column, double width)
        {
            return new KeyDefinition(row, column, width, 1.0, KeyCategory.Special,
                KeyRenderMode.Text, null, KeyModifier.None,
                new[] { new KeyLegend("RESTORE", LegendPosition.Center) },
                new[] { KeyOutput.Host(HostKey.PageUp) }, -1, -1);
        }

        // SHIFT LOCK latches Shift and holds the left-Shift matrix cell, the way the
        // mechanical lock does on real hardware.
        private static KeyDefinition BuildShiftLock(int row, double column, double width)
        {
            return new KeyDefinition(row, column, width, 1.0, KeyCategory.Modifier,
                KeyRenderMode.Text, null, KeyModifier.Shift,
                new[] { new KeyLegend("SHIFT\nLOCK", LegendPosition.Center) },
                new[] { KeyOutput.Host(HostKey.LeftShift) }, -1, -1);
        }

        // Function rail key: F1 on top, the shifted name (F2) below. Only the
        // unshifted PETSCII is emitted — the held Shift cell yields F2/F4/F6/F8.
        private static KeyDefinition BuildFunctionKey(MatrixKey fk, int row, string shiftedLabel)
        {
            double width = fk.DisplayWidth > 0 ? fk.DisplayWidth / 10.0 : 1.2;
            return new KeyDefinition(row, 0.0, width, 1.0, KeyCategory.Special,
                KeyRenderMode.Text, null, KeyModifier.None,
                new[]
                {
                    new KeyLegend(fk.Label, LegendPosition.TopLeft),
                    new KeyLegend(shiftedLabel, LegendPosition.BottomLeft)
                },
                new[] { KeyOutput.Char(fk.AnsiChar) },
                fk.Row, fk.Column);
        }

        // Insertion sort by physical DisplayColumn (buckets are one row — tiny).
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
