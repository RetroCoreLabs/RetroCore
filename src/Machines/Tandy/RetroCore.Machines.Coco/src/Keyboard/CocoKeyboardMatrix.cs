//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Coco.Keyboard
{
    /// <summary>
    /// Tandy Color Computer 1/2 keyboard matrix — 8 columns (PIA0 Port B
    /// outputs) × 7 rows (PIA0 Port A inputs). PA7 is the joystick comparator
    /// input, not a key row.
    /// </summary>
    /// <remarks>
    /// The CoCo uses the SAME key set as the Dragon but a DIFFERENT row order:
    /// the Dragon places the digits on PA0-PA1 and the letters on PA2-PA5,
    /// whereas the CoCo places the letters on PA0-PA3 and the digits on PA4-PA5
    /// (Color Computer 2 service manual, figure 4-10, page 36).
    ///
    /// <code>
    ///                 LSB                   $FF02                    MSB
    ///          | PB0   PB1   PB2   PB3   PB4   PB5   PB6   PB7 | (column)
    ///     ----|-----------------------------------------------|-----------
    ///     PA0 |   @     A     B     C     D     E     F     G |   LSB
    ///     PA1 |   H     I     J     K     L     M     N     O |
    ///     PA2 |   P     Q     R     S     T     U     V     W |
    ///     PA3 |   X     Y     Z    Up  Down  Left Right Space |  $FF00
    ///     PA4 |   0     1     2     3     4     5     6     7 |
    ///     PA5 |   8     9     :     ;     ,     -     .     / |
    ///     PA6 | ENT   CLR   BRK   N/C   N/C   N/C   N/C  SHFT |
    ///     PA7 | Comparator input                              |   MSB
    /// </code>
    ///
    /// Scan direction (identical to the Dragon): the guest drives a column mask
    /// to PIA0 Port B and reads the row byte from PIA0 Port A. A pressed key
    /// pulls its row bit low while its column is strobed.
    /// </remarks>
    // A key matrix, not a chip: no maker, part number or year is stated.
    // The B side of PIA IC7 drives the 8 column lines and its A side reads the 7 row lines PA0 to PA6: Color Computer 2
    // Service Manual (26-3134/3136), section 4.8 and figure 4-10, page 36.
    [Chip(0,
        Name = "Keyboard matrix",
        Description = "The key matrix of the Color Computer, 8 columns by 7 rows: port B of PIA 0 drives the columns and port A reads the rows.")]
    public sealed class CocoKeyboardMatrix : MatrixKeyboardBase
    {
        /// <summary>
        /// Construct the CoCo 8×7 matrix with the default host-to-matrix mapping.
        /// </summary>
        /// <param name="model">
        /// The Color Computer the keyboard belongs to. The Color Computer 3 has four keys more: ALT, CTRL,
        /// F1 and F2.
        /// </param>
        public CocoKeyboardMatrix(CocoModel model = CocoModel.Coco2)
            : base(columns: 8, rows: 7)
        {
            _model = model;
            Name = "Color Computer Keyboard";

            // Like the Dragon, the CoCo types punctuation through layout-resolved
            // characters: on a non-US host layout "/" arrives as Shift+7, SDL hands
            // us the finished char '/', and the matrix synthesises the right shift
            // from its own tables ('/' = unshifted cell at (7,5), '?' = shifted
            // cell). If the physical Shift key ALSO reached the matrix it would
            // double-shift — '/' would decode as Shift+/ = '?'. So the CoCo (1/2/3,
            // all use this matrix) ignores the physical Shift cell and relies on
            // per-character synthesis. (Contrast the C64, which needs the live Shift
            // cell for its Shift+key graphics and keeps the default.)
            PhysicalShiftReachesMatrix = false;

            // Debounce tuning copied from the Dragon matrix — Color BASIC's
            // keyboard scan has the same per-column poll cadence, so the same
            // observation gate + idle-scan spacing keeps back-to-back keys on
            // one matrix column from being eaten by the ROM's debounce.
            OwnColumnObservationsRequired = 5;
            ScansPerQueuedKey = 500;
            IdleScansBetweenPresses = 8;

            // Unlike Color BASIC (a slow, one-column-at-a-time scan), NitrOS-9 /
            // OS-9 keydrv on the CoCo 3 polls fast and strobes ALL columns at once,
            // so it re-strobes a just-released key's column on the very next poll.
            // That collapses the early-ending idle gap to ~1 cycle and OS-9's
            // debounce then merges two queued keys into one — "gshell" arrives as
            // "ghl". Force the FULL key-up window so each queued key is cleanly
            // released before the next is pressed.
            RequireFullIdleScans = true;

            PopulateMatrix();
            if (model == CocoModel.Coco3) AddCoco3Keys();

            // SHIFT lives at (col 7, row 6) — register it so paste/shifted-char
            // lookups know which cell to co-press.
            SetShiftKey(HostKey.LeftShift);

            // The CoCo character ROM is uppercase-only (the MC6847T1 of the last CoCo 2s
            // adds lowercase, handled at the VDG, not the matrix). Alias
            // lowercase a-z to the uppercase cells so clipboard paste types the
            // same keystrokes.
            AddLowercaseLetterAliases();

            // No Backspace key — BASIC deletes with Left arrow; alias PC
            // Backspace to it like the Dragon does.
            AddHostKeyAlias(HostKey.Back, HostKey.Left);
        }

        private readonly CocoModel _model;

        /// <summary>
        /// Builds the keyboard as it looks on the model it belongs to.
        /// </summary>
        /// <param name="name">
        /// The name of the keyboard, or null for the name of the chip.
        /// </param>
        /// <returns>
        /// The on-screen keyboard.
        /// </returns>
        public override KeyboardLayout BuildKeyboardLayout(string? name = null)
            => CocoKeyTops.Place(base.BuildKeyboardLayout(name), _model);

        // The four keys only the CoCo 3 has, on row PA6. Source: Color Computer 3 Service Manual (Tandy,
        // 26-3334), figure 5-9 "Color Computer 3 Keyboard Array": PB3 ALT, PB4 CTRL, PB5 F1, PB6 F2.
        private void AddCoco3Keys()
        {
            AddKey(column: 3, row: 6, host: HostKey.LeftAlt, ansiChar: '\0');
            AddKey(column: 4, row: 6, host: HostKey.LeftCtrl, ansiChar: '\0');
            AddKey(column: 5, row: 6, host: HostKey.F1, ansiChar: '\0');
            AddKey(column: 6, row: 6, host: HostKey.F2, ansiChar: '\0');
            AddHostKeyAlias(HostKey.RightCtrl, HostKey.LeftCtrl);

            // On the screen CTRL and ALT stay down until the next key, on their own contacts, so the
            // program sees both keys at once.
            AddDecorationKey(HeldKey("ALT", KeyModifier.Alt, HostKey.LeftAlt, 3));
            AddDecorationKey(HeldKey("CTRL", KeyModifier.Ctrl, HostKey.LeftCtrl, 4));
        }

        private static KeyDefinition HeldKey(string print, KeyModifier modifier, HostKey key, int column)
        {
            return new KeyDefinition(0, 0, 1, 1, KeyCategory.Modifier, KeyRenderMode.Text, null, modifier,
                new[] { new KeyLegend(print, LegendPosition.Center) }, new[] { KeyOutput.Host(key) }, 6, column);
        }

        private void PopulateMatrix()
        {
            // ── Row 0 (PA0): @ A B C D E F G ──
            AddKey(column: 0, row: 0, host: HostKey.Oem3, ansiChar: '@');
            AddKey(column: 1, row: 0, host: HostKey.A, ansiChar: 'A');
            AddKey(column: 2, row: 0, host: HostKey.B, ansiChar: 'B');
            AddKey(column: 3, row: 0, host: HostKey.C, ansiChar: 'C');
            AddKey(column: 4, row: 0, host: HostKey.D, ansiChar: 'D');
            AddKey(column: 5, row: 0, host: HostKey.E, ansiChar: 'E');
            AddKey(column: 6, row: 0, host: HostKey.F, ansiChar: 'F');
            AddKey(column: 7, row: 0, host: HostKey.G, ansiChar: 'G');

            // ── Row 1 (PA1): H I J K L M N O ──
            AddKey(column: 0, row: 1, host: HostKey.H, ansiChar: 'H');
            AddKey(column: 1, row: 1, host: HostKey.I, ansiChar: 'I');
            AddKey(column: 2, row: 1, host: HostKey.J, ansiChar: 'J');
            AddKey(column: 3, row: 1, host: HostKey.K, ansiChar: 'K');
            AddKey(column: 4, row: 1, host: HostKey.L, ansiChar: 'L');
            AddKey(column: 5, row: 1, host: HostKey.M, ansiChar: 'M');
            AddKey(column: 6, row: 1, host: HostKey.N, ansiChar: 'N');
            AddKey(column: 7, row: 1, host: HostKey.O, ansiChar: 'O');

            // ── Row 2 (PA2): P Q R S T U V W ──
            AddKey(column: 0, row: 2, host: HostKey.P, ansiChar: 'P');
            AddKey(column: 1, row: 2, host: HostKey.Q, ansiChar: 'Q');
            AddKey(column: 2, row: 2, host: HostKey.R, ansiChar: 'R');
            AddKey(column: 3, row: 2, host: HostKey.S, ansiChar: 'S');
            AddKey(column: 4, row: 2, host: HostKey.T, ansiChar: 'T');
            AddKey(column: 5, row: 2, host: HostKey.U, ansiChar: 'U');
            AddKey(column: 6, row: 2, host: HostKey.V, ansiChar: 'V');
            AddKey(column: 7, row: 2, host: HostKey.W, ansiChar: 'W');

            // ── Row 3 (PA3): X Y Z Up Down Left Right Space ──
            AddKey(column: 0, row: 3, host: HostKey.X, ansiChar: 'X');
            AddKey(column: 1, row: 3, host: HostKey.Y, ansiChar: 'Y');
            AddKey(column: 2, row: 3, host: HostKey.Z, ansiChar: 'Z');
            AddKey(column: 3, row: 3, host: HostKey.Up, ansiChar: '\0');
            AddKey(column: 4, row: 3, host: HostKey.Down, ansiChar: '\0');
            AddKey(column: 5, row: 3, host: HostKey.Left, ansiChar: '\0');
            AddKey(column: 6, row: 3, host: HostKey.Right, ansiChar: '\0');
            AddKey(column: 7, row: 3, host: HostKey.Space, ansiChar: ' ');

            // ── Row 4 (PA4): digits 0-7 ──
            //   Shift+1 = !  Shift+2 = "  Shift+3 = #  Shift+4 = $
            //   Shift+5 = %  Shift+6 = &  Shift+7 = '
            AddKey(new MatrixKey(0, 4, HostKey.D0, '0', '\0', "0", 0, 0, 10));
            AddKey(new MatrixKey(1, 4, HostKey.D1, '1', '!', "1", 0, 0, 10));
            AddKey(new MatrixKey(2, 4, HostKey.D2, '2', '"', "2", 0, 0, 10));
            AddKey(new MatrixKey(3, 4, HostKey.D3, '3', '#', "3", 0, 0, 10));
            AddKey(new MatrixKey(4, 4, HostKey.D4, '4', '$', "4", 0, 0, 10));
            AddKey(new MatrixKey(5, 4, HostKey.D5, '5', '%', "5", 0, 0, 10));
            AddKey(new MatrixKey(6, 4, HostKey.D6, '6', '&', "6", 0, 0, 10));
            AddKey(new MatrixKey(7, 4, HostKey.D7, '7', '\'', "7", 0, 0, 10));

            // ── Row 5 (PA5): 8 9 : ; , - . / ──
            //   Shift+8 = (  Shift+9 = )  Shift+: = *  Shift+; = +
            //   Shift+, = <  Shift+- = =  Shift+. = >  Shift+/ = ?
            AddKey(new MatrixKey(0, 5, HostKey.D8, '8', '(', "8", 0, 0, 10));
            AddKey(new MatrixKey(1, 5, HostKey.D9, '9', ')', "9", 0, 0, 10));
            AddKey(new MatrixKey(2, 5, HostKey.Oem1, ':', '*', ":", 0, 0, 10));
            AddKey(new MatrixKey(3, 5, HostKey.Oem7, ';', '+', ";", 0, 0, 10));
            AddKey(new MatrixKey(4, 5, HostKey.OemComma, ',', '<', ",", 0, 0, 10));
            AddKey(new MatrixKey(5, 5, HostKey.OemMinus, '-', '=', "-", 0, 0, 10));
            AddKey(new MatrixKey(6, 5, HostKey.OemPeriod, '.', '>', ".", 0, 0, 10));
            AddKey(new MatrixKey(7, 5, HostKey.Oem2, '/', '?', "/", 0, 0, 10));

            // ── Row 6 (PA6): ENTER CLEAR BREAK (PB3-PB6 unused on 1/2) SHIFT ──
            AddKey(column: 0, row: 6, host: HostKey.Return, ansiChar: '\r');
            AddKey(column: 1, row: 6, host: HostKey.Home, ansiChar: '\0');   // CLEAR
            AddKey(column: 2, row: 6, host: HostKey.Escape, ansiChar: '\0'); // BREAK
            AddKey(column: 7, row: 6, host: HostKey.LeftShift, ansiChar: '\0');
            AddKey(column: 7, row: 6, host: HostKey.RightShift, ansiChar: '\0');
        }
    }
}
