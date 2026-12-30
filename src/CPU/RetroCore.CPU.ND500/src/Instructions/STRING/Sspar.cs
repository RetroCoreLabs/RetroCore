//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// SSPAR - Set parity in string
        ///
        /// Format: BY SSPAR &lt;string/rw/BY/I1=&gt;, &lt;mode/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SSPAR (set parity in string)          Hex 0xFDB4
        ///
        /// Operation (ND-05.009.4 EN section 14.19, verbatim):
        ///   while not end of string do
        ///     parity according to &lt;mode&gt; -&gt; bit 7 of S(I1)
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///
        /// Description:
        ///   The parity bit (bit 7) of every byte in &lt;string&gt; (from I1 to the end)
        ///   is SET according to the &lt;mode&gt; operand, a SCALAR byte value (NOT a
        ///   descriptor):
        ///     0 = clear parity (bit 7 := 0)
        ///     1 = set parity   (bit 7 := 1)
        ///     2 = even parity  (bit 7 makes the total number of 1-bits even)
        ///     3 = odd parity   (bit 7 makes the total number of 1-bits odd)
        ///   Any other &lt;mode&gt; value causes an illegal operand value (IOV) trap.
        ///
        /// Trap conditions: Addressing traps, illegal operand value (mode &gt; 3)
        ///
        /// Terminating conditions:
        ///   - string processed: K=1, I1 := past end of string
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4 EN, section 14.19,
        ///            opcode 176664B (0xFDB4). Mirrors nd500x Sspar.c.
        /// </summary>
        void Sspar()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SSPAR expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // -----------------------------------------------------------------
            // VALIDATED AGAINST THE MANUAL: ND-05.009.4 EN, section 14.19
            // "Set parity in string", opcode 176664B (0xFDB4). This mirrors
            // nd500x src/cpu/instructions/STRING/Sspar.c line-for-line.
            //
            // The PREVIOUS C# version was WRONG on every count: it flipped the
            // LSB (elementValue ^= 1) instead of setting BIT 7; it honoured only
            // even/odd (mode & 1) instead of the four modes 0/1/2/3; it took no
            // IOV trap on mode > 3; and it left K=0 instead of K=1. That wrong
            // behaviour is also what generated the bogus Sspar_BY_ReverseSpan
            // validation test. Do not re-introduce it.
            // -----------------------------------------------------------------

            // operand[0] = string descriptor (read-write); operand[1] = <mode> byte SCALAR.
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint stringDescAddress = GetDescriptorAddress(fi.Operands[0]);
            uint mode = (uint)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth) & 0xFF;

            var stringDesc = StringDescriptor.LoadFromMemory(cpu, stringDescAddress);

            // ND-05.009.4 14.1: a string addressed outside its length gives a descriptor range trap
            // condition; the loop below then finds nothing and the instruction ends with K=1.
            bool outside = regs.I1 >= stringDesc.ElementCount;
            if (StringOutsideStops(outside, stringDescAddress, 1, regs.I1, stringDesc.ElementCount))
                return;

            // Manual: "<mode> in 0..3, any other value -> illegal operand value trap".
            // The control store leaves at 004624B when the string is empty, before 004634B tests
            // the mode, so an empty string never reports an illegal mode.
            if (!outside && mode > 3)
            {
                bool iovEnabled = cpu.IsIgnorableTrapEnabled((ulong)CpuND500.TrapCondition.IOV);
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "SSPAR illegal parity mode");
                // Trap not enabled: nothing is written, I1 stays, and the one terminating
                // condition of 14.19 holds, K=1. The other data status bits are cleared: word
                // 004742B saves the status of the constant 2.
                if (!iovEnabled)
                {
                    regs.ST.K = true;
                    regs.ST.Z = false;
                    regs.ST.S = false;
                    regs.ST.C = false;
                    regs.ST.O = false;
                }
                return;
            }

            // "parity according to <mode> -> bit 7 of S(I1); I1 + 1 -> I1" from I1 to end.
            uint index = regs.I1;
            while (index < stringDesc.ElementCount)
            {
                byte value = (byte)ReadElementValue(stringDesc, index, fi.DataType);

                // ABORT on a page fault during the read (or, below, the write): I1 and K stay as
                // they were and the restart after the page-in sets parity again from the same I1.
                // ND-05.009.4 section 4, trap timing "During" (page fault): SSPAR has two
                // destinations (the string and I1), whose values the manual calls unpredictable;
                // leaving I1 alone is what the restart needs. With UnwindOnAbortedAccess on (the
                // default) the faulted access does not return here; this guard is for the switch
                // turned off, as in Smove. Same fix as nd500x 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;
                byte low7 = (byte)(value & 0x7F);

                // number of 1-bits in the low 7 data bits (parity is computed on bits 0..6)
                uint ones = 0;
                for (byte b = low7; b != 0; b &= (byte)(b - 1)) ones++;

                byte bit7;
                switch (mode)
                {
                    case 0: bit7 = 0x00; break;                                        // clear parity
                    case 1: bit7 = 0x80; break;                                        // set parity
                    case 2: bit7 = (ones & 1u) != 0 ? (byte)0x80 : (byte)0x00; break;  // even parity
                    default: bit7 = (ones & 1u) != 0 ? (byte)0x00 : (byte)0x80; break; // 3 = odd parity
                }

                WriteElementValue(stringDesc, index, (ulong)(low7 | bit7), fi.DataType);
                if (cpu.InstructionAborted)
                    return;
                index++;
            }

            // Manual: I1 is advanced each pass, so it ends past the last element.
            regs.I1 = index;

            // Terminating condition per manual 14.19: K = 1. Other flags cleared for string ops.
            regs.ST.K = true;
            regs.ST.Z = false;
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
