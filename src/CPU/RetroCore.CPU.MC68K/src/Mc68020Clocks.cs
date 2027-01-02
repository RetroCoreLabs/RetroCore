//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// The clocks of the MC68020's instructions, said as what they differ from those of the MC68030.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> Motorola, "MC68020 32-Bit Microprocessor User's Manual" (1984), section 9.2, column
    /// "Cache Case". Each number below names its table.</para>
    /// <para><b>Why from the 68030.</b> The two have the same clocks for most instructions once a bus cycle is
    /// counted as three clocks and not two (Mc68020ClockTests compares them). The 68030's manual also says
    /// which clocks an instruction shares with its neighbours, which the 68020's does not.</para>
    /// <para><b>Not compared</b>: MOVE to memory and the immediate operands of memory, as those tables are
    /// damaged in the scan that was read, and the bit fields. They have the 68030's clocks.</para>
    /// </remarks>
    internal static class Mc68020Clocks
    {
        private static readonly Lazy<Mc68030Clocks.Line[]> s_lines = new Lazy<Mc68030Clocks.Line[]>(BuildLines);

        /// <summary>
        /// Gets the line of every first word, with brief-format effective addresses. The clocks count two for a
        /// bus cycle, as the 68030's do.
        /// </summary>
        internal static Mc68030Clocks.Line[] Lines => s_lines.Value;

        private static Mc68030Clocks.Line[] BuildLines()
        {
            var lines = new Mc68030Clocks.Line[0x10000];
            for (int opcode = 0; opcode < lines.Length; opcode++)
            {
                lines[opcode] = IsModuleCall((ushort)opcode)
                    ? ModuleCall((ushort)opcode, 0)
                    : Adjust(Mc68030Clocks.Lines[opcode], (ushort)opcode, 0);
            }
            return lines;
        }

        /// <summary>
        /// Finds the line of an instruction that needs more than its first word.
        /// </summary>
        /// <param name="opcode">The first word.</param>
        /// <param name="indexWords">The extension words of its addresses, as for the 68030.</param>
        /// <param name="detail">What it left in <see cref="CpuState.InstructionDetail"/>.</param>
        /// <returns>
        /// The line.
        /// </returns>
        internal static Mc68030Clocks.Line Find(ushort opcode, uint indexWords, uint detail)
        {
            if (IsModuleCall(opcode)) return ModuleCall(opcode, indexWords);
            return Adjust(Mc68030Clocks.Find(opcode, indexWords, detail), opcode, detail);
        }

        private static bool IsModuleCall(ushort opcode) => (opcode & 0xFFC0) == 0x06C0;

        // CALLM and RTM of type $00 (9.2.16), which the 68030 does not have: 30 clocks with 8 bus cycles and 19 with 4. A
        // bus cycle has one clock less here.
        private static Mc68030Clocks.Line ModuleCall(ushort opcode, uint indexWords)
        {
            if ((opcode & 0x30) == 0) return new Mc68030Clocks.Line(1, 0, 19 - 4);
            return Mc68030Clocks.AfterImmediateWord(opcode, indexWords, new Mc68030Clocks.Line(0, 0, 30 - 8));
        }

        /// <summary>
        /// Gives the clocks of an interrupt, a trap or a fault (9.2.17 and 9.2.18).
        /// </summary>
        /// <param name="clocks68030">
        /// The clocks the 68030's table has for it, which count two for a bus cycle.
        /// </param>
        /// <returns>
        /// The clocks, so that a TRAP takes 20, an interrupt 26 and a TRAPV 25 with the bus cycles of the 68020.
        /// </returns>
        internal static int OfException(int clocks68030)
        {
            // The program counter lies across two longs in the frame, and the manual has both of its bus
            // cycles in these times, where MemoryAccess counts the second one beside the table.
            switch (clocks68030)
            {
                case Mc68030Clocks.Interrupt: return 26 - 5 - 2;
                case Mc68030Clocks.BusFault: return 43 - 11 - 2;
                default: return clocks68030 - 5;   // all others of the table: 18, 22 and 33 become 13, 17 and 28
            }
        }

        private static Mc68030Clocks.Line Adjust(in Mc68030Clocks.Line line, ushort opcode, uint detail)
        {
            int difference = Difference(opcode, detail);
            if (difference == 0 || line.Clocks == 0) return line;
            int clocks = Math.Max(0, line.Clocks + difference);
            return new Mc68030Clocks.Line(Math.Min(line.Head, clocks), line.Tail, clocks, line.Varies, line.HeadGoesOn);
        }

        private static int Difference(ushort opcode, uint detail)
        {
            int mode = (opcode >> 3) & 7;
            int group = opcode >> 12;

            if (opcode == 0x4E73) return -3;                                 // RTE (9.2.18)
            if ((opcode & 0xFFF0) == 0x4E60) return -2;                      // MOVE USP (9.2.7)
            if ((opcode & 0xFF80) == 0x4C80 && mode != 0) return -(int)(detail & 0xFF); // MOVEM from memory: 4 for a register (9.2.7)
            if ((opcode & 0xFFC0) == 0x4C00) return -1;                      // MUL.L (9.2.8)
            if (group == 0xC && ((opcode & 0x1F8) == 0x140 || (opcode & 0x1F8) == 0x148 || (opcode & 0x1F8) == 0x188)) return -2; // EXG (9.2.7)
            if (group == 0xB && (opcode & 0x138) == 0x108 && (opcode & 0xC0) != 0xC0) return -1; // CMPM (9.2.10)
            if ((opcode & 0xF1B8) == 0x0188) return -1;                      // MOVEP to memory (9.2.7)

            // BCHG, BCLR and BSET take what BTST takes (9.2.13).
            bool isOneBit = (opcode & 0xF100) == 0x0100 || (opcode & 0xFF00) == 0x0800;
            if (isOneBit && mode != 1 && (opcode & 0xC0) != 0) return mode == 0 ? -2 : -3;

            if (group == 0xE) return Shift(opcode);

            int all = 0;
            if (group == 0xC && (opcode & 0xC0) == 0xC0) all--;              // MULU.W and MULS.W (9.2.8)
            // An operand at an absolute address is fetched in 4 clocks, like (An) (9.2.1).
            if (mode == 7 && (opcode & 7) <= 1 && FetchesOperand(opcode, group)) all--;
            return all;
        }

        // Shifts (9.2.12): the 68020 has no shorter time for a fixed count of ASL, ASR, ROL and ROR.
        private static int Shift(ushort opcode)
        {
            if ((opcode & 0xC0) == 0xC0) return (opcode & 0xFFC0) == 0xE1C0 ? -1 : 0;   // ASL in memory
            int kind = (opcode >> 3) & 3;
            bool isCounted = (opcode & 0x20) != 0;
            return !isCounted && (kind == 0 || kind == 3) ? 2 : 0;
        }

        // The instructions whose time is "fetch effective address" and the operation.
        private static bool FetchesOperand(ushort opcode, int group)
        {
            switch (group)
            {
                case 1:
                case 2:
                case 3:
                case 8:
                case 9:
                case 0xB:
                case 0xC:
                case 0xD: return true;
                case 5: return (opcode & 0xC0) != 0xC0;                      // ADDQ and SUBQ
                case 4:
                    int kind = opcode & 0xFF00;                             // NEGX, NEG, NOT and TST
                    return (opcode & 0xC0) != 0xC0 && (kind == 0x4000 || kind == 0x4400 || kind == 0x4600 || kind == 0x4A00);
                default: return false;
            }
        }
    }
}
