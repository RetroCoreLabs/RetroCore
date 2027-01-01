// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// What the 68040 and the 68060 put on the stack for a bus error, a page that is not there, and an odd address.
    /// </summary>
    /// <remarks>
    /// <para>M68040 User's Manual, section 8.4.6, and M68060 User's Manual, section 8.4.4. The addresses of both are
    /// in <see cref="Mc68040Mmu"/>.</para>
    /// <para><b>The instruction starts again</b></para>
    /// A 68060 starts the instruction that failed again after RTE, and this core does so for every processor. A real
    /// 68040 does it only for a read: a write that failed is left in the frame as a write-back, the handler writes it and
    /// RTE goes on after the instruction. Here the frame of a 68040 tells of no write-back that waits, and its PC is the
    /// instruction that failed. A handler looks at the V bit of each write-back before it writes, so the page is made
    /// ready and the instruction does the write itself.
    /// </remarks>
    internal static class AccessErrorFrames
    {
        private const ushort VectorBusError = 2 * 4;
        private const ushort VectorAddressError = 3 * 4;

        // The special status word of the 68040, figure 8-7.
        private const int SecondPage = 0x0800;
        private const int TranslationFault = 0x0400;
        private const int Read040 = 0x0100;

        // The fault status long word of the 68060, figure 8-6.
        private const uint Instruction = 0x0000_8000;
        private const uint NotTheFirstPart = 0x0800_0000;
        private const uint Write060 = 0x0080_0000;
        private const uint Read060 = 0x0100_0000;
        private const uint BusErrorOnRead = 0x0020;
        private const uint BusErrorOnWrite = 0x0010;

        /// <summary>
        /// Tells whether RTE of this processor has a frame format. The others give a format error.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state of a 68040 or 68060.
        /// </param>
        /// <param name="format">
        /// The format from the frame.
        /// </param>
        /// <returns>
        /// True for 0 to 3 and 7 on a 68040, and for 0, 2, 3 and 4 on a 68060.
        /// </returns>
        internal static bool IsKnown(ref CpuState cpu, int format)
        {
            if (format == 0 || format == 2 || format == 3) return true;
            return cpu.Is060 != 0 ? format == 4 : format == 1 || format == 7;
        }

        /// <summary>
        /// Pushes the frame of an access error.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state, in supervisor mode and with the supervisor's stack.
        /// </param>
        /// <param name="address">
        /// The address of the access. For a bus error the one on the bus.
        /// </param>
        /// <param name="isRead">
        /// True for a read or an instruction fetch.
        /// </param>
        /// <param name="functionCode">
        /// The function code of the access.
        /// </param>
        /// <param name="status">
        /// The status register before the error.
        /// </param>
        internal static void PushAccessError(ref CpuState cpu, uint address, bool isRead, int functionCode, ushort status)
        {
            uint reason = cpu.FaultReason;
            int before = cpu.AccessBytesBefore;
            int bytes = cpu.AccessBytes;
            bool isTranslated = cpu.MmuEnabled != 0;
            cpu.FaultReason = 0;
            cpu.AccessBytesBefore = 0;

            // The frame has the logical address of the first byte, also when the error is in the second page.
            if (isTranslated) address = cpu.AccessLogical - (uint)before;
            uint sp = RegisterAccess.ReadA(ref cpu, 7);
            if (cpu.Is060 != 0)
            {
                uint faultStatus = reason | Transfer(functionCode) << 16 | (isRead ? Read060 : Write060);
                if (reason == 0) faultStatus |= isRead ? BusErrorOnRead : BusErrorOnWrite;
                if ((functionCode & 3) == 2)
                {
                    // For a word after the first the address is still that of the first word of the instruction.
                    faultStatus |= Instruction;
                    if (address != cpu.PPC) faultStatus |= NotTheFirstPart;
                    address = cpu.PPC;
                }
                else if (before != 0) faultStatus |= NotTheFirstPart;
                if (isTranslated) faultStatus |= Size060(bytes) << 21;

                PushLong(ref cpu, ref sp, faultStatus);
                PushLong(ref cpu, ref sp, address);
                PushStart(ref cpu, ref sp, 0x4000 | VectorBusError, status);
                return;
            }

            // Push data and the three write-backs, +$18 to +$3B: nothing waits.
            for (int i = 0; i < 9; i++) PushLong(ref cpu, ref sp, 0);
            PushLong(ref cpu, ref sp, address);

            // +$0E to +$13: the status of the write-backs.
            PushWord(ref cpu, ref sp, 0);
            PushLong(ref cpu, ref sp, 0);

            int special = (int)Transfer(functionCode);
            if (isTranslated) special |= Size040(bytes) << 5;
            if (isRead) special |= Read040;
            if (reason != 0) special |= TranslationFault;
            if (reason != 0 && before != 0) special |= SecondPage;
            PushWord(ref cpu, ref sp, (ushort)special);

            // +$08: the effective address only counts with one of the continuation bits.
            PushLong(ref cpu, ref sp, 0);
            PushStart(ref cpu, ref sp, 0x7000 | VectorBusError, status);
        }

        /// <summary>
        /// Pushes the frame of a jump to an odd address: format 2, with the address without its lowest bit.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state, in supervisor mode and with the supervisor's stack.
        /// </param>
        /// <param name="address">
        /// The odd address.
        /// </param>
        /// <param name="status">
        /// The status register before the error.
        /// </param>
        internal static void PushAddressError(ref CpuState cpu, uint address, ushort status)
        {
            uint sp = RegisterAccess.ReadA(ref cpu, 7);
            PushLong(ref cpu, ref sp, address & ~1u);
            PushStart(ref cpu, ref sp, 0x2000 | VectorAddressError, status);
        }

        // TT and TM. TT is 2 for the function codes only MOVES can give (table 3-2 of the 68040's manual).
        private static uint Transfer(int functionCode)
        {
            bool isAlternate = (functionCode & 3) == 0 || (functionCode & 3) == 3;
            return (isAlternate ? 0x10u : 0) | (uint)(functionCode & 7);
        }

        // The codes of SIZ1 and SIZ0, section 5.3.6: 0 for four bytes, 1 for one, 2 for two.
        private static int Size040(int bytes) => bytes == 4 ? 0 : bytes;

        private static uint Size060(int bytes) => bytes == 4 ? 2u : (uint)bytes - 1;

        private static void PushStart(ref CpuState cpu, ref uint sp, int formatAndVector, ushort status)
        {
            PushWord(ref cpu, ref sp, (ushort)formatAndVector);
            PushLong(ref cpu, ref sp, cpu.PPC);
            PushWord(ref cpu, ref sp, status);
            RegisterAccess.WriteA(ref cpu, 7, sp);
        }

        private static void PushLong(ref CpuState cpu, ref uint sp, uint value)
        {
            sp -= 4;
            MemoryAccess.WriteLong(ref cpu, sp, value);
        }

        private static void PushWord(ref CpuState cpu, ref uint sp, ushort value)
        {
            sp -= 2;
            MemoryAccess.WriteWord(ref cpu, sp, value);
        }
    }
}
