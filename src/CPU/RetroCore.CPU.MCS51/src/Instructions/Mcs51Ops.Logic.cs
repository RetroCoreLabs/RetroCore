//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Logic on bytes: ANL, ORL, XRL, CLR A, CPL A, the rotates and SWAP (pages 2-32 to 2-38,
    /// 2-61 to 2-63, 2-66, 2-67, 2-71). None of them changes a flag except RLC and RRC (CY).
    /// </summary>
    internal static partial class Mcs51Ops
    {
        /// <summary>
        /// ORL A,src (44h-4Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void OrlA(Mcs51Cpu cpu, byte opcode)
        {
            byte value = AccumulatorSource(cpu, opcode);
            cpu.S.ACC |= value;
        }

        /// <summary>
        /// ANL A,src (54h-5Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void AnlA(Mcs51Cpu cpu, byte opcode)
        {
            byte value = AccumulatorSource(cpu, opcode);
            cpu.S.ACC &= value;
        }

        /// <summary>
        /// XRL A,src (64h-6Fh).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void XrlA(Mcs51Cpu cpu, byte opcode)
        {
            byte value = AccumulatorSource(cpu, opcode);
            cpu.S.ACC ^= value;
        }

        /// <summary>
        /// ORL direct,A (42h) and ORL direct,#data (43h). Read-modify-write: a port is read from
        /// its latch (page 3-9).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void OrlDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            byte value = (opcode & 1) != 0 ? cpu.FetchCodeByte() : cpu.S.ACC;
            cpu.WriteDirect(address, (byte)(cpu.ReadDirectLatch(address) | value));
        }

        /// <summary>
        /// ANL direct,A (52h) and ANL direct,#data (53h). Read-modify-write.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void AnlDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            byte value = (opcode & 1) != 0 ? cpu.FetchCodeByte() : cpu.S.ACC;
            cpu.WriteDirect(address, (byte)(cpu.ReadDirectLatch(address) & value));
        }

        /// <summary>
        /// XRL direct,A (62h) and XRL direct,#data (63h). Read-modify-write.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void XrlDirect(Mcs51Cpu cpu, byte opcode)
        {
            byte address = cpu.FetchCodeByte();
            byte value = (opcode & 1) != 0 ? cpu.FetchCodeByte() : cpu.S.ACC;
            cpu.WriteDirect(address, (byte)(cpu.ReadDirectLatch(address) ^ value));
        }

        /// <summary>
        /// CLR A (E4h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void ClrA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.ACC = 0;
        }

        /// <summary>
        /// CPL A (F4h).
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void CplA(Mcs51Cpu cpu, byte opcode)
        {
            cpu.S.ACC = (byte)~cpu.S.ACC;
        }

        /// <summary>
        /// RR A (03h): rotate right, bit 0 into bit 7.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void RrA(Mcs51Cpu cpu, byte opcode)
        {
            int a = cpu.S.ACC;
            cpu.S.ACC = (byte)((a >> 1) | (a << 7));
        }

        /// <summary>
        /// RRC A (13h): rotate right through carry.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void RrcA(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            int a = s.ACC;
            s.ACC = (byte)((a >> 1) | (Carry(ref s) << 7));
            SetFlag(ref s, Mcs51Sfr.PswCY, (a & 1) != 0);
        }

        /// <summary>
        /// RL A (23h): rotate left, bit 7 into bit 0.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void RlA(Mcs51Cpu cpu, byte opcode)
        {
            int a = cpu.S.ACC;
            cpu.S.ACC = (byte)((a << 1) | (a >> 7));
        }

        /// <summary>
        /// RLC A (33h): rotate left through carry.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void RlcA(Mcs51Cpu cpu, byte opcode)
        {
            ref CpuStateMcs51 s = ref cpu.S;
            int a = s.ACC;
            s.ACC = (byte)((a << 1) | Carry(ref s));
            SetFlag(ref s, Mcs51Sfr.PswCY, (a & 0x80) != 0);
        }

        /// <summary>
        /// SWAP A (C4h): exchange the two nibbles.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="opcode">
        /// The opcode.
        /// </param>
        internal static void SwapA(Mcs51Cpu cpu, byte opcode)
        {
            int a = cpu.S.ACC;
            cpu.S.ACC = (byte)((a << 4) | (a >> 4));
        }
    }
}
