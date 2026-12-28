//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.C128.Keyboard
{
    /// <summary>
    /// Commodore 128 standard keyboard matrix — 8 columns (CIA1 Port A outputs,
    /// <c>$DC00</c>) by 8 rows (CIA1 Port B inputs, <c>$DC01</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The C128's standard typewriter block is electrically identical to the C64's
    /// 8x8 matrix on CIA1, so the same column/row cell assignments (and therefore the
    /// same KERNAL decode index <c>column*8 + row</c>) are used here. The native-mode
    /// editor scans the matrix the same way the C64 KERNAL's SCNKEY does — it drives
    /// one column low on Port A and reads the row byte back on Port B; a pressed key
    /// pulls its row bit to 0. This class models that with
    /// <see cref="MatrixKeyboardBase.SetKeyboardColumn(byte)"/> (fed from Port A
    /// writes) and <see cref="MatrixKeyboardBase.ReadKeyboardRow"/> (returned on Port
    /// B reads), so <c>column</c> = the Port A bit and <c>row</c> = the Port B bit.
    /// </para>
    /// <para><b>Matrix (column = PA select, row = PB sense) — C64-compatible:</b></para>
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
    /// <c>https://www.c64-wiki.com/wiki/Keyboard</c> (the C128's standard keys share
    /// this electrical layout). VICE's <c>src/c128/</c> keyboard handling decodes this
    /// same C64-compatible matrix on CIA1 for the standard keys — clean-room: behaviour
    /// confirmed, no code copied.
    /// </para>
    /// <para>
    /// Printable characters typed on the host arrive layout-correct through
    /// <see cref="MatrixKeyboardBase.QueueChar(char)"/> (the SDL TEXTINPUT path),
    /// so the symbol cells carry full unshifted / shifted character metadata and
    /// the Shift cell is registered for the queue's shift-synthesis. Raw physical
    /// keys (Return, cursor, function keys, Backspace, modifiers) come through
    /// <see cref="MatrixKeyboardBase.KeyDown(HostKey)"/> / <c>KeyUp</c>.
    /// </para>
    /// <para>
    /// <b>EXTENDED C128 KEYS (K0/K1/K2 via VIC-IIe <c>$D02F</c>):</b> a real C128 keyboard
    /// has keys beyond the C64-compatible 8x8 block — the numeric KEYPAD, ESC, TAB, ALT,
    /// HELP, LINE FEED, NO SCROLL, and the dedicated four-way cursor cluster. On hardware
    /// these sit on THREE extra scan columns K0/K1/K2 which the 8502 strobes (active low)
    /// by writing the VIC-IIe <c>$D02F</c> register; a pressed extended key pulls its
    /// CIA1 Port B row bit low exactly like a standard key, so the KERNAL reads the
    /// extended keys on the SAME <c>$DC01</c> sense byte. The matrix is therefore 11
    /// columns wide (8 standard + 3 extended), but the standard 8 are strobed via CIA1
    /// Port A while K0/K1/K2 are strobed via <c>$D02F</c>.
    /// </para>
    /// <para>
    /// <b>Extended matrix (K-line × CIA1 PB sense row):</b>
    /// </para>
    /// <code>
    ///        PB0    PB1    PB2    PB3    PB4    PB5    PB6    PB7
    ///  K0   HELP   KP 8   KP 5   TAB    KP 2   KP 4   KP 7   KP 1
    ///  K1   ESC    KP +   KP -   L/F    KP CR  KP 6   KP 9   KP 3
    ///  K2   ALT    KP 0   KP .   CUP    CDOWN  CLEFT  CRIGHT NOSCRL
    /// </code>
    /// <para>
    /// Layout reference: VICE <c>data/C128/gtk3_pos.vkm</c> matrix diagram (Bit 8/9/10 =
    /// the K0/K1/K2 select lines, Bit 0-7 = the CIA1 PB sense bit) cross-checked against
    /// VICE <c>src/c128/c128cia1.c</c> <c>read_ciapb</c> (which gates <c>keyarr[8..10]</c>
    /// by <c>extended_keyboard_rows_mask</c>) and <c>src/vicii/vicii-mem.c</c>
    /// <c>d02f_store</c> (<c>$D02F</c> bit 0→K0, bit 1→K1, bit 2→K2, active low). Clean-room:
    /// behaviour confirmed, no code copied.
    /// </para>
    /// <para>
    /// Because the base <see cref="MatrixKeyboardBase"/> only strobes 8 columns via the
    /// CIA1 column mask, the extended K-line keys are kept in a small C128-local structure
    /// (separate pressed-state + a 3-bit active-low select latch fed from <c>$D02F</c>)
    /// and OR-ed into the row byte by the override of
    /// <see cref="MatrixKeyboardBase.ReadKeyboardRow"/>. This keeps the shared base — and
    /// therefore every other matrix machine — completely untouched.
    /// </para>
    /// </remarks>
    public sealed class C128KeyboardMatrix : MatrixKeyboardBase
    {
        // C128 character ROM (uppercase/graphics charset in the first 2 KB), used to
        // draw the PETSCII graphic symbols on the front of the letter keys. Null
        // when no chargen was supplied (the keys then show only their letter).
        private readonly byte[]? _charGen;

        // ── Extended C128 keys (K0/K1/K2 via VIC-IIe $D02F) ──────────────────
        // The C128 has three extra scan columns beyond the C64-compatible 8x8 block.
        // They cannot ride the base's 8-column CIA1 strobe, so they live here:
        //   _extendedPressed[kLine * 8 + pbRow] — 1 = the extended key at that
        //     (K-line, CIA1 PB sense bit) is currently pressed.
        //   _extendedSelect — the latched $D02F K-line select bits (bit 0 = K0,
        //     bit 1 = K1, bit 2 = K2; ACTIVE LOW — a 0 means that K-line is strobed).
        //     Power-on / reset leaves it $FF (no K-line strobed).
        //   _extendedByHost — host-key → packed (kLine, pbRow) for KeyDown/KeyUp.
        private const int ExtendedLines = 3;   // K0, K1, K2
        private readonly byte[] _extendedPressed = new byte[ExtendedLines * 8];
        private byte _extendedSelect = 0xFF;
        private readonly System.Collections.Generic.Dictionary<HostKey, int> _extendedByHost
            = new System.Collections.Generic.Dictionary<HostKey, int>(48);

        // SCREEN CODE of the Commodore (C=) graphic on each letter key A..Z.
        // Shift graphics are contiguous (Shift+letter screen code = letter+$40), but
        // the C= graphics are scattered per key in the KERNAL's commodore decode
        // table — these are C=+letter PETSCII ($A0-$BF) converted to a screen code
        // (subtract $40). E.g. C=+A = PETSCII $B0 → screen $70. (Identical to the C64;
        // the C128's uppercase/graphics charset shares the same glyph layout.)
        private static readonly byte[] CommodoreScreenCode =
        {
            0x70, 0x7F, 0x7C, 0x6C, 0x71, 0x7B, 0x65, 0x74, 0x62, 0x75, 0x61, 0x76, 0x67,
            0x6A, 0x79, 0x6F, 0x6B, 0x72, 0x6E, 0x63, 0x78, 0x7E, 0x73, 0x7D, 0x77, 0x6D
            //  A     B     C     D     E     F     G     H     I     J     K     L     M
            //  N     O     P     Q     R     S     T     U     V     W     X     Y     Z
        };

        /// <summary>
        /// Construct the C128 standard 8x8 matrix with the default host-to-matrix mapping.
        /// </summary>
        /// <param name="charGen">
        /// The 8 KB C128 character ROM (uppercase/graphics charset first), used to draw
        /// the PETSCII front graphics on the letter / symbol keys; <c>null</c> draws no
        /// glyph legends.
        /// </param>
        public C128KeyboardMatrix(byte[]? charGen = null)
            : base(columns: 8, rows: 8)
        {
            Name = "C128 Keyboard";
            _charGen = charGen;

            // The native-mode editor scans all 8 columns in one rapid IRQ burst
            // (8+ CIA1 Port B reads back-to-back), then idles ~1/60 s — the same
            // scan shape as the C64 KERNAL's SCNKEY. The per-column observation gate
            // is the WRONG model here: it releases a queued key inside the very
            // NotifyScanned that satisfies it — before that same read returns the row —
            // so the editor can miss the key on the exact scan it would have registered
            // it. Instead hold each queued key by raw scan count across ~2 whole scan
            // frames (≈9 reads/frame), guaranteeing the editor reads its column while
            // pressed. Held only ~2 frames so the ~0.5 s auto-repeat never trips.
            // (Tuning carried over verbatim from the C64 — the C128 editor scans the
            // standard matrix identically.)
            OwnColumnObservationsRequired = 0;
            ScansPerQueuedKey = 20;
            // The next key waits until the editor has read all columns with every key up; 24 reads is the
            // longest wait. Without it the second of two like keys was lost (see KeyUpNeedsAllColumnRead).
            KeyUpNeedsAllColumnRead = true;
            IdleScansBetweenPresses = 24;
            // SHIFT and CTRL first. CP/M 3.0 never reads all columns together: its pass is one read for each
            // of the eight columns and K0-K2, and it took a key from the first pass that had it, 8 for (.
            // Longer than the longest pass, which is BASIC's with a key down: 27 reads. (11 and 27 measured
            // on this machine with CP/M of 28 May 1987 and the KERNAL 318020-05.)
            ModifierLeadScans = 28;
            // Down for three PAL frames and up for three (19656 clocks of the machine a frame).
            // GEOS scans once a frame and takes a key only when two scans in a row read its column the same
            // (GEOS source, _DoKeyboardScan). Works when the machine gives MachineTicks.
            QueuedKeyTicks = 3 * 19_656;

            // The electrical matrix scrambles the physical key arrangement (matrix
            // row PB0 is DEL/3/5/7/9/+/£/1), so render the on-screen keyboard from
            // each key's physical DisplayRow / DisplayColumn instead.
            LayoutByDisplayCoordinates = true;

            PopulateMatrix();
            PopulateExtendedMatrix();

            // Shift / Ctrl cells for the paste-queue modifier synthesis.
            SetShiftKey(HostKey.LeftShift);
            SetCtrlKey(HostKey.LeftCtrl);

            // The default (uppercase/graphics) character set renders A–Z from the
            // unshifted letter cells. Alias lowercase a–z to the same cells so pasting
            // mixed-case text types the same keystrokes — the glyph is uppercase either
            // way in the power-on character set. (CP/M and GEOS: see QueuedCharNeedsShift.)
            AddLowercaseLetterAliases();
        }

        /// <summary>
        /// Whether the last scan of the keys was done by the KERNAL in ROM, as in BASIC. False when a system with
        /// a table of the keys of its own did it: CP/M on the Z80, GEOS from RAM. The machine sets it at each scan.
        /// </summary>
        public bool ReadByKernalRom { get; set; } = true;

        /// <summary>
        /// The tables of CP/M and GEOS have the small letters without SHIFT and the capitals with it; BASIC's
        /// screen has its capitals without.
        /// </summary>
        protected override bool QueuedCharNeedsShift(char c, bool shiftedOnKey)
            => shiftedOnKey || (c >= 'A' && c <= 'Z' && !ReadByKernalRom);

        private void PopulateMatrix()
        {
            // Each key carries BOTH coordinate systems:
            //   electrical (column = PA select bit on $DC00, row = PB sense bit on
            //     $DC01) — drives the scan; the editor decodes column*8 + row.
            //   display (DisplayRow, DisplayColumn) — the physical key position used
            //     to render the on-screen keyboard (see LayoutByDisplayCoordinates).
            // MatrixKey ctor args: (column, row, host, ansi, shifted, label,
            //   displayRow, displayColumn, displayWidth).
            // These cells are intentionally IDENTICAL to the C64 matrix so the C128
            // KERNAL's standard scan decodes them correctly.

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
            // (the momentary host-key path is too brief for the editor to register;
            // the cursor keys below use the same technique). Shift is decoded by the
            // editor from the held Shift cell (HOME->CLR, DEL->INST).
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
            // RIGHT SHIFT is a wide key on the real keyboard (≈2.4 letter-key widths),
            // sitting between / and the cursor keys.
            AddKey(new MatrixKey(6, 4, HostKey.RightShift, '\0', '\0', "SHIFT", 3, 12, 24));
            // CSR cells carry the PETSCII cursor codes as ansi (unshifted) / shifted
            // chars so the on-screen keyboard plays them through the held QueueChar
            // path, and Shift flips direction (down↔up, right↔left). NOTE: these are
            // the C64-compatible CSR keys; the C128's dedicated four-way cursor cluster
            // is an EXTENDED key set (VIC-IIe $D02F) and is out of scope here.
            AddKey(new MatrixKey(0, 7, HostKey.Down, (char)0x11, (char)0x91, "↑↓", 3, 13, 11));
            AddKey(new MatrixKey(0, 2, HostKey.Right, (char)0x1D, (char)0x9D, "←→", 3, 14, 11));
            AddKey(new MatrixKey(0, 3, HostKey.F7, (char)0x88, (char)0x8C, "F7", 3, 15, 12));

            // ── Physical row 4: SPACE bar ──
            AddKey(new MatrixKey(7, 4, HostKey.Space, ' ', '\0', "SPACE", 4, 0, 80));

            // Right Ctrl is an alias of the CTRL cell — accepted by KeyDown but not
            // rendered as a second key on the virtual keyboard.
            AddHostKeyAlias(HostKey.RightCtrl, HostKey.LeftCtrl);

            // PC Backspace already maps to the DEL cell via HostKey.Back.
        }

        /// <summary>
        /// Reset the standard matrix (base) AND the extended K-line state: release every
        /// extended key and deselect all K-lines ($D02F = $FF), matching the power-on state.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            for (int i = 0; i < _extendedPressed.Length; i++)
            {
                _extendedPressed[i] = 0;
            }
            _extendedSelect = 0xFF;   // no K-line strobed after reset (active low)
        }

        // ── Extended-key model (K0/K1/K2 via $D02F) ──────────────────────────

        /// <summary>
        /// Registers the C128-only extended keys on the three K-line scan columns
        /// (K0/K1/K2). Each entry binds a host key to a (K-line, CIA1 PB sense row) cell;
        /// the cell pulls its PB row bit low when its K-line is strobed via <c>$D02F</c>.
        /// </summary>
        /// <remarks>
        /// The K-line × PB-row assignments are taken VERBATIM from the C128 hardware
        /// matrix (VICE <c>data/C128/gtk3_pos.vkm</c> Bit 8/9/10 diagram, confirmed
        /// against <c>read_ciapb</c> in VICE <c>src/c128/c128cia1.c</c>). The HOST-key
        /// choices resolve the unavoidable collisions with the standard block:
        /// <list type="bullet">
        ///   <item><description>The standard matrix already uses host <see cref="HostKey.Escape"/>
        ///     for RUN/STOP and host <see cref="HostKey.Tab"/> for the Commodore (C=) key,
        ///     so the EXTENDED ESC / TAB / ALT are mapped to host F9 / F10 / F11 — exactly
        ///     as VICE's positional keymap does (Escape→(9,0), Tab→(8,3), ALT→(10,0) via
        ///     host F9/F10/F11).</description></item>
        ///   <item><description>The dedicated four-way cursor cluster uses the real host
        ///     arrow keys <see cref="HostKey.Up"/>/<see cref="HostKey.Down"/>/<see cref="HostKey.Left"/>/<see cref="HostKey.Right"/>.
        ///     These are DISTINCT from the C64-compatible shifted-cursor pair on the
        ///     standard matrix (the machine routes the arrows here once the extended path
        ///     is wired) — the C128 has true four-way cursor keys.</description></item>
        ///   <item><description>The numeric keypad uses the host numeric keypad keys
        ///     (<see cref="HostKey.NumPad0"/>..<see cref="HostKey.NumPad9"/>, <see cref="HostKey.Add"/>,
        ///     <see cref="HostKey.Subtract"/>, <see cref="HostKey.Decimal"/>, <see cref="HostKey.NumPadEnter"/>).
        ///     NOTE: the real C128 keypad has NO <c>*</c> or <c>/</c> key — the matrix has
        ///     only 0-9, <c>+</c>, <c>-</c>, <c>.</c> and keypad-ENTER — so none are
        ///     registered for those.</description></item>
        ///   <item><description>HELP / LINE FEED / NO SCROLL map to host F12 / Page Down /
        ///     Scroll Lock (free keys that do not collide with the standard block).</description></item>
        /// </list>
        /// <para>
        /// The 40/80-DISPLAY toggle and CAPS-LOCK are NOT in the scan matrix on real
        /// hardware (40/80 is a dedicated line read by the VIC-IIe, CAPS/ASCII-DIN is a
        /// latched line), so they are not registered as matrix cells here; they are noted
        /// as a follow-up for a dedicated line model.
        /// </para>
        /// </remarks>
        private void PopulateExtendedMatrix()
        {
            // K0 (line 0): HELP KP8 KP5 TAB KP2 KP4 KP7 KP1  (PB0..PB7)
            AddExtendedKey(0, 0, HostKey.F12);        // HELP
            AddExtendedKey(0, 1, HostKey.NumPad8);
            AddExtendedKey(0, 2, HostKey.NumPad5);
            AddExtendedKey(0, 3, HostKey.F10);        // extended TAB (host Tab = C= on the standard block)
            AddExtendedKey(0, 4, HostKey.NumPad2);
            AddExtendedKey(0, 5, HostKey.NumPad4);
            AddExtendedKey(0, 6, HostKey.NumPad7);
            AddExtendedKey(0, 7, HostKey.NumPad1);

            // K1 (line 1): ESC KP+ KP- LF KPCR KP6 KP9 KP3  (PB0..PB7)
            AddExtendedKey(1, 0, HostKey.F9);         // extended ESC (host Escape = RUN/STOP on the standard block)
            AddExtendedKey(1, 1, HostKey.Add);        // keypad +
            AddExtendedKey(1, 2, HostKey.Subtract);   // keypad -
            AddExtendedKey(1, 3, HostKey.PageDown);   // LINE FEED
            AddExtendedKey(1, 4, HostKey.NumPadEnter);// keypad ENTER (CR)
            AddExtendedKey(1, 5, HostKey.NumPad6);
            AddExtendedKey(1, 6, HostKey.NumPad9);
            AddExtendedKey(1, 7, HostKey.NumPad3);

            // K2 (line 2): ALT KP0 KP. C-UP C-DOWN C-LEFT C-RIGHT NOSCRL  (PB0..PB7)
            AddExtendedKey(2, 0, HostKey.F11);        // extended ALT (host Alt is a desktop modifier)
            AddExtendedKey(2, 1, HostKey.NumPad0);
            AddExtendedKey(2, 2, HostKey.Decimal);    // keypad .
            AddExtendedKey(2, 3, HostKey.Up);         // dedicated cursor UP
            AddExtendedKey(2, 4, HostKey.Down);       // dedicated cursor DOWN
            AddExtendedKey(2, 5, HostKey.Left);       // dedicated cursor LEFT
            AddExtendedKey(2, 6, HostKey.Right);      // dedicated cursor RIGHT
            AddExtendedKey(2, 7, HostKey.Scroll);     // NO SCROLL
        }

        // Bind a host key to an extended (K-line, CIA1 PB sense row) cell. The packed
        // value is kLine * 8 + pbRow so KeyDown/KeyUp can index _extendedPressed directly.
        private void AddExtendedKey(int kLine, int pbRow, HostKey host)
        {
            _extendedByHost[host] = kLine * 8 + pbRow;
        }

        /// <summary>
        /// Latch the VIC-IIe <c>$D02F</c> K-line select byte (driven by the machine from a
        /// <c>$D02F</c> write). Only bits 0-2 are meaningful — bit 0 = K0, bit 1 = K1,
        /// bit 2 = K2, ACTIVE LOW: a 0 bit means that K-line is strobed (its extended keys
        /// can pull their PB row bit low). The high bits are ignored.
        /// </summary>
        /// <param name="d02f">The raw <c>$D02F</c> value written.</param>
        public void SetExtendedColumnSelect(byte d02f)
        {
            _extendedSelect = d02f;
        }

        /// <summary>The latched <c>$D02F</c> K-line select byte (active low). Diagnostic / test surface.</summary>
        public byte ExtendedColumnSelect => _extendedSelect;

        /// <summary>
        /// True when <paramref name="key"/> is one of the C128-only extended keys (a
        /// keypad / cursor-cluster / ESC / TAB / ALT / HELP / LINE-FEED / NO-SCROLL key
        /// on the K0/K1/K2 lines), so the machine can route it to the extended press path
        /// instead of the standard matrix.
        /// </summary>
        /// <param name="key">Host key to test.</param>
        /// <returns>True for an extended key.</returns>
        public bool IsExtendedKey(HostKey key) => _extendedByHost.ContainsKey(key);

        /// <summary>
        /// Press an extended (K-line) key. No-op if <paramref name="key"/> is not an
        /// extended key (use <see cref="IsExtendedKey"/> to decide).
        /// </summary>
        /// <param name="key">Host key bound to an extended cell.</param>
        public void ExtendedKeyDown(HostKey key)
        {
            if (_extendedByHost.TryGetValue(key, out int idx))
            {
                _extendedPressed[idx] = 1;
            }
        }

        /// <summary>
        /// Release an extended (K-line) key. No-op if <paramref name="key"/> is not an
        /// extended key.
        /// </summary>
        /// <param name="key">Host key bound to an extended cell.</param>
        public void ExtendedKeyUp(HostKey key)
        {
            if (_extendedByHost.TryGetValue(key, out int idx))
            {
                _extendedPressed[idx] = 0;
            }
        }

        /// <summary>True when the given extended key is currently held. Diagnostic / test surface.</summary>
        /// <param name="key">Host key bound to an extended cell.</param>
        /// <returns>True when held.</returns>
        public bool IsExtendedPressed(HostKey key)
        {
            return _extendedByHost.TryGetValue(key, out int idx) && _extendedPressed[idx] != 0;
        }

        /// <summary>
        /// Read the CIA1 Port B row byte, combining BOTH the standard 8-column scan (via
        /// the base) AND the three extended K-line columns (K0/K1/K2 strobed via
        /// <c>$D02F</c>). A row bit reads low (0) when a key on that PB row is pressed in
        /// EITHER a strobed standard column OR a strobed K-line — exactly the wired-OR the
        /// real CIA1 sees.
        /// </summary>
        /// <remarks>
        /// The base returns the standard result already inverted (pressed = 0, idle = 1).
        /// We compute the extended pressed-row mask in positive logic (1 = pressed), then
        /// clear those bits from the base result so an extended press pulls its row low
        /// even when no standard key holds it. Overrides
        /// <see cref="MatrixKeyboardBase.ReadKeyboardRow"/> without touching the shared
        /// base — every other matrix machine keeps the plain 8-column behaviour.
        /// </remarks>
        /// <returns>The combined, inverted PB row byte.</returns>
        public override byte ReadKeyboardRow()
        {
            byte standard = base.ReadKeyboardRow();

            // OR together the pressed-row bits of every K-line the guest is strobing
            // (its select bit is 0 in $D02F). Positive logic here: bit set = key down.
            byte extendedPressed = 0;
            for (int kLine = 0; kLine < ExtendedLines; kLine++)
            {
                // $D02F bit kLine = 0 → that K-line is strobed (active low).
                if ((_extendedSelect & (1 << kLine)) != 0)
                {
                    continue;
                }

                int baseIdx = kLine * 8;
                for (int pbRow = 0; pbRow < 8; pbRow++)
                {
                    if (_extendedPressed[baseIdx + pbRow] != 0)
                    {
                        extendedPressed |= (byte)(1 << pbRow);
                    }
                }
            }

            // Clear (pull low) every row bit an extended key is pressing.
            return (byte)(standard & ~extendedPressed);
        }

        /// <summary>
        /// Builds the C128 standard virtual keyboard as two sections: the main
        /// typewriter block and the four function keys stacked in a column on the far
        /// right — the way they sit on a real C128's standard key block.
        /// </summary>
        /// <remarks>
        /// The generic single-section projection flows every key (including the
        /// function keys) inline at the end of its matrix row, so the F-keys land
        /// at different x positions per row and never line up. Splitting them into
        /// their own right-hand section, vertically aligned to the top four rows,
        /// reproduces the hardware. Shifted-symbol legends (the PETSCII <c>!</c>
        /// <c>"</c> <c>#</c> … on the number/symbol keys) come through unchanged
        /// because the per-key conversion is reused from the base. The extended C128
        /// keys (keypad / ESC / TAB / ALT / HELP / cursor cluster) are not rendered —
        /// they are a follow-up (see the class remarks).
        /// </remarks>
        /// <param name="name">Display name for the layout (defaults to the chip name).</param>
        /// <returns>A two-section layout reproducing the C128 standard keyboard.</returns>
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

        // Builds one main-block key. The C128 standard block is fully matrix-driven the
        // way the C64 is: SHIFT, CTRL and the Commodore key are MODIFIERS that hold
        // their matrix cell, so the editor itself decodes every combination (Shift+A =
        // spade, C=+A = the Commodore graphic, Shift+CSR = up/left, Ctrl+key,
        // Shift+number = symbol). Ordinary keys therefore carry only their unshifted
        // output — no per-key Shift output — and the held modifier cell does the rest.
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

            // ── Letters: the two character-ROM front graphics. On a real keycap the
            //    SHIFT graphic is printed on the LEFT of the key front and the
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
        // on a real keycap front (the keys @ * ↑ + - to the right of / below the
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
