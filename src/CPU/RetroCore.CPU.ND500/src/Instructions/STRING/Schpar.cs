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
        /// SCHPAR - Check parity in string
        ///
        /// Format: BY SCHPAR &lt;string/r/BY/I1=&gt;, &lt;mode/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SCHPAR (check parity in string)        Hex 0xFDB5
        ///
        /// Operation:
        ///   0 -&gt; Z
        ///   while not end of string do
        ///     if parity of S(I1) &lt;&gt; &lt;mode&gt; then
        ///       1 -&gt; Z
        ///     endif
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///
        /// Description:
        ///   The parity of each byte in the string is checked against the &lt;mode&gt;
        ///   operand. The Z bit is set to 1 if any byte has incorrect parity,
        ///   otherwise it remains 0. The parity check continues until the end
        ///   of the string is reached.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions:
        ///   - outside string: K=0 Z=0 I1 unmodified, DR trap condition
        ///   - string checked: K=0 Z := parity check result, I1 := next element
        ///
        /// Reference: ND-500 Reference Manual, Chapter 14.20
        /// </summary>
        void Schpar()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SCHPAR expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read string descriptor address
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint stringDescAddress = GetDescriptorAddress(fi.Operands[0]);

            // Read mode operand (parity mode: 0=even, 1=odd)
            uint mode = (uint)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth) & 0xFF;

            // ND-05.009.4 14.20: <mode> is 0..3; any other value is an "illegal operand value
            // trap condition". This used to fall through to the parity test and act as mode 3
            // (odd parity). The manual says nothing about what is left in K, Z or I1 after the
            // trap, so nothing is changed here before it is raised (nd500x Schpar.c does the same).
            if (mode > 3)
            {
                cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "SCHPAR illegal parity mode");
                return;
            }

            // Load string descriptor
            var stringDesc = LoadStringDescriptor(stringDescAddress, fi.Operands[0]);

            // String operations use I1 as index register
            uint stringIndex = regs.I1;

            // ND-05.009.4 14.1 and 14.20: outside string K=0 Z=0, I1 unmodified, DR trap condition.
            if (StringExamineOutside(stringIndex >= stringDesc.ElementCount, false, false,
                    stringDescAddress, 1, stringIndex, stringDesc.ElementCount))
                return;

            // Implement string parity check operation
            uint currentIndex = stringIndex;
            bool parityError = false;
            bool outsideString = false;

            // The manual's "0 -> Z" at the start is not done here: every ending below sets Z
            // itself, and clearing it before the loop would change the flags of an attempt that
            // page-faults (see the guard in the loop).

            // Loop through string elements checking parity
            while (currentIndex < stringDesc.ElementCount)
            {
                // Read current element
                ulong elementValue = ReadElementValue(stringDesc, currentIndex, fi.DataType);

                // ABORT on a page fault during the read: store nothing, so I1 and the status
                // flags stay as they were for the restart after the page-in. ND-05.009.4
                // section 4, trap timing "During" (page fault): one destination operand (I1) has
                // not stored a result. With UnwindOnAbortedAccess on (the default) the faulted
                // read does not return here; this guard is for the switch turned off, as in
                // Smove. Same fix as nd500x 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;

                // The four modes, from the manual by way of the C reference: 0 wants bit 7
                // clear, 1 wants it set, 2 wants the eight bits to have EVEN parity and 3
                // ODD. The old test compared the parity of the whole value against the low
                // bit of the mode, which is none of the four.
                byte byteValue = (byte)elementValue;
                int bit7 = (byteValue >> 7) & 1;
                bool parityOk;
                if (mode == 0) parityOk = bit7 == 0;
                else if (mode == 1) parityOk = bit7 == 1;
                else
                {
                    int ones = 0;
                    for (int bit = 0; bit < 7; bit++)
                    {
                        if ((byteValue & (1 << bit)) != 0) ones++;
                    }
                    bool isEven = (ones + bit7) % 2 == 0;
                    parityOk = mode == 2 ? isEven : !isEven;
                }

                // ND-05.009.4 14.20: "while not end of string and bit 7 of S(I1) = parity
                // according to <mode> do I1 + 1 -> I1"; terminating condition "parity error
                // found: K=0 Z=1 I1 :- element with wrong parity". The loop stops at the first
                // wrong byte and I1 is left on it. (It used to run on to the end of the string,
                // so I1 came back as the element count.)
                if (!parityOk)
                {
                    parityError = true;
                    break;
                }

                currentIndex++;
            }

            // Check termination conditions
            if (currentIndex >= stringDesc.ElementCount)
            {
                // String checked completely
                outsideString = true;
            }

            // 14.20: K=0 in both endings; Z=1 for a parity error, Z=0 when the whole string is right.
            regs.ST.K = false;
            regs.ST.Z = parityError;

            // Update I1 register to point to next element (or end)
            regs.I1 = currentIndex;

            // DEBUG: Logger.Log($"ND-500: SCHPAR instruction implemented at PC={regs.PC:X8} (desc: 0x{stringDescAddress:X8}, mode: {mode}, parity error: {parityError})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.S = false;
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
