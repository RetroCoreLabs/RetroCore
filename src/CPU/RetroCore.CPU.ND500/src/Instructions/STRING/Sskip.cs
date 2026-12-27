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
        /// SSKIP - String skip elements
        ///
        /// Format: BY SSKIP &lt;source/r/BY/I1=&gt;, &lt;test/r/BY&gt;
        ///
        /// Assembly:
        ///   BY SSKIP (skip elements)                Hex 0xFDAE
        ///
        /// Operation:
        ///   while not end of string
        ///   and S(I1) = &lt;test&gt; do
        ///     I1 + 1 -&gt; I1
        ///   enddo
        ///   if S(I1) &gt;&gt; &lt;test&gt; then
        ///     0 -&gt; S
        ///   else
        ///     1 -&gt; S
        ///   endif
        ///
        /// Description:
        ///   Elements are skipped in the &lt;source&gt; string until an element
        ///   different from the &lt;test&gt; operand is found or the end of the
        ///   string is reached. The S bit is set to 1 if the end of the string
        ///   is reached, otherwise it is set to 0.
        ///
        /// Trap conditions: Addressing traps, Descriptor range (DR)
        ///
        /// Terminating conditions (ND-05.009.4 14.14):
        ///   - outside source: K=0 Z=1 S=0, I1 unmodified, DR trap condition
        ///   - byte &gt; test:  K=0 Z=0 S=0, I1 := differing element
        ///   - byte &lt; test:  K=0 Z=0 S=1, I1 := differing element
        ///   - source empty:   K=0 Z=1 S=0, I1 := next element
        /// The byte elements are unsigned.
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, Chapter 14.14. It is the only manual
        /// that gives SSKIP's status; the assembler manual ND-60.113.02 lists only the code 176656B.
        /// </summary>
        void Sskip()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: SSKIP expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read source descriptor address
            // The operand's effective address IS the descriptor's address - see
            // GetDescriptorAddress for the citation and the constant-mode exception.
            uint sourceDescAddress = GetDescriptorAddress(fi.Operands[0]);

            // Read test value
            uint testValue = (uint)ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);

            // Load string descriptor
            var sourceDesc = StringDescriptor.LoadFromMemory(cpu, sourceDescAddress);

            // String operations use I1 as index register
            uint sourceIndex = regs.I1;

            // ND-05.009.4 14.1 and 14.14: outside source K=0 Z=1 S=0, I1 unmodified, DR.
            if (StringExamineOutside(sourceIndex >= sourceDesc.ElementCount, true, false,
                    sourceDescAddress, 1, sourceIndex, sourceDesc.ElementCount))
                return;

            // Implement string skip operation
            uint currentIndex = sourceIndex;
            bool foundDifferent = false;
            ulong differing = 0;
            bool outsideSource = false;

            // Loop through string elements skipping matching test value
            while (currentIndex < sourceDesc.ElementCount)
            {
                // Read current element
                ulong elementValue = ReadElementValue(sourceDesc, currentIndex, fi.DataType);

                // ABORT on a page fault during the element read: store nothing, so I1 and the
                // status flags stay as they were and the restart after the page-in skips again
                // from the same I1. ND-05.009.4 section 4, trap timing "During" (page fault): an
                // instruction with one destination operand has not stored a result; SSKIP's one
                // result is I1. With UnwindOnAbortedAccess on (the default) the faulted read does
                // not return here at all; this guard is for the switch turned off, as in Smove.
                // Same fix as nd500x 3842d47 (nd-lang BUGS.md P16).
                if (cpu.InstructionAborted)
                    return;

                // Check if element is different from test value
                if (elementValue != testValue)
                {
                    foundDifferent = true;
                    differing = elementValue;
                    break;
                }

                currentIndex++;
            }

            // Termination conditions, ND-05.009.4 14.14: a differing byte gives Z=0 and S from the
            // unsigned compare (S=0 byte > test, S=1 byte < test); a source that runs out gives
            // Z=1 S=0. The ND-500 manuals are the authority for this CPU (nd-lang BUGS.md P17).
            //
            // HISTORY, NOT FOLLOWED: before P17 this core set Z=1 S=0 for every ending, taken from
            // the ND-5000 MICRO-5800-B30 microcode run below. That run is of the ND-5000 microcode,
            // not the ND-500, and the "corpus" in it was generated from an emulator core, so neither
            // is a source for ND-500 behaviour. The record of that run is kept:
            //
            // MEASURED 2026-08-31 on the real MICRO-5800-B30 through MacroInstructionOracle,
            // three vectors covering all three non-trap terminations:
            //
            //   vector                    expected            microword B30    this core, before
            //   corpus 36356, skip 3      I1=3 Z=1 [corpus]   I1=3 K=0 Z=1     I1=3 K=0 Z=0
            //   all elements match        I1=4 Z=1 [manual]   I1=4 K=0 Z=1     I1=4 K=0 Z=1
            //   first element differs     I1=0 Z=0 [manual]   I1=0 K=0 Z=1     I1=0 K=0 Z=0
            //
            // The corpus is an INDEPENDENT check here: had it been generated from this core it
            // would have said Z=0 for the first vector, and it says Z=1.
            //
            // WHY THE BRANCH IS GONE RATHER THAN INVERTED. With only the corpus vector in hand the
            // obvious patch is "flip the different-element arm". The other two vectors show Z does
            // not encode the outcome at all, so the whole three-way split was wrong and not one
            // third of it. Keeping the branch and flipping one arm would have looked right on the
            // one row anybody had and stayed wrong on the case nobody tested.
            //
            // The B30's answer was checked for discrimination before it was believed: a flag that
            // reads 1 for every input is indistinguishable from an instrument that never ran. I1
            // came back 3, 4 and 0 on both engines, so the scan really executed and stopped in the
            // right place each time. See StringFlagTraceDiagTests.
            //
            // SCOPE: the manual's fourth terminating condition - "outside source", which raises a
            // DR trap - is NOT covered by those three vectors and nothing here is claimed about it.
            outsideSource = currentIndex >= sourceDesc.ElementCount;
            regs.ST.K = false;  // 14.14: K=0 for every ending
            if (foundDifferent)
            {
                regs.ST.Z = false;
                regs.ST.S = !((differing & 0xFF) > (testValue & 0xFF));
            }
            else
            {
                regs.ST.Z = true;
                regs.ST.S = false;
            }

            // Update I1 register to point to current element
            regs.I1 = currentIndex;

            // DEBUG: Logger.Log($"ND-500: SSKIP instruction implemented at PC={regs.PC:X8} (desc: 0x{sourceDescAddress:X8}, test: 0x{testValue:X8}, different: {foundDifferent}, index: {currentIndex})", Logger.LogLevel.Machine);

            // Clear other status bits (as per manual)
            regs.ST.C = false;
            regs.ST.O = false;
        }
    }
}
