//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Tcu2703
{
    /// <summary>
    /// The command codes of the 2703 (IBM 2703 Transmission Control, Component Description
    /// GA27-2703-2, Figure 7 "Start/Stop Commands", page 26, read from the page image; the binary
    /// synchronous list, page 56: Set Mode 23, Enable 27, Dial 29, Write 01, Read 02, Prepare 06,
    /// Disable 2F, Poll 09, Address Prepare 1E, Search 0E).
    /// </summary>
    public static class Tcu2703Commands
    {
        /// <summary>Write: bytes from the channel go out on the line (page 25).</summary>
        public const byte Write = 0x01;

        /// <summary>Wrap: like Write, into the line with the lowest address (page 25).</summary>
        public const byte Wrap = 0x05;

        /// <summary>Break: continuous space, one character of space per byte (page 25).</summary>
        public const byte Break = 0x0D;

        /// <summary>Poll: IBM Terminal Controls Type I and II only (page 25).</summary>
        public const byte Poll = 0x09;

        /// <summary>Dial: the Autocall feature only (page 27).</summary>
        public const byte Dial = 0x29;

        /// <summary>Read (page 27).</summary>
        public const byte Read = 0x02;

        /// <summary>Prepare: ends when a character starts on the line (page 27).</summary>
        public const byte Prepare = 0x06;

        /// <summary>Inhibit: Read without the idle-line timeout (page 27).</summary>
        public const byte Inhibit = 0x0A;

        /// <summary>Search: Telegraph Terminal Control Type I only (page 28).</summary>
        public const byte Search = 0x0E;

        /// <summary>Enable: set the 'enable' latch and wait for the line to become operational (page 28).</summary>
        public const byte Enable = 0x27;

        /// <summary>Disable: reset the 'enable' latch (page 28).</summary>
        public const byte Disable = 0x2F;

        /// <summary>Sense: one sense byte (page 31).</summary>
        public const byte Sense = 0x04;

        /// <summary>I/O No-Op (page 28).</summary>
        public const byte NoOp = 0x03;

        /// <summary>Reserve: the Two-Processor Switch feature only.</summary>
        public const byte Reserve = 0xF4;

        /// <summary>Release: the Two-Processor Switch feature only.</summary>
        public const byte Release = 0xD4;

        /// <summary>Sadzer: a 2702 command, an I/O No-Op on the 2703 (page 28).</summary>
        public const byte Sadzer = 0x13;

        /// <summary>Sadone (page 28).</summary>
        public const byte Sadone = 0x17;

        /// <summary>Sadtwo (page 28).</summary>
        public const byte Sadtwo = 0x1B;

        /// <summary>Sadthree (page 28).</summary>
        public const byte Sadthree = 0x1F;

        /// <summary>Set Mode: a binary synchronous line only, one byte of operating conditions (GA27-2703-2 page 56, "Binary Synchronous Commands").</summary>
        public const byte SetMode = 0x23;

        /// <summary>Address Prepare (Adprep): binary synchronous, the Station-Selection feature only (page 56).</summary>
        public const byte AddressPrepare = 0x1E;
    }

    /// <summary>The sense byte of a 2703 line (GA27-2703-2 pages 31-34.1, "Sense-Byte Conditions"; bit 0 is the high-order bit).</summary>
    public static class Tcu2703Sense
    {
        /// <summary>Bit 0, command reject.</summary>
        public const byte CommandReject = 0x80;

        /// <summary>Bit 1, intervention required.</summary>
        public const byte InterventionRequired = 0x40;

        /// <summary>Bit 2, bus-out check.</summary>
        public const byte BusOutCheck = 0x20;

        /// <summary>Bit 3, equipment check.</summary>
        public const byte EquipmentCheck = 0x10;

        /// <summary>Bit 4, data check.</summary>
        public const byte DataCheck = 0x08;

        /// <summary>Bit 5, overrun.</summary>
        public const byte Overrun = 0x04;

        /// <summary>Bit 6, lost data.</summary>
        public const byte LostData = 0x02;

        /// <summary>Bit 7, timeout.</summary>
        public const byte Timeout = 0x01;
    }
}
