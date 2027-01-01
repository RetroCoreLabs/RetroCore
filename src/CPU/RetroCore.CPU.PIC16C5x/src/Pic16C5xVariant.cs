//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// The devices this package emulates. They share one instruction set and differ in memory size, ports,
    /// clock division and in what the CMOS parts added to the NMOS ones.
    /// </summary>
    /// <remarks>
    /// Sources: Microchip "PIC16C5X Data Sheet" DS30453D (2002), Table 1-1 (page 6), for the CMOS parts;
    /// General Instrument "PIC Series Microcomputer Data Manual" (April 1983), page 34, and
    /// "Microelectronics Data Catalog" (1980) for the PIC1650A and PIC1655A; Microchip "PIC1654S" DS33013A,
    /// "1990 Data Book" pages 4-35 to 4-50, for the PIC1654S.
    /// </remarks>
    public enum Pic16C5xVariant
    {
        /// <summary>
        /// Microchip PIC16C54 — CMOS, 512 words, 25 bytes of RAM, ports A and B.
        /// </summary>
        Pic16C54,

        /// <summary>
        /// Microchip PIC16C55 — CMOS, 512 words, 24 bytes of RAM, ports A, B and C.
        /// </summary>
        Pic16C55,

        /// <summary>
        /// Microchip PIC16C56 — CMOS, 1024 words, 25 bytes of RAM, ports A and B.
        /// </summary>
        Pic16C56,

        /// <summary>
        /// Microchip PIC16C57 — CMOS, 2048 words, 72 bytes of RAM in four banks, ports A, B and C.
        /// </summary>
        Pic16C57,

        /// <summary>
        /// Microchip PIC16C58 — CMOS, 2048 words, 73 bytes of RAM in four banks, ports A and B.
        /// </summary>
        Pic16C58,

        /// <summary>
        /// General Instrument PIC1650A — NMOS, 512 words, 23 bytes of RAM, ports A, B, C and D.
        /// </summary>
        Pic1650,

        /// <summary>
        /// PIC1654S — NMOS, 512 words, 25 bytes of RAM, ports A and B, eight clocks for an instruction cycle.
        /// </summary>
        Pic1654S,

        /// <summary>
        /// General Instrument PIC1655A — NMOS, 512 words, 24 bytes of RAM, port A for input, port B for
        /// output, port C for both.
        /// </summary>
        Pic1655
    }

    /// <summary>
    /// What one device of the family has: sizes, masks and ports. Worked out once, when the CPU is made.
    /// </summary>
    public readonly struct Pic16C5xVariantProfile
    {
        // The file address of port A. The other ports follow it, then the RAM.
        private const int PortAFile = 5;

        /// <summary>
        /// The device.
        /// </summary>
        public readonly Pic16C5xVariant Variant;

        /// <summary>
        /// Bits in the program counter: 9, 10 or 11.
        /// </summary>
        public readonly int ProgramWidth;

        /// <summary>
        /// The highest program address. It is also the reset vector: a reset sets every bit of the program
        /// counter (DS30453D, 6.5.2, page 32; the NMOS parts start at octal 777, DS33013A page 4-36).
        /// </summary>
        public readonly ushort ProgramMask;

        /// <summary>
        /// The bits of FSR that choose a RAM bank: 60h on the PIC16C57 and C58, 0 on a part with one bank.
        /// </summary>
        public readonly byte BankMask;

        /// <summary>
        /// The bits of FSR that do not exist and read as 1.
        /// </summary>
        public readonly byte FsrOnes;

        /// <summary>
        /// Number of ports, from port A on: 2, 3 or 4.
        /// </summary>
        public readonly int PortCount;

        /// <summary>
        /// The file address of the first byte of RAM.
        /// </summary>
        public readonly int RamStart;

        /// <summary>
        /// Bytes of RAM, all banks together.
        /// </summary>
        public readonly int RamBytes;

        /// <summary>
        /// True for the NMOS parts PIC1650A, PIC1654S and PIC1655A. They have no TRIS, OPTION, SLEEP and
        /// CLRWDT, no prescaler and no watchdog, bits 3 to 7 of STATUS are ones, and a port pin is an input
        /// when its latch holds a 1.
        /// </summary>
        public readonly bool IsNmos;

        /// <summary>
        /// True for the PIC1655A: port A has inputs only, port B has outputs only.
        /// </summary>
        public readonly bool HasOneWayPorts;

        /// <summary>
        /// The bits of port A a read can give; the others read as 0.
        /// </summary>
        public readonly byte PortAReadMask;

        /// <summary>
        /// Oscillator clocks in one instruction cycle: 8 on the PIC1654S, 4 on the others.
        /// </summary>
        public readonly int ClockDivider;

        private Pic16C5xVariantProfile(Pic16C5xVariant variant, int programWidth, int portCount, bool banked = false, bool nmos = false,
            bool oneWayPorts = false, byte portAReadMask = 0x0F, int clockDivider = 4)
        {
            Variant = variant;
            ProgramWidth = programWidth;
            ProgramMask = (ushort)((1 << programWidth) - 1);
            BankMask = banked ? (byte)0x60 : (byte)0x00;
            FsrOnes = banked ? (byte)0x80 : (byte)0xE0;
            PortCount = portCount;
            RamStart = PortAFile + portCount;
            // File addresses 10h to 1Fh exist once for each bank, those below only once.
            RamBytes = 32 - RamStart + (banked ? 3 * 16 : 0);
            IsNmos = nmos;
            HasOneWayPorts = oneWayPorts;
            PortAReadMask = portAReadMask;
            ClockDivider = clockDivider;
        }

        /// <summary>
        /// Gives what a device has.
        /// </summary>
        /// <remarks>
        /// Program and RAM sizes and ports of the CMOS parts: DS30453D Table 1-1 (page 6) and Figures 6-4 to
        /// 6-6 (pages 26 and 27); FSR: 6.7 (page 33); four clocks: 3.1 (page 13). NMOS parts: the 1983 data
        /// manual, page 34, with four clocks for the PIC1650A and PIC1655A (page 31). The PIC1654S: "The
        /// frequency of oscillation is 8 times the instruction cycle frequency" (DS33013A, page 4-37).
        /// </remarks>
        /// <param name="variant">
        /// The device.
        /// </param>
        /// <returns>
        /// Its sizes, masks and ports.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// There is no such device.
        /// </exception>
        public static Pic16C5xVariantProfile Resolve(Pic16C5xVariant variant)
        {
            switch (variant)
            {
                case Pic16C5xVariant.Pic16C54: return new Pic16C5xVariantProfile(variant, 9, 2);
                case Pic16C5xVariant.Pic16C55: return new Pic16C5xVariantProfile(variant, 9, 3);
                case Pic16C5xVariant.Pic16C56: return new Pic16C5xVariantProfile(variant, 10, 2);
                case Pic16C5xVariant.Pic16C57: return new Pic16C5xVariantProfile(variant, 11, 3, banked: true);
                case Pic16C5xVariant.Pic16C58: return new Pic16C5xVariantProfile(variant, 11, 2, banked: true);
                case Pic16C5xVariant.Pic1650: return new Pic16C5xVariantProfile(variant, 9, 4, nmos: true, portAReadMask: 0xFF);
                // Port A has four pins: "The four MSB's are always read as logic 0's" (DS33013A, page 4-37).
                case Pic16C5xVariant.Pic1654S: return new Pic16C5xVariantProfile(variant, 9, 2, nmos: true, clockDivider: 8);
                case Pic16C5xVariant.Pic1655: return new Pic16C5xVariantProfile(variant, 9, 3, nmos: true, oneWayPorts: true);
                default: throw new ArgumentOutOfRangeException(nameof(variant), variant, "no such PIC device");
            }
        }
    }
}
