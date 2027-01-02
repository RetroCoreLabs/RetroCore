//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// The T-states in which an instruction moves no data. The handlers name them with <see cref="Idle"/>, and the
    /// ones that make an opcode fetch longer are set here for each opcode.
    /// </summary>
    /// <remarks>
    /// They only count when the machine has given the CPU an <see cref="IZ80BusClock"/>. The lengths are from Zilog,
    /// "Z80 CPU User Manual", UM008011-0816, the "M Cycles / T States" line of each instruction. The address on the
    /// bus in them is from Sinclair Wiki, "Contended memory", section "Instruction breakdown",
    /// https://sinclair.wiki.zxnet.co.uk/wiki/Contended_memory; Zilog does not give it.
    /// </remarks>
    public partial class Z80Instructionset
    {
        // True while the CPU tells a clock of every cycle.
        private bool _isClocked;

        /// <summary>
        /// Sets whether the internal T-states are run as cycles of their own.
        /// </summary>
        internal bool IsClocked
        {
            set => _isClocked = value;
        }

        // Address of the last byte of the instruction that is running. PC is already past it.
        private ushort LastByteAddress => (ushort)(_regs.State.PC - 1);

        private static void SetIdle(Z80Instruction?[] table, byte tStates, params byte[] opcodes)
        {
            for (int i = 0; i < opcodes.Length; i++)
            {
                table[opcodes[i]]!.IdleAfterFetch = tStates;
            }
        }

        /// <summary>
        /// Runs T-states in which the instruction moves no data.
        /// </summary>
        /// <param name="address">
        /// The address that stands on the bus meanwhile.
        /// </param>
        /// <param name="tStates">
        /// How many.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Idle(ushort address, int tStates)
        {
            if (_isClocked) _cpu.InternalTStates(address, tStates);
        }

        /// <summary>
        /// Sets <see cref="Z80Instruction.IdleAfterFetch"/> for the opcodes whose fetch is followed by T-states with
        /// I and R on the bus.
        /// </summary>
        private void SetIdleAfterFetch()
        {
            // INC ss and DEC ss: one cycle of 6 T-states (Zilog p. 198, 201). Wiki: pc:4, ir:1 x 2.
            SetIdle(RootTable, 2, 0x03, 0x13, 0x23, 0x33, 0x0B, 0x1B, 0x2B, 0x3B);
            // LD SP,HL: 6 T-states (p. 112).
            SetIdle(RootTable, 2, 0xF9);
            // ADD HL,ss: 11 (4, 4, 3) (p. 188). Wiki: pc:4, ir:1 x 7.
            SetIdle(RootTable, 7, 0x09, 0x19, 0x29, 0x39);
            // PUSH qq: 11 (5, 3, 3) (p. 115). Wiki: pc:4, ir:1, sp-1:3, sp-2:3.
            SetIdle(RootTable, 1, 0xC5, 0xD5, 0xE5, 0xF5);
            // RST p: 11 (5, 3, 3) (p. 292).
            SetIdle(RootTable, 1, 0xC7, 0xCF, 0xD7, 0xDF, 0xE7, 0xEF, 0xF7, 0xFF);
            // RET cc: 5 when it does not return, 11 (5, 3, 3) when it does (p. 287).
            SetIdle(RootTable, 1, 0xC0, 0xC8, 0xD0, 0xD8, 0xE0, 0xE8, 0xF0, 0xF8);
            // DJNZ e: 13 (5, 3, 5) or 8 (5, 3) (p. 278): the long fetch comes before the displacement is read.
            SetIdle(RootTable, 1, 0x10);

            // The same with IX and IY: INC and DEC 10 (4, 6) (p. 199 to 203), LD SP 10 (4, 6) (p. 113, 114),
            // ADD 15 (4, 4, 4, 3) (p. 194, 196), PUSH 15 (4, 5, 3, 3) (p. 117, 118).
            SetIdle(DdTable, 2, 0x23, 0x2B, 0xF9);
            SetIdle(FdTable, 2, 0x23, 0x2B, 0xF9);
            SetIdle(DdTable, 7, 0x09, 0x19, 0x29, 0x39);
            SetIdle(FdTable, 7, 0x09, 0x19, 0x29, 0x39);
            SetIdle(DdTable, 1, 0xE5);
            SetIdle(FdTable, 1, 0xE5);

            // ADC HL,ss and SBC HL,ss: 15 (4, 4, 4, 3) (p. 190, 192). Wiki: pc:4, pc+1:4, ir:1 x 7.
            SetIdle(EdTable, 7, 0x42, 0x52, 0x62, 0x72, 0x4A, 0x5A, 0x6A, 0x7A);
            // LD A,I, LD A,R, LD I,A and LD R,A: 9 (4, 5) (p. 94 to 97).
            SetIdle(EdTable, 1, 0x47, 0x4F, 0x57, 0x5F);
            // INI, IND, INIR, INDR, OUTI, OUTD, OTIR and OTDR: 16 (4, 5, 3, 4) (p. 298 to 313).
            SetIdle(EdTable, 1, 0xA2, 0xAA, 0xB2, 0xBA, 0xA3, 0xAB, 0xB3, 0xBB);
        }
    }
}
