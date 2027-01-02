//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Dragon.Keyboard
{
    /// <summary>
    /// Dragon 32/64 keyboard matrix — 8 columns (PIA0 Port B outputs) x 7 rows (PIA0 Port A inputs).
    /// </summary>
    /// <remarks>
    /// PA7 is the joystick comparator input, not a key row, so only 7 rows of keys.
    ///
    /// Layout reference: http://archive.worldofdragon.org/index.php?title=Keyboard
    ///
    /// <code>
    ///                 LSB                   $FF02                    MSB
    ///          | PB0   PB1   PB2   PB3   PB4   PB5   PB6   PB7 | (column)
    ///     ----|-----------------------------------------------|-----------
    ///     PA0 |   0     1     2     3     4     5     6     7 |   LSB
    ///     PA1 |   8     9     :     ;     ,     -     .     / |
    ///     PA2 |   @     A     B     C     D     E     F     G |
    ///     PA3 |   H     I     J     K     L     M     N     O |  $FF00
    ///     PA4 |   P     Q     R     S     T     U     V     W |
    ///     PA5 |   X     Y     Z    Up  Down  Left Right Space |
    ///     PA6 | ENT   CLR   BRK   N/C   N/C   N/C   N/C  SHFT |
    ///     PA7 | Comparator input                              |   MSB
    /// </code>
    ///
    /// Scan direction: the guest writes a column mask to PIA0 Port B and reads the row byte
    /// from PIA0 Port A. Columns with their bit clear in Port B are strobed; rows read back
    /// with their bit clear when a key in that (column, row) pair is pressed.
    /// </remarks>
    // A key matrix, not a chip: no maker, part number or year is stated.
    // "keyswitches arranged in a 7 by 8 matrix with the columns of the matrix connected to the peripheral data lines of the
    // B-side of PIA0 and the matrix rows connected to the peripheral data lines on the A-side of the same PIA": Inside the
    // Dragon (Duncan Smeed and Ian Sommerville, Addison-Wesley, 1983), section 8.4.1, pages 201 and 202.
    [Chip(0,
        Name = "Keyboard matrix",
        Description = "The key matrix of the Dragon 32 and 64, 8 columns by 7 rows: port B of PIA 0 drives the columns and port A reads the rows.")]
    public sealed class DragonKeyboardMatrix : MatrixKeyboardBase
    {
        /// <summary>
        /// Construct the Dragon 8x7 matrix with the default host-to-matrix mapping.
        /// </summary>
        public DragonKeyboardMatrix()
            : base(columns: 8, rows: 7)
        {
            Name = "Dragon Keyboard";

            // The Dragon types punctuation through layout-resolved characters: on a
            // non-US host layout (e.g. Norwegian) "/" arrives as Shift+7. SDL hands
            // us the finished char '/', and the matrix synthesises the right shift
            // from its own shifted/unshifted tables ('/' = unshifted cell, '?' =
            // shifted cell). If the physical Shift key ALSO reached the matrix it
            // would double-shift — '/' would decode as Shift+/ = '?'. So the Dragon
            // ignores the physical Shift cell and relies on per-character synthesis.
            // (Contrast the C64, which needs the live Shift cell for its Shift+key
            // graphics and keeps the default.)
            PhysicalShiftReachesMatrix = false;

            // Release-timing: prefer the per-column observation gate
            // (deterministic — "the guest actually read this key's column
            // N times, so it saw the press"), with the total-scans counter
            // as a failsafe cap. 5 observations gives Dragon BASIC plenty
            // of debounce headroom.
            OwnColumnObservationsRequired = 5;
            ScansPerQueuedKey = 500;   // generous failsafe — effectively unreachable in normal scanning.
            // Force 8 idle scans between release and next press — one full
            // pass through Dragon's 8-column poll cycle, guaranteeing
            // BASIC's keyboard-scan routine sees the key-up before the
            // next key-down. Without this, chars on the SAME matrix
            // column pressed back-to-back (two spaces, comma then period,
            // etc.) sometimes disappear because BASIC's debounce treats
            // the brief release as noise.
            IdleScansBetweenPresses = 8;

            PopulateMatrix();

            // Register the Shift cell so the paste queue knows which matrix
            // cell to press alongside characters looked up via ShiftedChar.
            // Dragon has no Ctrl key (BREAK is Escape on its own cell) — no
            // SetCtrlKey call.
            SetShiftKey(HostKey.LeftShift);

            // Dragon's character ROM is uppercase-only. Alias lowercase
            // a–z to the uppercase cells so clipboard paste of mixed-case
            // text types the same keystrokes the user would get with Caps
            // Lock on — the ROM renders uppercase either way.
            AddLowercaseLetterAliases();

            // Dragon has no Backspace key — BASIC uses Left arrow to
            // delete the char under the cursor. Alias HostKey.Back so PC
            // Backspace acts the same way.
            AddHostKeyAlias(HostKey.Back, HostKey.Left);
        }

        private void PopulateMatrix()
        {
            // ── Row 0: digits 0-7 (shifted = Dragon punctuation) ──
            // Dragon layout (matches real hardware):
            //   Shift+0 = —  (no output on real Dragon, left blank here)
            //   Shift+1 = !   Shift+2 = "   Shift+3 = #
            //   Shift+4 = $   Shift+5 = %   Shift+6 = &
            //   Shift+7 = '
            AddKey(new MatrixKey(0, 0, HostKey.D0, '0', '\0', "0", 0, 0, 10));
            AddKey(new MatrixKey(1, 0, HostKey.D1, '1', '!', "1", 0, 0, 10));
            AddKey(new MatrixKey(2, 0, HostKey.D2, '2', '"', "2", 0, 0, 10));
            AddKey(new MatrixKey(3, 0, HostKey.D3, '3', '#', "3", 0, 0, 10));
            AddKey(new MatrixKey(4, 0, HostKey.D4, '4', '$', "4", 0, 0, 10));
            AddKey(new MatrixKey(5, 0, HostKey.D5, '5', '%', "5", 0, 0, 10));
            AddKey(new MatrixKey(6, 0, HostKey.D6, '6', '&', "6", 0, 0, 10));
            AddKey(new MatrixKey(7, 0, HostKey.D7, '7', '\'', "7", 0, 0, 10));

            // ── Row 1: 8 9 : ; , - . / ──
            //   Shift+8 = (   Shift+9 = )   Shift+: = *   Shift+; = +
            //   Shift+, = <   Shift+- = =   Shift+. = >   Shift+/ = ?
            AddKey(new MatrixKey(0, 1, HostKey.D8, '8', '(', "8", 0, 0, 10));
            AddKey(new MatrixKey(1, 1, HostKey.D9, '9', ')', "9", 0, 0, 10));
            AddKey(new MatrixKey(2, 1, HostKey.Oem1, ':', '*', ":", 0, 0, 10));
            AddKey(new MatrixKey(3, 1, HostKey.Oem7, ';', '+', ";", 0, 0, 10));
            AddKey(new MatrixKey(4, 1, HostKey.OemComma, ',', '<', ",", 0, 0, 10));
            AddKey(new MatrixKey(5, 1, HostKey.OemMinus, '-', '=', "-", 0, 0, 10));
            AddKey(new MatrixKey(6, 1, HostKey.OemPeriod, '.', '>', ".", 0, 0, 10));
            AddKey(new MatrixKey(7, 1, HostKey.Oem2, '/', '?', "/", 0, 0, 10));

            // ── Row 2: @ A B C D E F G ──
            AddKey(column: 0, row: 2, host: HostKey.Oem3, ansiChar: '@');
            AddKey(column: 1, row: 2, host: HostKey.A, ansiChar: 'A');
            AddKey(column: 2, row: 2, host: HostKey.B, ansiChar: 'B');
            AddKey(column: 3, row: 2, host: HostKey.C, ansiChar: 'C');
            AddKey(column: 4, row: 2, host: HostKey.D, ansiChar: 'D');
            AddKey(column: 5, row: 2, host: HostKey.E, ansiChar: 'E');
            AddKey(column: 6, row: 2, host: HostKey.F, ansiChar: 'F');
            AddKey(column: 7, row: 2, host: HostKey.G, ansiChar: 'G');

            // ── Row 3: H I J K L M N O ──
            AddKey(column: 0, row: 3, host: HostKey.H, ansiChar: 'H');
            AddKey(column: 1, row: 3, host: HostKey.I, ansiChar: 'I');
            AddKey(column: 2, row: 3, host: HostKey.J, ansiChar: 'J');
            AddKey(column: 3, row: 3, host: HostKey.K, ansiChar: 'K');
            AddKey(column: 4, row: 3, host: HostKey.L, ansiChar: 'L');
            AddKey(column: 5, row: 3, host: HostKey.M, ansiChar: 'M');
            AddKey(column: 6, row: 3, host: HostKey.N, ansiChar: 'N');
            AddKey(column: 7, row: 3, host: HostKey.O, ansiChar: 'O');

            // ── Row 4: P Q R S T U V W ──
            AddKey(column: 0, row: 4, host: HostKey.P, ansiChar: 'P');
            AddKey(column: 1, row: 4, host: HostKey.Q, ansiChar: 'Q');
            AddKey(column: 2, row: 4, host: HostKey.R, ansiChar: 'R');
            AddKey(column: 3, row: 4, host: HostKey.S, ansiChar: 'S');
            AddKey(column: 4, row: 4, host: HostKey.T, ansiChar: 'T');
            AddKey(column: 5, row: 4, host: HostKey.U, ansiChar: 'U');
            AddKey(column: 6, row: 4, host: HostKey.V, ansiChar: 'V');
            AddKey(column: 7, row: 4, host: HostKey.W, ansiChar: 'W');

            // ── Row 5: X Y Z arrows space ──
            AddKey(column: 0, row: 5, host: HostKey.X, ansiChar: 'X');
            AddKey(column: 1, row: 5, host: HostKey.Y, ansiChar: 'Y');
            AddKey(column: 2, row: 5, host: HostKey.Z, ansiChar: 'Z');
            AddKey(column: 3, row: 5, host: HostKey.Up, ansiChar: '\0');
            AddKey(column: 4, row: 5, host: HostKey.Down, ansiChar: '\0');
            AddKey(column: 5, row: 5, host: HostKey.Left, ansiChar: '\0');
            AddKey(column: 6, row: 5, host: HostKey.Right, ansiChar: '\0');
            AddKey(column: 7, row: 5, host: HostKey.Space, ansiChar: ' ');

            // ── Row 6: ENTER CLEAR BREAK (PC3-6 unused) SHIFT ──
            AddKey(column: 0, row: 6, host: HostKey.Return, ansiChar: '\r');
            AddKey(column: 1, row: 6, host: HostKey.Home, ansiChar: '\0');  // CLEAR
            AddKey(column: 2, row: 6, host: HostKey.Escape, ansiChar: '\0'); // BREAK
            AddKey(column: 7, row: 6, host: HostKey.LeftShift, ansiChar: '\0');
            AddKey(column: 7, row: 6, host: HostKey.RightShift, ansiChar: '\0');
        }
    }
}
