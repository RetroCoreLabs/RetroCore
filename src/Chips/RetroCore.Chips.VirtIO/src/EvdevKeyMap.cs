//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Linux include/uapi/linux/input-event-codes.h (the KEY_* numbers, read in the 6.19.14
//   source), which the VIRTIO Input Device chapter names as the meaning of event codes.
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// Maps a host key to the Linux evdev key code at the same position on a PC keyboard.
    /// </summary>
    /// <remarks>
    /// Both sides name physical keys, not characters: the guest's own keymap decides what a key
    /// types. The OEM keys are mapped by their US position (<see cref="HostKey.Oem4"/> is the key
    /// right of P, KEY_LEFTBRACE); the Nordic names by the position their documentation gives
    /// (<see cref="HostKey.NordicAA"/> is also the key right of P). Keys a PC keyboard has no
    /// evdev code for (browser and launch keys, F13 and up) are not mapped.
    /// </remarks>
    public static class EvdevKeyMap
    {
        private static readonly ushort[] s_codes = Build();

        /// <summary>
        /// Every evdev key code the map produces, for a keyboard's EV_KEY bitmap.
        /// </summary>
        public static ushort[] AllCodes { get; } = Collect();

        /// <summary>
        /// Looks a host key up.
        /// </summary>
        /// <param name="key">
        /// The host key.
        /// </param>
        /// <param name="code">
        /// The evdev KEY_* code, or 0 when the key has none.
        /// </param>
        /// <returns>
        /// True when the key has a code.
        /// </returns>
        public static bool TryMap(HostKey key, out ushort code)
        {
            int index = (int)key;
            code = index >= 0 && index < s_codes.Length ? s_codes[index] : (ushort)0;
            return code != 0;
        }

        private static ushort[] Build()
        {
            ushort[] c = new ushort[256];
            c[(int)HostKey.Escape] = 1;
            c[(int)HostKey.D1] = 2;
            c[(int)HostKey.D2] = 3;
            c[(int)HostKey.D3] = 4;
            c[(int)HostKey.D4] = 5;
            c[(int)HostKey.D5] = 6;
            c[(int)HostKey.D6] = 7;
            c[(int)HostKey.D7] = 8;
            c[(int)HostKey.D8] = 9;
            c[(int)HostKey.D9] = 10;
            c[(int)HostKey.D0] = 11;
            c[(int)HostKey.OemMinus] = 12;      // KEY_MINUS
            c[(int)HostKey.OemPlus] = 13;       // KEY_EQUAL
            c[(int)HostKey.Back] = 14;          // KEY_BACKSPACE
            c[(int)HostKey.Tab] = 15;
            c[(int)HostKey.Q] = 16;
            c[(int)HostKey.W] = 17;
            c[(int)HostKey.E] = 18;
            c[(int)HostKey.R] = 19;
            c[(int)HostKey.T] = 20;
            c[(int)HostKey.Y] = 21;
            c[(int)HostKey.U] = 22;
            c[(int)HostKey.I] = 23;
            c[(int)HostKey.O] = 24;
            c[(int)HostKey.P] = 25;
            c[(int)HostKey.Oem4] = 26;          // KEY_LEFTBRACE, right of P
            c[(int)HostKey.NordicAA] = 26;
            c[(int)HostKey.Oem6] = 27;          // KEY_RIGHTBRACE
            c[(int)HostKey.NordicDiaeresis] = 27;
            c[(int)HostKey.Return] = 28;        // KEY_ENTER
            c[(int)HostKey.LeftCtrl] = 29;
            c[(int)HostKey.A] = 30;
            c[(int)HostKey.S] = 31;
            c[(int)HostKey.D] = 32;
            c[(int)HostKey.F] = 33;
            c[(int)HostKey.G] = 34;
            c[(int)HostKey.H] = 35;
            c[(int)HostKey.J] = 36;
            c[(int)HostKey.K] = 37;
            c[(int)HostKey.L] = 38;
            c[(int)HostKey.Oem1] = 39;          // KEY_SEMICOLON, right of L
            c[(int)HostKey.NordicAE] = 39;
            c[(int)HostKey.Oem7] = 40;          // KEY_APOSTROPHE
            c[(int)HostKey.NordicOE] = 40;
            c[(int)HostKey.Oem3] = 41;          // KEY_GRAVE, left of 1
            c[(int)HostKey.NordicPipeSection] = 41;
            c[(int)HostKey.LeftShift] = 42;
            c[(int)HostKey.Oem5] = 43;          // KEY_BACKSLASH
            c[(int)HostKey.NordicAposAsterisk] = 43;
            c[(int)HostKey.Z] = 44;
            c[(int)HostKey.X] = 45;
            c[(int)HostKey.C] = 46;
            c[(int)HostKey.V] = 47;
            c[(int)HostKey.B] = 48;
            c[(int)HostKey.N] = 49;
            c[(int)HostKey.M] = 50;
            c[(int)HostKey.OemComma] = 51;
            c[(int)HostKey.OemPeriod] = 52;     // KEY_DOT
            c[(int)HostKey.Oem2] = 53;          // KEY_SLASH
            c[(int)HostKey.RightShift] = 54;
            c[(int)HostKey.Multiply] = 55;      // KEY_KPASTERISK
            c[(int)HostKey.LeftAlt] = 56;
            c[(int)HostKey.Space] = 57;
            c[(int)HostKey.CapsLock] = 58;
            c[(int)HostKey.F1] = 59;
            c[(int)HostKey.F2] = 60;
            c[(int)HostKey.F3] = 61;
            c[(int)HostKey.F4] = 62;
            c[(int)HostKey.F5] = 63;
            c[(int)HostKey.F6] = 64;
            c[(int)HostKey.F7] = 65;
            c[(int)HostKey.F8] = 66;
            c[(int)HostKey.F9] = 67;
            c[(int)HostKey.F10] = 68;
            c[(int)HostKey.NumLock] = 69;
            c[(int)HostKey.Scroll] = 70;        // KEY_SCROLLLOCK
            c[(int)HostKey.NumPad7] = 71;
            c[(int)HostKey.NumPad8] = 72;
            c[(int)HostKey.NumPad9] = 73;
            c[(int)HostKey.Subtract] = 74;      // KEY_KPMINUS
            c[(int)HostKey.NumPad4] = 75;
            c[(int)HostKey.NumPad5] = 76;
            c[(int)HostKey.NumPad6] = 77;
            c[(int)HostKey.Add] = 78;           // KEY_KPPLUS
            c[(int)HostKey.NumPad1] = 79;
            c[(int)HostKey.NumPad2] = 80;
            c[(int)HostKey.NumPad3] = 81;
            c[(int)HostKey.NumPad0] = 82;
            c[(int)HostKey.Decimal] = 83;       // KEY_KPDOT
            c[(int)HostKey.Oem102] = 86;        // KEY_102ND, between left Shift and Z
            c[(int)HostKey.NordicLessGreater] = 86;
            c[(int)HostKey.F11] = 87;
            c[(int)HostKey.F12] = 88;
            c[(int)HostKey.NumPadEnter] = 96;   // KEY_KPENTER
            c[(int)HostKey.RightCtrl] = 97;
            c[(int)HostKey.Divide] = 98;        // KEY_KPSLASH
            c[(int)HostKey.PrintScreen] = 99;   // KEY_SYSRQ
            c[(int)HostKey.RightAlt] = 100;
            c[(int)HostKey.Home] = 102;
            c[(int)HostKey.Up] = 103;
            c[(int)HostKey.PageUp] = 104;
            c[(int)HostKey.Left] = 105;
            c[(int)HostKey.Right] = 106;
            c[(int)HostKey.End] = 107;
            c[(int)HostKey.Down] = 108;
            c[(int)HostKey.PageDown] = 109;
            c[(int)HostKey.Insert] = 110;
            c[(int)HostKey.Delete] = 111;
            c[(int)HostKey.VolumeMute] = 113;   // KEY_MUTE
            c[(int)HostKey.VolumeDown] = 114;
            c[(int)HostKey.VolumeUp] = 115;
            c[(int)HostKey.NumPadEquals] = 117; // KEY_KPEQUAL
            c[(int)HostKey.Pause] = 119;
            c[(int)HostKey.LWin] = 125;         // KEY_LEFTMETA
            c[(int)HostKey.RWin] = 126;         // KEY_RIGHTMETA
            c[(int)HostKey.Apps] = 127;         // KEY_COMPOSE, the menu key
            return c;
        }

        // The distinct codes in the table, lowest first.
        private static ushort[] Collect()
        {
            bool[] seen = new bool[128];
            int count = 0;
            for (int i = 0; i < s_codes.Length; i++)
            {
                ushort code = s_codes[i];
                if (code != 0 && !seen[code])
                {
                    seen[code] = true;
                    count++;
                }
            }
            ushort[] all = new ushort[count];
            int n = 0;
            for (ushort code = 1; code < seen.Length; code++)
            {
                if (seen[code]) all[n++] = code;
            }
            return all;
        }
    }
}
