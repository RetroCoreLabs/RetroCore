//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;   // StopMode
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// P1 - the trapping-P register.
    /// <para>
    /// The ND-500/5000 keeps TWO program registers. P is the restart address and runs AHEAD of a
    /// fault, because the fetch advances it (and decodes the operands) before the instruction
    /// executes. P1 holds the instruction that actually failed.
    /// </para>
    /// <para>
    /// ND-05.017.01 "ND-5000 HARDWARE MAINTENANCE" chapter 6 STEP 2 is the operator procedure for
    /// finding a failing instruction after a fatal trap:
    /// <code>
    /// N500: ATTACH-PROCESS 0
    /// N500: LOOK-AT-REGISTER P
    /// P  : XXXXXXXXXX
    /// P1 : XXXXXXXXXX:&lt;Failing instruction&gt;
    /// </code>
    /// ND annotate P1 as the failing instruction; P is not. The same pair appears in the context
    /// block as "Trapping P register" and "Restart P register" (Appendix A.1, registers 0 and 1).
    /// </para>
    /// <para>
    /// Regression value: the SINTRAN swapper trap of 2026-08-03 reported
    /// "At program address: 1 10533B" (= P), while the faulting instruction was the RPHS at
    /// 0o1000010525 - three instructions earlier. Recovering that by hand took days. These tests
    /// exist so P1 cannot silently start tracking P.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Trap")]
    public class TestND500_P1TrappingRegister : ND500InstructionTestBase
    {
        /// <summary>
        /// P1 must name the instruction that trapped, not the one after it.
        /// </summary>
        [Test]
        public void RaiseTrap_LatchesP1_ToTheInstructionThatFaulted()
        {
            // An illegal opcode is the cheapest way to reach RaiseTrap without needing an MMU
            // configuration: 0xFF is not a valid ND-500 primary opcode.
            const uint instructionAddress = TEST_CODE_ADDRESS;
            WriteInstruction(instructionAddress, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });

            regs.PC = instructionAddress;
            regs.P1 = 0xDEADBEEF;   // poison, so a missing write is visible rather than a lucky zero

            // A fatal trap signals by throwing CPUException out of RaiseTrap. P1 is latched at the
            // TOP of RaiseTrap, before that throw, which is exactly the property under test - the
            // register must be usable from a post-mortem, not only from a clean return.
            Assert.Catch<CPUException>(() => cpu.ExecuteOneClockCycle(false),
                "An illegal opcode should raise a fatal trap.");

            Assert.That(regs.P1, Is.EqualTo(instructionAddress),
                $"P1 must hold the address of the FAILING instruction (0x{instructionAddress:X8}), "
                + $"but was 0x{regs.P1:X8}. If this equals the poison value the trap path never "
                + "latched P1; if it is ahead of the instruction it is tracking P instead.");
        }

        /// <summary>
        /// P1 must be latched on every trap, not only the first, or a handler reading it sees a
        /// stale address from an earlier fault.
        /// </summary>
        [Test]
        public void RaiseTrap_RelatchesP1_OnASecondTrap()
        {
            const uint firstAddress = TEST_CODE_ADDRESS;
            const uint secondAddress = TEST_CODE_ADDRESS + 0x100;

            WriteInstruction(firstAddress, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            WriteInstruction(secondAddress, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });

            regs.PC = firstAddress;
            Assert.Catch<CPUException>(() => cpu.ExecuteOneClockCycle(false));
            uint p1AfterFirst = regs.P1;

            // Clear the crash/stop state so the CPU will step again, then fault somewhere else.
            regs.stopMode = StopMode.NONE;
            regs.PC = secondAddress;
            Assert.Catch<CPUException>(() => cpu.ExecuteOneClockCycle(false));

            Assert.That(p1AfterFirst, Is.EqualTo(firstAddress),
                "P1 after the first trap must name the first instruction.");
            Assert.That(regs.P1, Is.EqualTo(secondAddress),
                $"P1 must be re-latched on the second trap (expected 0x{secondAddress:X8}, got "
                + $"0x{regs.P1:X8}). A stale P1 is worse than none - it names an innocent "
                + "instruction with full confidence.");
        }

        /// <summary>
        /// P1 is a separate register, not an alias of P. P aliases PC; P1 must not.
        /// </summary>
        [Test]
        public void P1_IsIndependentOfP()
        {
            regs.PC = 0x00001000;
            regs.P1 = 0x00002000;

            Assert.That(regs.P, Is.EqualTo(0x00001000u), "P must alias PC.");
            Assert.That(regs.P1, Is.EqualTo(0x00002000u), "P1 must NOT alias PC.");

            regs.PC = 0x00003000;
            Assert.That(regs.P1, Is.EqualTo(0x00002000u),
                "Writing PC must not disturb P1 - they are the restart and trapping registers "
                + "respectively and the whole point is that they differ.");
        }

        /// <summary>
        /// A context load must clear P1, because the trapping-P pair belongs to a process and not
        /// to the CPU.
        /// </summary>
        /// <remarks>
        /// <para><b>What this guards</b></para>
        /// <c>CpuND500.Trap.cs</c> latches P1 from <c>_currentInstructionAddress</c> on EVERY trap,
        /// and that field is written in exactly one place - the top of an instruction. A trap
        /// raised by the SERVICER (a MON answer write-back that faults, say) has no instruction
        /// behind it, so without this clear P1 keeps whatever the previous process was executing.
        /// Two behavioural consumers then believe it: <c>RESTART-P</c> assigns it to the resume
        /// PC, and the monitor-stop context save writes it into the SAVED context block as the
        /// process's P. A stale value corrupts both at once - which is how cpu-stat came to be
        /// restarted at 0x0800823F, an address inside the swapper's code.
        /// </remarks>
        [Test]
        public void ContextLoad_ClearsP1_SoTheNewProcessCannotInheritTheOldOnesFailingInstruction()
        {
            const uint ctx = 0x00F00000;   // clear of anything the fixture maps
            for (uint off = 0; off <= 0x60; off += 4)
                cpu.WritePhysicalWord32ForInspection(ctx + off, 0);
            cpu.WritePhysicalWord32ForInspection(ctx + 0x00, 0x00004000);   // P - must be non-zero

            // Poison, so a missing clear is visible rather than passing on a lucky zero.
            regs.P1 = 0xDEADBEEF;

            bool started = cpu.StartProcessFromContextBlock(ctx);

            Assert.That(started, Is.True,
                "StartProcessFromContextBlock must accept a block with a non-zero P.");
            Assert.That(regs.P1, Is.EqualTo(0u),
                "A context load must clear P1. Until the loaded process executes its own first "
                + "instruction there IS no trapping instruction, and 0 is the honest answer - it "
                + "is also what makes the P1 != 0 guards in RESTART-P and the context save fall "
                + "back to regs.PC instead of aiming this process at another one's address.");
        }

        /// <summary>
        /// After a context load, a trap raised with no instruction executing must latch P1 = 0
        /// rather than the previous process's instruction address.
        /// </summary>
        /// <remarks>
        /// The companion to the test above, and the half that actually catches the defect: clearing
        /// <c>regs.P1</c> alone is not enough, because the very next servicer-raised trap would
        /// re-latch the stale <c>_currentInstructionAddress</c> straight back into it. This drives
        /// the real sequence - a process executes and traps, a different context is loaded, then a
        /// trap arrives from outside any instruction.
        /// </remarks>
        [Test]
        public void ServicerTrapAfterAContextLoad_LatchesZero_NotThePreviousProcessesInstruction()
        {
            // 1. A process executes an instruction and traps, so _currentInstructionAddress and P1
            //    both hold a real address. 0xFF is not a valid ND-500 primary opcode, which reaches
            //    RaiseTrap without needing an MMU configuration.
            const uint firstProcessInstruction = TEST_CODE_ADDRESS;
            WriteInstruction(firstProcessInstruction, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
            regs.PC = firstProcessInstruction;

            // A fatal trap signals by throwing out of RaiseTrap; the latch happens at the TOP of
            // RaiseTrap, before the throw, which is the state this test needs. Same call shape as
            // RaiseTrap_LatchesP1_ToTheInstructionThatFaulted above.
            Assert.Catch<CPUException>(() => cpu.ExecuteOneClockCycle(false),
                "An illegal opcode should raise a fatal trap.");

            Assert.That(regs.P1, Is.EqualTo(firstProcessInstruction),
                "Precondition: the first process's trap must have latched its own instruction "
                + "address into P1, or this test is not measuring what it claims to.");

            // 2. A DIFFERENT process is loaded.
            const uint ctx = 0x00F00000;
            for (uint off = 0; off <= 0x60; off += 4)
                cpu.WritePhysicalWord32ForInspection(ctx + off, 0);
            cpu.WritePhysicalWord32ForInspection(ctx + 0x00, 0x00004000);
            Assert.That(cpu.StartProcessFromContextBlock(ctx), Is.True);

            // 3. A trap arrives with NO instruction executing - the servicer's shape. Stack
            //    overflow is ignorable while the trap enables are clear, so this records the
            //    condition without throwing.
            cpu.TrapStackOverflow(regs.PC, "servicer-shaped trap: no instruction behind it");

            Assert.That(regs.P1, Is.EqualTo(0u),
                "A trap raised outside any instruction must latch 0, not the address the PREVIOUS "
                + "process was executing. Otherwise RESTART-P aims this process at that address "
                + "and the context save stores it as this process's P - the pair of failures that "
                + "parked cpu-stat inside the swapper's code.");
        }
    }
}
