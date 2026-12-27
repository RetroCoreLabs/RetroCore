//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Instructions
{
    /// <summary>
    /// Regression: the CALL/ENT* sequence-interlock ("an ENT* must be preceded by CALL/CALLG")
    /// must SURVIVE a trap dispatch + handler + RETT, instead of being trampled by the kernel
    /// handler's own CALL/ENT* pairs.
    ///
    /// The bug: <see cref="CpuND500.PendingCallReturnAddress"/> et al. were a naked global with
    /// NO save/restore across trap dispatch. A CALL sets it and jumps to a callee whose first
    /// instruction is ENTS; if that ENTS page-faults, the trap dispatches into the kernel, whose
    /// OWN CALL/ENT* pairs CLEAR the global, and on RETT the resumed ENTS saw the global == 0 and
    /// raised a FALSE Instruction-Sequence-Error (ISE).
    ///
    /// Microcode oracle (MICRO-5800-B30): the interlock is REAL hardware (microword C,SEQ /
    /// INVSEQ; CALL @000646 + CALLG @000652 set it; ENTD @000660 -> INS_SEQ_ERR @003141 reads
    /// IDU,STS) so the check must NOT be deleted. The sequence state lives in the IDU status,
    /// which is part of the trap-saved context (ENTT1 @014042 carries C,SEQ). So the fix is to
    /// SAVE the pending-call state into the trap context on dispatch and RESTORE it on RETT.
    ///
    /// Fix location: CpuND500.Trap.cs TrapSeqPush()/TrapSeqPop(), a CPU-wide ring keyed on the
    /// trap frame address (THA+256). PUSHED by ENTT (Entt.cs), POPPED at both trap exits - RETT
    /// (Rett.cs, frame-keyed) and the lregbl trap-return (Lregbl.cs, LIFO).
    ///
    /// This superseded an earlier per-PCB slot saved on trap dispatch and restored only by RETT
    /// (2a16cf86e). That version lost state when traps nested in one domain, and under NDIX the
    /// restore never ran at all, because machine/locore.c trapex ends every kernel trap handler
    /// with `lregbl $CNTXMASK,r3` rather than RETT - 132 saves and 0 restores in one measured boot
    /// on the C emulator. The key must NOT be the resume PC: the kernel rewrites it (machine/trap.c
    /// sets ap->cx_p = &amp;fuerror when pagein() fails).
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("Traps")]
    public class TestND500_EntsPendingCallSurvivesTrap : ND500InstructionTestBase
    {
        // Trap vector table base and the addresses of the (fake) handler / RETT.
        private const uint THA = 0x40000;
        private const uint HANDLER = 0x50000;
        private const uint RETT_ADDRESS = 0x60000;

        // ENTS scenario geometry (mirrors TestND500_StackOverflow).
        private const uint OldB = TEST_DATA_ADDRESS;          // 0x2000
        private const uint NewB = TEST_DATA_ADDRESS + 0x100;  // 0x2100
        private const uint StackDemand = 0x40;
        private const uint SavedReturnAddress = 0x5000;       // what CALL stored, must survive
        private const uint SavedArg0 = 0xABCD1234;            // one call-argument EA, must survive

        // PGF is trap number 38 (bit 38). "Page fault during ENTS" is exactly the modelled bug.
        private const int PGF_TRAP_NUMBER = 38;

        private byte[] Assemble(string assembly)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);
            if (!result.Success)
            {
                Assert.Fail($"Failed to assemble '{assembly}': {string.Join("; ", result.Errors)}");
            }
            return result.Bytes;
        }

        /// <summary>
        /// Lay down a valid trap handler (must START with ENTT, opcode 0xBC) and vector PGF at it.
        /// </summary>
        private void InstallPgfHandler()
        {
            regs.THA = THA;
            WriteWord(THA + (uint)(PGF_TRAP_NUMBER * 4), HANDLER);

            // ENABLE PGF LOCALLY. A vector alone is not enough, and this test used to rely
            // on that gap. Trap entry in the control store ANDs the pending trap bits with
            // the LOCAL TRAP ENABLE REG before it will even look at THA (011034-011037,
            // branch at 011064); with the enable clear the machine reports the trap to the
            // ND-100 instead - which is precisely how SINTRAN does demand paging, and why
            // the gate had to be added (see CpuND500.Trap.cs).
            //
            // A kernel that services page faults ITSELF - NDIX does - sets this bit and
            // keeps its local handler. Stating the precondition here is what this test
            // always meant: its subject is ENTS/RETT frame survival across a trap, not the
            // question of who owns PGF. PGF is bit 38, so it lives in OTE2 bit 6.
            regs.OTE2 |= 1u << (PGF_TRAP_NUMBER - 32);

            // ENTT #0x40, #0x100  (local data size, total stack demand)
            WriteInstruction(HANDLER, new byte[]
            {
                0xBC,                              // ENTT
                0xCF, 0x00, 0x00, 0x00, 0x40,      // operand 1: local data size = 0x40
                0xCF, 0x00, 0x00, 0x01, 0x00       // operand 2: total stack demand = 0x100
            });

            // RETT (opcode 0x83) at its own address.
            WriteInstruction(RETT_ADDRESS, new byte[] { 0x83 });
        }

        /// <summary>Set the pre-trap register/memory state ENTS needs to build a frame successfully.</summary>
        private void SetupEntsFrameState()
        {
            WriteWord(OldB + 8, NewB);                        // B.SP -> address of the new frame
            regs.B = OldB;
            regs.TOS = NewB + StackDemand + 0x100;            // headroom -> ENTS succeeds
            regs.L = 0xDEAD;                                  // arbitrary, will be overwritten
        }

        /// <summary>Set the pending-call state exactly as CALL/CALLG would before jumping to ENTS.</summary>
        private void SetPendingCallState()
        {
            cpu.PendingCallReturnAddress = SavedReturnAddress;
            cpu.PendingCallArgCount = 1;
            cpu.PendingCallArgAddresses[0] = SavedArg0;
        }

        // ============================================================
        // THE FIX: pending-call state survives trap -> handler -> RETT
        // ============================================================

        [Test]
        [Description("A page fault during ENTS must not lose the CALL interlock: after trap+handler+RETT the resumed ENTS builds its frame from the RESTORED return address and does NOT raise ISE")]
        public void Ents_PendingCall_SurvivesPageFaultTrapAndRett()
        {
            InstallPgfHandler();
            SetupEntsFrameState();
            SetPendingCallState();

            // --- Dispatch the page fault the CALLee's ENTS would have taken. RaiseTrap(PGF)
            //     saves the pending-call state into the trap context and jumps to the handler. ---
            cpu.RaiseTrap(CpuND500.TrapCondition.PGF, TEST_CODE_ADDRESS, NewB, "ENTS page fault");
            Assert.That(regs.PC, Is.EqualTo(HANDLER), "PGF must dispatch to the THA[38] handler");

            // The SAVE POINT MOVED (fa0864920, "keep the CALL/ENT* sequence interlock across a
            // trap-and-restart"). It used to be trap dispatch itself, saving one slot per PCB and
            // restoring only from RETT. That loses state when traps nest in one domain, and under
            // NDIX the restore never ran at all - machine/locore.c trapex ends every kernel trap
            // handler with `lregbl $CNTXMASK,r3`, not RETT (measured on the C emulator: 132 saves,
            // 0 restores in one boot). The save is now done by ENTT into a CPU-wide ring keyed on
            // the trap frame address (THA+256), and is popped at BOTH exits: RETT and lregbl.
            //
            // So dispatch deliberately leaves the live global ALONE - the handler's own ENTT is
            // what clears it. Asserting the old contract here would lock in the bug that fix removed.
            Assert.That(cpu.PendingCallReturnAddress, Is.EqualTo(SavedReturnAddress),
                "dispatch must NOT touch the interlock - ENTT is the save point, not RaiseTrap");

            // --- Run the handler's ENTT: it pushes the interlock under the frame key AND clears
            //     the live fields, so the handler body starts with a clean interlock. ---
            ExecuteInstruction(HANDLER);

            Assert.That(cpu.PendingCallReturnAddress, Is.EqualTo(0u),
                "ENTT must clear the live interlock once it has saved it under the frame key");

            // --- Simulate the kernel handler running its OWN CALL/ENT* pair, which clears the
            //     global. This is the exact event that produced the FALSE ISE before the fix. ---
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // --- RETT restores the interlock from the trap context and resumes at the trapping PC. ---
            ExecuteInstruction(RETT_ADDRESS);
            Assert.That(cpu.PendingCallReturnAddress, Is.EqualTo(SavedReturnAddress),
                "RETT must RESTORE the pending-call return address from the trap context");
            Assert.That(cpu.PendingCallArgCount, Is.EqualTo(1u), "RETT must restore the pending arg count");
            Assert.That(cpu.PendingCallArgAddresses[0], Is.EqualTo(SavedArg0), "RETT must restore the pending arg EAs");

            // --- The resumed ENTS must now succeed (no false ISE) and use the RESTORED return addr. ---
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"ents ${StackDemand}"));
            Assert.DoesNotThrow(() => ExecuteInstruction(TEST_CODE_ADDRESS),
                "the resumed ENTS must NOT raise a (false) ISE once the interlock is restored");

            Assert.That(regs.B, Is.EqualTo(NewB), "ENTS must have switched B to the new frame");
            Assert.That(ReadWord(NewB + 4), Is.EqualTo(SavedReturnAddress),
                "the frame's RETA must be the RESTORED return address the CALL originally set");
        }

        // ============================================================
        // Positive control: ENTS with no preceding CALL still raises ISE
        // ============================================================

        [Test]
        [Description("Positive control: an ENTS with no preceding CALL (pending state == 0) must still raise ISE - the interlock is NOT deleted")]
        public void Ents_NoPrecedingCall_StillRaisesIse()
        {
            SetupEntsFrameState();
            regs.THA = 0; // no handler installed -> unhandled non-ignorable trap throws
            cpu.PendingCallReturnAddress = 0; // never preceded by CALL/CALLG
            cpu.PendingCallArgCount = 0;

            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"ents ${StackDemand}"));

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(TEST_CODE_ADDRESS),
                "ENTS with no preceding CALL must raise an Instruction-Sequence-Error");
            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.ISE),
                "the raised trap must be ISE (bit 35)");
        }

        // ============================================================
        // Negative control: a bare ENTS mid-stream (no CALL, no trap) still ISEs
        // ============================================================

        [Test]
        [Description("Negative control: a bare ENTS executed mid-stream (no CALL, no trap dispatch at all) still raises ISE")]
        public void Ents_BareMidStream_StillRaisesIse()
        {
            // No frame setup, no pending call, no trap handler: this is a plain stray ENTS.
            regs.THA = 0;
            regs.B = OldB;
            WriteWord(OldB + 8, NewB);
            regs.TOS = NewB + StackDemand + 0x100;

            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"ents ${StackDemand}"));

            var ex = Assert.Throws<CPUException>(() => ExecuteInstruction(TEST_CODE_ADDRESS),
                "a bare mid-stream ENTS must raise an Instruction-Sequence-Error");
            Assert.That(ex.TrapCondition, Is.EqualTo(CpuND500.TrapCondition.ISE),
                "the raised trap must be ISE (bit 35)");
        }
    }
}
