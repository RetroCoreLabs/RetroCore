//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// The Boolean processor: CLR, SETB, CPL on a bit or C, ANL and ORL into C, MOV between a bit
    /// and C (pages 2-33, 2-37, 2-38, 2-55, 2-62, 2-68).
    /// </summary>
    /// <remarks>
    /// CLR bit, SETB bit, CPL bit and MOV bit,C on a port bit are read-modify-write: they read
    /// the whole port latch and write the whole latch back (page 3-9). ANL C,bit, ORL C,bit and
    /// MOV C,bit read the pin.
    /// </remarks>
    internal static partial class Mcs51Ops
    {
        /// <summary>
        /// CLR bit (C2h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void ClrBit(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteBit(cpu.FetchCodeByte(), false);
        }

        /// <summary>
        /// CLR C (C3h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void ClrC(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.PSW = (byte)(cpu.S.PSW & ~Mcs51Sfr.PswCY);
        }

        /// <summary>
        /// SETB bit (D2h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void SetbBit(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteBit(cpu.FetchCodeByte(), true);
        }

        /// <summary>
        /// SETB C (D3h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void SetbC(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.PSW |= Mcs51Sfr.PswCY;
        }

        /// <summary>
        /// CPL bit (B2h): the bit is read from the latch for a port.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void CplBit(Mcs51Cpu cpu, byte opcode)
        {
            byte bit = cpu.FetchCodeByte();
            cpu.WriteBit(bit, !cpu.ReadBitLatch(bit));
        }

        /// <summary>
        /// CPL C (B3h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void CplC(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.PSW ^= Mcs51Sfr.PswCY;
        }

        /// <summary>
        /// ANL C,bit (82h) and ANL C,/bit (B0h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void AnlC(Mcs51Cpu cpu, byte opcode)
        {
            bool value = cpu.ReadBit(cpu.FetchCodeByte());
            if (opcode == 0xB0) value = !value;
            if (!value) cpu.S.PSW = (byte)(cpu.S.PSW & ~Mcs51Sfr.PswCY);
        }

        /// <summary>
        /// ORL C,bit (72h) and ORL C,/bit (A0h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void OrlC(Mcs51Cpu cpu, byte opcode)
        {
            bool value = cpu.ReadBit(cpu.FetchCodeByte());
            if (opcode == 0xA0) value = !value;
            if (value) cpu.S.PSW |= Mcs51Sfr.PswCY;
        }

        /// <summary>
        /// MOV C,bit (A2h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovCBit(Mcs51Cpu cpu, byte opcode)
        {
            bool value = cpu.ReadBit(cpu.FetchCodeByte());
            SetFlag(ref cpu.S, Mcs51Sfr.PswCY, value);
        }

        /// <summary>
        /// MOV bit,C (92h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void MovBitC(Mcs51Cpu cpu, byte opcode)
        {
            cpu.WriteBit(cpu.FetchCodeByte(), (cpu.S.PSW & Mcs51Sfr.PswCY) != 0);
        }
    }
}
