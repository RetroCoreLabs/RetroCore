//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Amiga.Input
{
    // The Amiga key code for each PC key. Codes: Amiga Hardware Reference Manual, appendix G, "Matrix
    // Table"; they say where a key sits, so a PC key gets the code of the Amiga key in its place.
    // The pad's ( and ) have no PC key of their own and are only on the on-screen keyboard.
    internal static class AmigaKeyMap
    {
        public static bool TryGetCode(HostKey key, out byte code)
        {
            int found = Find(key);
            code = (byte)(found < 0 ? 0 : found);
            return found >= 0;
        }

        private static int Find(HostKey key)
        {
            switch (key)
            {
                case HostKey.Oem3: return 0x00;          // `
                case HostKey.NordicPipeSection: return 0x00;
                case HostKey.D1: return 0x01;
                case HostKey.D2: return 0x02;
                case HostKey.D3: return 0x03;
                case HostKey.D4: return 0x04;
                case HostKey.D5: return 0x05;
                case HostKey.D6: return 0x06;
                case HostKey.D7: return 0x07;
                case HostKey.D8: return 0x08;
                case HostKey.D9: return 0x09;
                case HostKey.D0: return 0x0A;
                case HostKey.OemMinus: return 0x0B;
                case HostKey.OemPlus: return 0x0C;       // =
                case HostKey.Oem5: return 0x0D;          // \
                case HostKey.NumPad0: return 0x0F;

                case HostKey.Q: return 0x10;
                case HostKey.W: return 0x11;
                case HostKey.E: return 0x12;
                case HostKey.R: return 0x13;
                case HostKey.T: return 0x14;
                case HostKey.Y: return 0x15;
                case HostKey.U: return 0x16;
                case HostKey.I: return 0x17;
                case HostKey.O: return 0x18;
                case HostKey.P: return 0x19;
                case HostKey.Oem4: return 0x1A;          // [
                case HostKey.NordicAA: return 0x1A;
                case HostKey.Oem6: return 0x1B;          // ]
                case HostKey.NordicDiaeresis: return 0x1B;
                case HostKey.NumPad1: return 0x1D;
                case HostKey.NumPad2: return 0x1E;
                case HostKey.NumPad3: return 0x1F;

                case HostKey.A: return 0x20;
                case HostKey.S: return 0x21;
                case HostKey.D: return 0x22;
                case HostKey.F: return 0x23;
                case HostKey.G: return 0x24;
                case HostKey.H: return 0x25;
                case HostKey.J: return 0x26;
                case HostKey.K: return 0x27;
                case HostKey.L: return 0x28;
                case HostKey.Oem1: return 0x29;          // ;
                case HostKey.NordicOE: return 0x29;
                case HostKey.Oem7: return 0x2A;          // '
                case HostKey.NordicAE: return 0x2A;
                case HostKey.NordicAposAsterisk: return 0x2B;   // the key cut out of Return
                case HostKey.NumPad4: return 0x2D;
                case HostKey.NumPad5: return 0x2E;
                case HostKey.NumPad6: return 0x2F;

                case HostKey.Oem102: return 0x30;        // the key cut out of the left Shift
                case HostKey.NordicLessGreater: return 0x30;
                case HostKey.Z: return 0x31;
                case HostKey.X: return 0x32;
                case HostKey.C: return 0x33;
                case HostKey.V: return 0x34;
                case HostKey.B: return 0x35;
                case HostKey.N: return 0x36;
                case HostKey.M: return 0x37;
                case HostKey.OemComma: return 0x38;
                case HostKey.OemPeriod: return 0x39;
                case HostKey.Oem2: return 0x3A;          // /
                case HostKey.Decimal: return 0x3C;
                case HostKey.NumPad7: return 0x3D;
                case HostKey.NumPad8: return 0x3E;
                case HostKey.NumPad9: return 0x3F;

                case HostKey.Space: return 0x40;
                case HostKey.Back: return 0x41;
                case HostKey.Tab: return 0x42;
                case HostKey.NumPadEnter: return 0x43;
                case HostKey.Return: return 0x44;
                case HostKey.Escape: return 0x45;
                case HostKey.Delete: return 0x46;
                case HostKey.Subtract: return 0x4A;
                case HostKey.Up: return 0x4C;
                case HostKey.Down: return 0x4D;
                case HostKey.Right: return 0x4E;
                case HostKey.Left: return 0x4F;

                case HostKey.F1: return 0x50;
                case HostKey.F2: return 0x51;
                case HostKey.F3: return 0x52;
                case HostKey.F4: return 0x53;
                case HostKey.F5: return 0x54;
                case HostKey.F6: return 0x55;
                case HostKey.F7: return 0x56;
                case HostKey.F8: return 0x57;
                case HostKey.F9: return 0x58;
                case HostKey.F10: return 0x59;
                case HostKey.Divide: return 0x5C;
                case HostKey.Multiply: return 0x5D;
                case HostKey.Add: return 0x5E;
                case HostKey.Help: return 0x5F;
                case HostKey.Insert: return 0x5F;        // a PC keyboard has no Help

                case HostKey.LeftShift: return 0x60;
                case HostKey.RightShift: return 0x61;
                case HostKey.CapsLock: return AmigaKeyboard.CapsLock;
                case HostKey.LeftCtrl: return 0x63;
                case HostKey.RightCtrl: return 0x63;     // the Amiga has one Ctrl key
                case HostKey.LeftAlt: return 0x64;
                case HostKey.RightAlt: return 0x65;
                case HostKey.LWin: return 0x66;
                case HostKey.RWin: return 0x67;
                case HostKey.Apps: return 0x67;          // many PC keyboards have this and no right Win
                default: return -1;
            }
        }
    }
}
