//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// RETT must resume at B.arg2 (the saved P), NOT at B.arg1 (the trapping P).
    ///
    /// THE AUTHORITY IS THE MANUAL, and it is in-repo:
    /// NDInsight\Reference-Manuals\ND-05.009.4 EN ND-500 Reference Manual.md
    ///   - "'Trapping P', saved as arg1, is the address of the first byte of the instruction
    ///     causing the trap." (line 8006)
    ///   - "The P register saved in B.ARG2 holds the address of the instruction to be executed
    ///     when the trap condition has been taken care of." (line 1960)
    ///   - "The register block is loaded from B.arg2..B.arg40." (line 8131)
    ///   - The register table (line 951) numbers them arg1 Trapping P, arg2 P, arg3 L, arg4 B,
    ///     arg5 R, arg6-9 I1-I4, ... arg20 PS - which is exactly our frame at B+20+(N-1)*4.
    ///
    /// WHY THIS FIXTURE DOES NOT CALL ENTT. Any test that runs ENTT and then RETT is blind to an
    /// offset error by construction: both ends move together, the errors cancel exactly, and it
    /// passes whether the offset is right or wrong. This builds the frame by hand, so it measures
    /// the READ on its own.
    ///
    /// WHAT IT PROTECTS. Collapsing arg2 onto arg1 - resuming at the trapping P for an After-class
    /// trap - HUNG LED in an infinite trap loop: the handler returns to the instruction that
    /// trapped, which traps again. TestND500_ChainTrapTiming cites ND-05.009.4 page 79 and Table 10
    /// for the same rule from the ENTT side.
    ///
    /// HISTORY, kept because the WRONG version of this test nearly caused the regression it now
    /// guards. It was first written asserting the PC lived at B+20, from a carve putting the
    /// microcode's saved-block base at AM#23 - BM#2 with BM#2 = 4. BM#2 was never carved - no
    /// microword writes it - and the 4 came from our own engine's one-hot table, which is our
    /// implementation predicting our own observation rather than independent evidence. At BM#2 = 0
    /// the base is B+24, the microcode's first block word IS B.arg2, and manual, microcode and this
    /// code all agree. The manual settles it without needing BM#2 at all: arg1 is a single word
    /// BEFORE the block, and the block starts at arg2.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_RettResumesAtArg2 : ND500InstructionTestBase
    {
        /// <summary>Frame base. RETT takes it from B, so this is just somewhere quiet.</summary>
        private const uint FRAME = 0x00030000;

        /// <summary>B.arg1 - the trapping P. RETT must NOT resume here.</summary>
        private const uint ARG1_TRAPPING_P = 0x08001000;

        /// <summary>B.arg2 - the saved P. RETT MUST resume here.</summary>
        private const uint ARG2_RESUME_P = 0x08002000;

        /// <summary>B.arg3 - L. Distinct, so a one-slot-late read names itself.</summary>
        private const uint ARG3_L = 0x08003000;

        [Test]
        public void Rett_ResumesAtArg2_NotArg1()
        {
            // Laid out per the manual's register table, by hand - ENTT is never called.
            WriteWord(FRAME + 20, ARG1_TRAPPING_P);   // arg1
            WriteWord(FRAME + 24, ARG2_RESUME_P);     // arg2
            WriteWord(FRAME + 28, ARG3_L);            // arg3

            regs.B = FRAME;

            var pcb = cpu.GetPCB((byte)regs.CAD);
            pcb.InsideTrapHandler = true;
            pcb.PendingTrapNumber = 0;

            WriteInstruction(TEST_CODE_ADDRESS, new byte[] { 0x83 });   // RETT
            ExecuteInstruction(TEST_CODE_ADDRESS);

            string diagnosis =
                regs.PC == ARG1_TRAPPING_P
                    ? " - that is ARG1, the trapping P. Resuming there re-executes the faulting instruction, which traps again: the loop that hung LED."
                    : regs.PC == ARG3_L
                        ? " - that is ARG3, the saved L: the block is being read one slot late."
                        : ".";

            Assert.That(regs.PC, Is.EqualTo(ARG2_RESUME_P),
                $"RETT must resume at B.arg2 (0x{ARG2_RESUME_P:X8}) per ND-05.009.4. Got 0x{regs.PC:X8}{diagnosis}");
        }
    }
}
