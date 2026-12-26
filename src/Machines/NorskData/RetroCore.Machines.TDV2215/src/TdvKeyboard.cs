//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Chips.Base;
using RetroCore.Common;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2215
{
    /// <summary>
    /// The ND-320 / TDV-2215 keyboard (layout 129903): host keys become the key codes the keyboard
    /// sends over its RS-422 line, and the terminal's commands (LEDs, click, self tests) are answered.
    /// </summary>
    /// <remarks>
    /// <para><b>Key codes</b></para>
    /// The table is the legacy Emulated.Machines TDVKeyboard table, keyed on <see cref="HostKey"/>
    /// instead of SDL scancodes. Each key has a normal, a shifted and a control code plus flags.
    /// Every key sends exactly one byte. Codes above 0x7F are function keys: 0xA0-0xAF P1-P8,
    /// 0xB1-0xB4 arrows, 0xB8 home, 0xCD RETURN, 0xDB escape, 0xE0-0xED the numeric keypad with
    /// 0xED = ENTER, 0xF8 = MODE, 0xFE = BREAK.
    /// <para><b>Chords</b></para>
    ///  - Alt+M sends MODE (0xF8); MODE twice enters the setup menu (firmware 0x249E).
    ///  - Alt+Enter sends the keypad ENTER code (0xED).
    ///  - Enter sends 0xED, Shift+Enter sends RETURN (0xCD): the setup menu selects with 0xED only
    ///    (firmware 0x1A9D) and hosts cannot tell the keypad Enter from the main one.
    /// <para><b>Keys a PC keyboard has and this one does not</b></para>
    /// Page Up and Page Down are mapped onto C47 ROLL UP and C49 ROLL DOWN, the only keys on the
    /// layout that move the text a screenful at a time. Insert and End have no counterpart at all:
    /// layout 129903 has DEL CHAR, ER LINE and ER PAGE but no insert key and no end key, so they
    /// send nothing rather than something invented.
    /// <para><b>Backspace and the left arrow</b></para>
    /// The keyboard sends 0x08 for E13 Backspace and 0xB4 for B47 Left, and the terminal firmware
    /// puts 0x08 on the host line for both of them. A host cannot tell those two keys apart on a
    /// real TDV-2215 either; the other three arrows keep codes of their own (0x18, 0x1C, 0x0B).
    /// References: the layout table is "Keyboard Layout-Definitions 961299 -3-.txt" (layout code
    /// 129903) from https://github.com/Supermagnum/Tandberg, beside "Keyboards Technical Info.txt";
    /// https://github.com/Frodevan/Tandberg-Adapter.
    /// </remarks>
    [Chip(9600,
        Name = "ND-320 keyboard",
        Description = "TDV-2215 serial keyboard, layout 129903: host keys to ND key codes, terminal commands answered",
        Manufacturer = "Tandberg",
        PartNumber = "129903",
        Year = 1982)]
    public sealed class TdvKeyboard : TdvKeyboardBase
    {
        /// <summary>
        /// Key code of the MODE key.
        /// </summary>
        public const byte KeyCodeMode = 0xF8;

        /// <summary>
        /// Key code of the RETURN key.
        /// </summary>
        public const byte KeyCodeReturn = 0xCD;

        /// <summary>
        /// Key code of the numeric keypad ENTER key.
        /// </summary>
        public const byte KeyCodeKeypadEnter = 0xED;

        private const byte FlagUseNormal = 0x01;
        private const int LayoutSize = 256;

        private readonly Entry[] _layout = new Entry[LayoutSize];

        /// <summary>
        /// Creates the keyboard with the 129903 layout.
        /// </summary>
        public TdvKeyboard()
        {
            Name = "ND-320 keyboard";
            InitializeLayout();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// "129903", the 4076 keyboard's layout (bytes 680-682, 780-782 of ROM 961299).
        /// </remarks>
        protected override string LayoutId => "129903";

        /// <summary>
        /// A layout-correct character from the host (live text input or a paste). Sends the key code
        /// the character maps to, without touching the modifier state.
        /// </summary>
        /// <param name="c">
        /// The character.
        /// </param>
        public override void TextInput(char c)
        {
            switch (c)
            {
                case '\r':
                case '\n':
                    TransmitKey(KeyCodeReturn);
                    return;
                case '\b':
                    TransmitKey(0x08);
                    return;
                case '\t':
                    TransmitKey(0x09);
                    return;
                default:
                    break;
            }

            if (c >= 0x20 && c < 0x7F)
            {
                // The 129903 table sends the ASCII code for every printable key, shifted or not, so a
                // layout-correct character from the host is its own key code. Going through a US
                // key map here sent the wrong code for every shifted character on a Norwegian
                // keyboard: the character sits on a different key there ('"' is Shift+2, '/' is
                // Shift+7), and the table entry for the US key held something else.
                TransmitKey((byte)c);
                return;
            }

            // Not ASCII (Nordic letters and the like): the codes the 129903 keyboard sends for them
            // are not known here, so nothing is sent rather than a guess.
            Logger.Log($"[TDV keyboard] no key code for text character U+{(int)c:X4}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// A host key that is not a modifier went down.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        protected override void OnKeyDown(HostKey key)
        {
            if (IsAltDown && key == HostKey.M)
            {
                TransmitKey(KeyCodeMode);
                return;
            }

            if (IsAltDown && (key == HostKey.Return || key == HostKey.NumPadEnter))
            {
                TransmitKey(KeyCodeKeypadEnter);
                return;
            }

            int index = (int)key;
            if (index < 0 || index >= LayoutSize || !_layout[index].Present)
            {
                Logger.Log($"[TDV keyboard] unmapped host key {key}", Logger.LogLevel.Device);
                return;
            }
            SendEntry(_layout[index], IsShiftDown, IsCtrlDown);
        }

        private void SendEntry(in Entry entry, bool shift, bool ctrl)
        {
            // Priority: Ctrl, then Shift, then the normal code. One byte goes out either way:
            // the 961299 keyboard's own ROM sends the control code alone (ProcessKeyWithCTRL
            // reads the ctrl table and jumps straight to CharToTxBuffer), and bit 4 of the flags
            // is the CAPS bit on this layout, not a prefix bit. The 0xFF-prefixed control codes
            // belong to the later ND-320 layout 531300, which this keyboard does not carry.
            byte code = 0;
            if (ctrl && entry.Ctrl != 0)
            {
                code = entry.Ctrl;
            }
            else if (shift && entry.Shift != 0)
            {
                code = entry.Shift;
            }
            else if ((entry.Flags & FlagUseNormal) != 0)
            {
                code = entry.Normal;
            }

            if (code == 0)
            {
                return;
            }
            TransmitKey(code);
        }

        private void AddKey(HostKey key, byte normal, byte shift, byte ctrl, byte flags)
        {
            _layout[(int)key] = new Entry(normal, shift, ctrl, flags);
        }

        private void InitializeLayout()
        {
            // Letters: lower case, upper case, and the control code the Ctrl key sends.
            AddKey(HostKey.A, 0x61, 0x41, 0x01, 0x0F);
            AddKey(HostKey.B, 0x62, 0x42, 0x02, 0x0F);
            AddKey(HostKey.C, 0x63, 0x43, 0x03, 0x0F);
            AddKey(HostKey.D, 0x64, 0x44, 0x04, 0x0F);
            AddKey(HostKey.E, 0x65, 0x45, 0x05, 0x0F);
            AddKey(HostKey.F, 0x66, 0x46, 0x06, 0x0F);
            AddKey(HostKey.G, 0x67, 0x47, 0x07, 0x0F);
            AddKey(HostKey.H, 0x68, 0x48, 0x08, 0x0F);
            AddKey(HostKey.I, 0x69, 0x49, 0x09, 0x0F);
            AddKey(HostKey.J, 0x6A, 0x4A, 0x0A, 0x0F);
            AddKey(HostKey.K, 0x6B, 0x4B, 0x0B, 0x0F);
            AddKey(HostKey.L, 0x6C, 0x4C, 0x0C, 0x0F);
            AddKey(HostKey.M, 0x6D, 0x4D, 0x0D, 0x0F);
            AddKey(HostKey.N, 0x6E, 0x4E, 0x0E, 0x0F);
            AddKey(HostKey.O, 0x6F, 0x4F, 0x0F, 0x0F);
            AddKey(HostKey.P, 0x70, 0x50, 0x10, 0x0F);
            AddKey(HostKey.Q, 0x71, 0x51, 0x11, 0x0F);
            AddKey(HostKey.R, 0x72, 0x52, 0x12, 0x0F);
            AddKey(HostKey.S, 0x73, 0x53, 0x13, 0x0F);
            AddKey(HostKey.T, 0x74, 0x54, 0x14, 0x0F);
            AddKey(HostKey.U, 0x75, 0x55, 0x15, 0x0F);
            AddKey(HostKey.V, 0x76, 0x56, 0x16, 0x0F);
            AddKey(HostKey.W, 0x77, 0x57, 0x17, 0x0F);
            AddKey(HostKey.X, 0x78, 0x58, 0x18, 0x0F);
            AddKey(HostKey.Y, 0x79, 0x59, 0x19, 0x0F);
            AddKey(HostKey.Z, 0x7A, 0x5A, 0x1A, 0x0F);

            // The Norwegian letters on the PC keys in the same place (layout 129903, a 7-bit
            // Norwegian set: æ ø å are 7B 7C 7D, Æ Ø Å 5B 5C 5D, Ctrl gives 1B 1C 1D), the same
            // codes the on-screen keyboard sends (TdvKeyboardLayout).
            AddKey(HostKey.NordicAE, 0x7B, 0x5B, 0x1B, 0x0F);
            AddKey(HostKey.NordicOE, 0x7C, 0x5C, 0x1C, 0x0F);
            AddKey(HostKey.NordicAA, 0x7D, 0x5D, 0x1D, 0x0F);

            // Number row, shifted to the Norwegian layout's symbols.
            AddKey(HostKey.D0, 0x30, 0x3D, 0x00, 0x17);
            AddKey(HostKey.D1, 0x31, 0x21, 0x00, 0x17);
            AddKey(HostKey.D2, 0x32, 0x22, 0x00, 0x17);
            AddKey(HostKey.D3, 0x33, 0x23, 0x00, 0x17);
            AddKey(HostKey.D4, 0x34, 0x24, 0x00, 0x17);
            AddKey(HostKey.D5, 0x35, 0x25, 0x00, 0x17);
            AddKey(HostKey.D6, 0x36, 0x26, 0x00, 0x17);
            AddKey(HostKey.D7, 0x37, 0x2F, 0x00, 0x17);
            AddKey(HostKey.D8, 0x38, 0x28, 0x00, 0x17);
            AddKey(HostKey.D9, 0x39, 0x29, 0x00, 0x17);

            // Cursor keys (the setup menu navigates with these).
            AddKey(HostKey.Up, 0xB1, 0x00, 0x00, 0x17);
            AddKey(HostKey.Down, 0xB2, 0x00, 0x00, 0x17);
            AddKey(HostKey.Right, 0xB3, 0x00, 0x00, 0x17);
            AddKey(HostKey.Left, 0xB4, 0x00, 0x00, 0x17);
            AddKey(HostKey.Home, 0xB8, 0x00, 0x00, 0x37);

            // ROLL UP (C47) and ROLL DOWN (C49) on the PC's Page Up and Page Down. The 129903
            // layout has no Page keys of its own; rolling the screen is what these two do, and
            // they are the only keys on the keyboard that move the text a screenful at a time.
            // Measured on the firmware: key code 0x0C reaches the host as 0x0C and 0x17 as 0x17.
            AddKey(HostKey.PageUp, 0x0C, 0x00, 0xC6, 0x1F);
            AddKey(HostKey.PageDown, 0x17, 0x00, 0xC5, 0x1F);

            // P1-P8 function keys.
            AddKey(HostKey.F1, 0xA0, 0xA8, 0x81, 0x3F);
            AddKey(HostKey.F2, 0xA1, 0xA9, 0x82, 0x3F);
            AddKey(HostKey.F3, 0xA2, 0xAA, 0x83, 0x3F);
            AddKey(HostKey.F4, 0xA3, 0xAB, 0x84, 0x3F);
            AddKey(HostKey.F5, 0xA4, 0xAC, 0x85, 0x3F);
            AddKey(HostKey.F6, 0xA5, 0xAD, 0x86, 0x3F);
            AddKey(HostKey.F7, 0xA6, 0xAE, 0x87, 0x3F);
            AddKey(HostKey.F8, 0xA7, 0xAF, 0x88, 0x3F);

            // Control keys.
            AddKey(HostKey.Space, 0x20, 0x00, 0x00, 0x1F);
            // PC Backspace = DEL (7F), the 4580 key where a PC has Backspace, as in every TDV emulator:
            // Ronny 2026-12-11. It sent 08 (cursor left) before; cursor left stays on the PC Left key.
            AddKey(HostKey.Back, 0x7F, 0x00, 0x00, 0x37);
            // PC Tab = A49, tab right (layout 961299: 09, shifted 99), the same as the TDV 2200 and the
            // other TDV emulators: Ronny 2026-12-11, after NOTIS-BG was found to move to the next form
            // field only on tab right. From 2026-12-06 until then it was F47, the TAB key left of Q
            // (09, shifted 8D). Ctrl + Tab gives F47's plain code 09; this table holds one Ctrl code
            // per key, so F47's shifted 8D has no PC key here.
            AddKey(HostKey.Tab, 0x09, 0x99, 0x09, 0x3F);
            AddKey(HostKey.Return, KeyCodeKeypadEnter, KeyCodeReturn, 0x00, 0x37);
            AddKey(HostKey.Escape, 0xDB, 0x00, 0x00, 0x37);
            AddKey(HostKey.Delete, 0x7F, 0x00, 0x00, 0x37);

            // Numeric keypad.
            AddKey(HostKey.NumPad0, 0xE0, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad1, 0xE1, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad2, 0xE2, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad3, 0xE3, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad4, 0xE4, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad5, 0xE5, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad6, 0xE6, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad7, 0xE7, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad8, 0xE8, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPad9, 0xE9, 0x00, 0x00, 0x17);
            AddKey(HostKey.Subtract, 0xEA, 0x00, 0x00, 0x17);
            AddKey(HostKey.Decimal, 0xEB, 0x00, 0x00, 0x17);
            AddKey(HostKey.NumPadEnter, KeyCodeKeypadEnter, 0x00, 0x00, 0x17);

            // System keys: LOCAL (G14) on F11 and HJELP (G53) on F12, both sending MODE with Shift.
            AddKey(HostKey.F11, 0x00, KeyCodeMode, 0x00, 0x0D);
            AddKey(HostKey.F12, 0x00, KeyCodeMode, 0x00, 0x0D);
            AddKey(HostKey.Pause, 0xFE, 0xF9, 0xF4, 0x3D);
            AddKey(HostKey.PrintScreen, 0x00, 0xFC, 0xFD, 0x3C);
        }

        private readonly struct Entry
        {
            public readonly byte Normal;
            public readonly byte Shift;
            public readonly byte Ctrl;
            public readonly byte Flags;
            public readonly bool Present;

            public Entry(byte normal, byte shift, byte ctrl, byte flags)
            {
                Normal = normal;
                Shift = shift;
                Ctrl = ctrl;
                Flags = flags;
                Present = true;
            }
        }
    }
}
