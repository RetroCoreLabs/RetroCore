//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    // Written new for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md,
    // section 7.11a, row B1).
    //
    // The old debugger had a "step over" that was meant to run a whole subroutine as one step,
    // but its question "is the next instruction a call" always answered no, so it stepped one
    // instruction. The debugger of this repository asks the CPU that question
    // (CpuBase.TryGetStepOverTarget), and here the ND-100 answers it.
    public partial class CpuND100
    {
        // JPL: bits 15-11 of the instruction word are 10111 (octal 134000, the code in this
        // CPU's own instruction table, Instructions.cs, and on the JPL instruction itself).
        private const int JplOpcodeMask = 0xF800;
        private const int JplOpcode = 0xB800;

        // Bits 10-8 are ,X I ,B. The combination ,X ,B without I (101) does not save the link:
        // see the microcode reading in the JPL instruction itself (Instructions.SequencingInstructions.cs).
        private const int AddressModeMask = 0x0700;
        private const int AddressModeXB = 0x0500;

        /// <summary>
        /// Step over treats a JPL that saves the link as one step: the subroutine runs until the
        /// word after the JPL is reached.
        /// </summary>
        /// <remarks>
        /// <para>The instruction word is read at P through the instruction page table of the
        /// current interrupt level, without side effects (no used mark in the page table, no
        /// page fault).</para>
        /// <para>A subroutine that takes its arguments from the words after the JPL and returns
        /// past them never comes back to the word after the JPL. The debugger then runs on until
        /// something else stops it; the address given here is the one the L register gets, and the
        /// CPU cannot know more before the subroutine has run.</para>
        /// <para>The stop is on the address only. An interrupt level that runs the same address
        /// before the subroutine has returned stops there too.</para>
        /// </remarks>
        /// <param name="address">
        /// The address after the JPL; 0 when the next instruction is not a call.
        /// </param>
        /// <returns>
        /// True when the next instruction is a JPL that saves the link.
        /// </returns>
        public override bool TryGetStepOverTarget(out uint address)
        {
            address = 0;
            uint pc = regs.currentRegisters.P;
            ushort? word = Dbg_ReadVirtualWord(pc, useAPT: false, pil: -1);
            if (word == null) return false;

            int opcode = word.Value;
            if ((opcode & JplOpcodeMask) != JplOpcode) return false;
            if ((opcode & AddressModeMask) == AddressModeXB) return false;

            address = (pc + 1) & 0xFFFF;
            return true;
        }
    }
}
