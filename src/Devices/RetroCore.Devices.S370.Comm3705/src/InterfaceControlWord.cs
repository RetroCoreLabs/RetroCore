//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Comm3705
{
    /// <summary>
    /// An interface control word of a type 2 scanner: 46 bits (SY27-0107-6 pages B-060 to B-081;
    /// GC30-3004-6 pages 7-5 to 7-9 and 7-20 to 7-23).
    /// </summary>
    internal struct InterfaceControlWord
    {
        /// <summary>SCF 0: abort.</summary>
        public const int Abort = 0x80;

        /// <summary>SCF 1: service request interlock.</summary>
        public const int Service = 0x40;

        /// <summary>SCF 2: character overrun or underrun, or a flag off its place.</summary>
        public const int Overrun = 0x20;

        /// <summary>SCF 3: modem check.</summary>
        public const int ModemCheck = 0x10;

        /// <summary>SCF 4: received line signal detector.</summary>
        public const int Carrier = 0x08;

        /// <summary>SCF 5: flag detected, or zero insertion off for the character being sent.</summary>
        public const int Flag = 0x04;

        /// <summary>SCF 6: the program's own.</summary>
        public const int ProgramFlag = 0x02;

        /// <summary>SCF 7: zero insertion off for the next character.</summary>
        public const int PadFlag = 0x01;

        /// <summary>SDF 9.</summary>
        public const int LastSerial = 0x001;

        /// <summary>The tag in SDF 2.</summary>
        public const int Tag = 0x080;

        /// <summary>Bits 0-7: secondary control field, bit 0 first.</summary>
        public int Scf;

        /// <summary>Bits 8-15: parallel data field, bit 0 first.</summary>
        public int Pdf;

        /// <summary>Bits 16-19: line control definer.</summary>
        public int Lcd;

        /// <summary>Bits 20-23: primary control field.</summary>
        public int Pcf;

        /// <summary>Bits 24-33: serial data field, SDF 0 first (ten bits).</summary>
        public int Sdf;

        /// <summary>Bits 34-36: ones counter.</summary>
        public int Ones;

        /// <summary>Bit 37: last line state.</summary>
        public bool LastState;

        /// <summary>Bit 38: display request.</summary>
        public bool Display;

        /// <summary>Bits 39 and 40, reserved; the program sets them.</summary>
        public int Reserved;

        /// <summary>Bit 41: level 2 interrupt pending.</summary>
        public bool Pending;

        /// <summary>Bits 42 and 43: priority, 3 the highest.</summary>
        public int Priority;

        /// <summary>Bit 44: NRZI.</summary>
        public bool Nrzi;

        /// <summary>Gets a value indicating whether the line control is SDLC.</summary>
        public readonly bool Sdlc => (Lcd & 0xE) == 0x8;

        /// <summary>Gets a value indicating whether the line control is binary synchronous.</summary>
        public readonly bool Bsc => (Lcd & 0xE) == 0xC;

        /// <summary>Gets a value indicating whether the state is one that sends.</summary>
        public readonly bool Transmits => Pcf is 0x8 or 0x9 or 0xA or 0xC or 0xD;

        /// <summary>Gets bits 0-15, Input X'44'.</summary>
        public readonly ushort Input44 => (ushort)((Scf << 8) | Pdf);

        /// <summary>Gets bits 16-31, Input X'45'.</summary>
        public readonly ushort Input45 => (ushort)((Lcd << 12) | (Pcf << 8) | (Sdf >> 2));

        /// <summary>Gets bits 32-45, Input X'47' (page B-140).</summary>
        public readonly ushort Input47 => (ushort)(((Sdf & 3) << 14) | (Ones << 11) | (LastState ? 0x0400 : 0) | (Display ? 0x0200 : 0)
            | (Reserved << 7) | (Pending ? 0x0040 : 0) | (Priority << 4) | (Nrzi ? 0x0008 : 0));

        /// <summary>Whether every bit is the same.</summary>
        public readonly bool SameAs(in InterfaceControlWord other)
            => Scf == other.Scf && Pdf == other.Pdf && Lcd == other.Lcd && Pcf == other.Pcf && Sdf == other.Sdf && Ones == other.Ones
                && LastState == other.LastState && Display == other.Display && Reserved == other.Reserved && Pending == other.Pending
                && Priority == other.Priority && Nrzi == other.Nrzi;
    }
}
