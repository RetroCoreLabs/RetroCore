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
    /// Guards the ND-500 STO (Stack Overflow) status-bit invariant across the six
    /// heap/enter instructions: GETB, ENTS, ENTSN, ENTB, ENTM and INIT.
    ///
    /// Reference: ND-05.009.4 EN ND-500 Reference Manual, traps chapter, line 2192:
    ///   "The STO status bit is set/reset for each ENTS, ENTSN, ENTB, INIT, ENTM
    ///    and GETB instruction."
    ///
    /// The bug this catches: all six C# handlers used to only SET regs.ST.STO on
    /// overflow but never RESET it on the success path, so once an overflow had
    /// occurred the bit stayed stale forever, even after later successful calls.
    /// This masked a GETB heap-corruption bug that broke NC compilation. All six
    /// handlers were fixed to add "regs.ST.STO = false;" on their success path:
    ///   BITFIELD/Getb.cs, CALL/Ents.cs, CALL/Entsn.cs, CALL/Entb.cs, CALL/Entm.cs,
    ///   CONTROL/Init.cs
    ///
    /// Mirrors the C reference test test/test_stack_overflow.c (GETB-only there;
    /// C# ENTB is fully implemented -- unlike the C stub -- so it is included here).
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Instructions")]
    [Category("StackOverflow")]
    public class TestND500_StackOverflow : ND500InstructionTestBase
    {
        // ---- Heap variable layout (relative to the TOS register), per
        // Instructionset.BuddySystem.cs / Getb.cs / Entb.cs doc comments:
        //   TOS+0             MAXL   (max log size allowed)
        //   TOS+4             STAH   (start of heap -- heap instructions must NOT touch this)
        //   TOS+8             ENDH   (end of heap   -- heap instructions must NOT touch this)
        //   TOS+12 + 4*k      FLOG[k] freelist head for 2^k-word blocks (0 = empty)
        private const uint HeapMaxLOffset = 0;
        private const uint HeapStahOffset = 4;
        private const uint HeapEndhOffset = 8;
        private const uint HeapFlogBaseOffset = 12;

        /// <summary>Byte offset of freelist head FLOG[k] from the heap-variables base (TOS).</summary>
        private static uint FlogOffset(uint k) => HeapFlogBaseOffset + 4u * k;

        /// <summary>
        /// Assemble a single ND-500 statement and fail the test with a clear
        /// message if the assembler rejects it.
        /// </summary>
        private byte[] Assemble(string assembly)
        {
            var result = ND500Assembler.AssembleSingleStatement(assembly);
            if (!result.Success)
            {
                Assert.Fail($"Failed to assemble '{assembly}': {string.Join("; ", result.Errors)}");
            }
            return result.Bytes;
        }

        // ============================================================
        // Core invariant: successful execution must CLEAR a pre-set STO.
        // One test per instruction named in manual line 2192.
        // ============================================================

        [Test]
        [Description("GETB success path (Getb.cs) must clear a pre-set STO -- guards the stale-bit regression")]
        public void Test_GETB_Success_ClearsPreSetSTO()
        {
            const uint heapVars = TEST_DATA_ADDRESS;
            const uint blockAddress = 0x9000;

            regs.TOS = heapVars;
            WriteWord(heapVars + HeapMaxLOffset, 4);          // MAXL = 4
            WriteWord(heapVars + FlogOffset(2), blockAddress); // FLOG[2] -> one 2^2 block
            WriteWord(blockAddress, 0);                        // block.next = end of list

            regs.ST.STO = true; // stale bit from an earlier (unrelated) overflow

            WriteInstruction(TEST_CODE_ADDRESS, Assemble("w1 getb $2"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.False, "GETB success must reset STO (manual line 2192)");
            Assert.That(regs.I1, Is.EqualTo(blockAddress), "GETB must return the freelist element in W1");
            Assert.That(ReadWord(heapVars + FlogOffset(2)), Is.EqualTo(0u), "FLOG[2] must be unlinked (now empty)");
        }

        [Test]
        [Description("ENTS success path (Ents.cs) must clear a pre-set STO -- guards the stale-bit regression")]
        public void Test_ENTS_Success_ClearsPreSetSTO()
        {
            const uint oldB = TEST_DATA_ADDRESS;
            const uint newB = TEST_DATA_ADDRESS + 0x100;
            const uint stackDemand = 0x40;

            WriteWord(oldB + 8, newB);   // B.SP holds the address of the new frame
            regs.B = oldB;
            regs.TOS = newB + stackDemand + 0x100; // plenty of headroom -> success

            cpu.PendingCallReturnAddress = 0x5000; // ENTS must be preceded by CALL/CALLG
            cpu.PendingCallArgCount = 0;

            regs.ST.STO = true; // stale bit from an earlier (unrelated) overflow

            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"ents ${stackDemand}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.False, "ENTS success must reset STO (manual line 2192)");
            Assert.That(regs.B, Is.EqualTo(newB), "ENTS must have switched B to the new frame");
        }

        [Test]
        [Description("ENTSN success path (Entsn.cs) must clear a pre-set STO -- guards the stale-bit regression")]
        public void Test_ENTSN_Success_ClearsPreSetSTO()
        {
            const uint oldB = TEST_DATA_ADDRESS;
            const uint newB = TEST_DATA_ADDRESS + 0x100;
            const uint stackDemand = 0x40;
            const uint maxArgs = 2;

            WriteWord(oldB + 8, newB);
            regs.B = oldB;
            regs.TOS = newB + stackDemand + 0x100;

            cpu.PendingCallReturnAddress = 0x5000; // ENTSN must be preceded by CALL/CALLG
            cpu.PendingCallArgCount = 0;

            regs.ST.STO = true;

            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"entsn ${stackDemand}, ${maxArgs}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.False, "ENTSN success must reset STO (manual line 2192)");
            Assert.That(regs.B, Is.EqualTo(newB), "ENTSN must have switched B to the new frame");
        }

        [Test]
        [Description("ENTB success path (Entb.cs) must clear a pre-set STO -- guards the stale-bit regression")]
        public void Test_ENTB_Success_ClearsPreSetSTO()
        {
            const uint heapVars = TEST_DATA_ADDRESS;
            const uint blockAddress = 0x9000;
            const uint oldB = 0x5000;

            regs.TOS = heapVars;
            WriteWord(heapVars + HeapMaxLOffset, 4);          // MAXL = 4
            WriteWord(heapVars + FlogOffset(2), blockAddress); // FLOG[2] -> one 2^2 block
            WriteWord(blockAddress, 0);                        // block.next = end of list

            WriteWord(oldB + 8, 0x6000); // oldB.SP (inherited by the new frame, value irrelevant here)
            regs.B = oldB;

            cpu.PendingCallReturnAddress = 0x5100; // ENTB must be preceded by CALL/CALLG
            cpu.PendingCallArgCount = 0;

            regs.ST.STO = true;

            WriteInstruction(TEST_CODE_ADDRESS, Assemble("entb $2"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.False, "ENTB success must reset STO (manual line 2192)");
            Assert.That(regs.B, Is.EqualTo(blockAddress), "ENTB must switch B to the allocated heap block");
        }

        [Test]
        [Description("ENTM success path (Entm.cs) must clear a pre-set STO -- guards the stale-bit regression")]
        public void Test_ENTM_Success_ClearsPreSetSTO()
        {
            const uint oldB = TEST_DATA_ADDRESS;
            const uint oldSP = 0x9000;              // arbitrary safe scratch address for the saved old TOS
            const uint bottomOfStack = 0x4000;
            const uint stackDemandMain = 0x100;
            const uint totalStackDemand = 0x8000;   // stackDemandMain < totalStackDemand -> success

            WriteWord(oldB + 8, oldSP); // oldB.SP
            regs.B = oldB;
            regs.TOS = 0x1000; // old stack's TOS, saved to oldSP by ENTM before switching

            cpu.PendingCallReturnAddress = 0x5000; // ENTM must be preceded by CALL
            cpu.PendingCallArgCount = 0;

            regs.ST.STO = true;

            WriteInstruction(TEST_CODE_ADDRESS,
                Assemble($"entm ${bottomOfStack}, ${stackDemandMain}, ${totalStackDemand}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.False, "ENTM success must reset STO (manual line 2192)");
            Assert.That(regs.B, Is.EqualTo(bottomOfStack), "ENTM must set B to the new module's stack bottom");
            Assert.That(regs.TOS, Is.EqualTo(bottomOfStack + totalStackDemand), "ENTM must set the new TOS");
        }

        [Test]
        [Description("INIT success path (Init.cs) must clear a pre-set STO -- guards the stale-bit regression")]
        public void Test_INIT_Success_ClearsPreSetSTO()
        {
            const uint bottomOfStack = 0x4000;
            const uint stackDemandMain = 0x100;
            const uint totalStackDemand = 0x8000; // stackDemandMain < totalStackDemand -> success

            // INIT is normally executed at program startup, not via CALL, and does not
            // require call context (unlike ENTS/ENTSN/ENTB/ENTM) -- see Init.cs, which has
            // no PendingCallReturnAddress/ISE check.
            regs.ST.STO = true;

            WriteInstruction(TEST_CODE_ADDRESS,
                Assemble($"init ${bottomOfStack}, ${stackDemandMain}, ${totalStackDemand}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.False, "INIT success must reset STO (manual line 2192)");
            Assert.That(regs.B, Is.EqualTo(bottomOfStack), "INIT must set B to the stack bottom");
            Assert.That(regs.TOS, Is.EqualTo(bottomOfStack + totalStackDemand), "INIT must set TOS");
        }

        [Test]
        [Description("INIT overflow with STO not enabled sets STO and still builds the stack (CONT-STORE-10611 002362B-002365B, 012607B-012614B)")]
        public void Test_INIT_Overflow_StoDisabled_SetsStoAndBuildsStack()
        {
            const uint bottomOfStack = 0x4000;
            const uint stackDemandMain = 0x8000;
            const uint totalStackDemand = 0x100; // main >= total -> overflow

            // No OTE/MTE bit: STO is not enabled. 002365B then POPRETs back into the INIT body
            // instead of jumping to the trap entry 000627B, so B, TOS and the frame are written.
            regs.OTE1 = 0;
            regs.OTE2 = 0;
            regs.MTE1 = 0;
            regs.MTE2 = 0;
            regs.ST.STO = false;
            WriteWord(bottomOfStack, 0xEEEEEEEE);
            WriteWord(bottomOfStack + 4, 0xEEEEEEEE);

            WriteInstruction(TEST_CODE_ADDRESS,
                Assemble($"init ${bottomOfStack}, ${stackDemandMain}, ${totalStackDemand}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.True, "002365B sets S1 bit 27 (STO) on the overflow");
            Assert.That(regs.B, Is.EqualTo(bottomOfStack), "012613B: B := bottom of stack");
            Assert.That(regs.TOS, Is.EqualTo(bottomOfStack + totalStackDemand), "012612B: TOS := bottom + total");
            Assert.That(ReadWord(bottomOfStack + 8), Is.EqualTo(bottomOfStack + stackDemandMain), "012611B: B.SP := bottom + main");
            Assert.That(ReadWord(bottomOfStack), Is.EqualTo(0u), "012610B: B.PREVB := 0");
            Assert.That(ReadWord(bottomOfStack + 4), Is.EqualTo(0u), "012614B: B.RETA := 0");
        }

        // ============================================================
        // GETB-specific checks, mirroring test_stack_overflow.c
        // ============================================================

        [Test]
        [Description("GETB heap exhaustion must set STO and leave the target register and freelists untouched (test_stack_overflow.c Test 2)")]
        public void Test_GETB_Exhaustion_SetsSTO_LeavesStateUntouched()
        {
            const uint heapVars = TEST_DATA_ADDRESS;
            const uint poison = 0xEEEEEEEE;
            const uint stah = 0x9000;
            const uint endh = 0xA000;

            regs.TOS = heapVars;
            WriteWord(heapVars + HeapMaxLOffset, 4);
            WriteWord(heapVars + HeapStahOffset, stah); // must NOT be consulted by GETB (section 3.3)
            WriteWord(heapVars + HeapEndhOffset, endh);
            for (uint k = 0; k <= 4; k++)
            {
                WriteWord(heapVars + FlogOffset(k), 0); // all freelists empty
            }

            regs.I2 = poison; // poison the target register (W2) to detect a phantom allocation

            WriteInstruction(TEST_CODE_ADDRESS, Assemble("w2 getb $2"));
            ExecuteInstruction(); // STO is ignorable -- execution completes without throwing

            Assert.That(regs.ST.STO, Is.True, "GETB exhaustion must set STO");
            Assert.That(regs.I2, Is.EqualTo(poison), "W2 must be left unchanged on exhaustion (no phantom block)");
            Assert.That(ReadWord(heapVars + FlogOffset(2)), Is.EqualTo(0u),
                "freelist must not be re-seeded from STAH/ENDH on exhaustion (section 3.3)");
            Assert.That(ReadWord(heapVars + HeapStahOffset), Is.EqualTo(stah), "STAH must not be touched by GETB");
            Assert.That(ReadWord(heapVars + HeapEndhOffset), Is.EqualTo(endh), "ENDH must not be touched by GETB");
        }

        [Test]
        [Description("GETB with log_size > MAXL must set STO (test_stack_overflow.c Test 3)")]
        public void Test_GETB_LogSizeExceedsMaxL_SetsSTO()
        {
            const uint heapVars = TEST_DATA_ADDRESS;

            regs.TOS = heapVars;
            WriteWord(heapVars + HeapMaxLOffset, 3); // MAXL = 3

            WriteInstruction(TEST_CODE_ADDRESS, Assemble("w3 getb $5")); // 5 > MAXL 3
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.True, "GETB must set STO when log_size exceeds MAXL");
        }

        [Test]
        [Description("GETB buddy-split of a larger block clears STO and returns the split remainder to the smaller freelist (test_stack_overflow.c Test 4)")]
        public void Test_GETB_BuddySplit_ClearsSTO_AndReturnsRemainder()
        {
            const uint heapVars = TEST_DATA_ADDRESS;
            const uint blockAddress = 0x8000;

            regs.TOS = heapVars;
            WriteWord(heapVars + HeapMaxLOffset, 4);
            // Only a 2^3 element is available; requesting 2^2 forces exactly one split.
            WriteWord(heapVars + FlogOffset(3), blockAddress);
            WriteWord(blockAddress, 0);

            regs.ST.STO = true; // stale bit from an earlier overflow

            WriteInstruction(TEST_CODE_ADDRESS, Assemble("w4 getb $2"));
            ExecuteInstruction();

            // Lower half returned as the allocation; upper half (2^2 words = 16 bytes further)
            // placed on FLOG[2].
            const uint upperHalf = blockAddress + (1u << 2) * 4u;

            Assert.That(regs.I4, Is.EqualTo(blockAddress), "GETB must return the lower half of the split element");
            Assert.That(ReadWord(heapVars + FlogOffset(2)), Is.EqualTo(upperHalf),
                "the split remainder (upper half) must be placed on FLOG[2]");
            Assert.That(regs.ST.STO, Is.False, "GETB success after a split must reset STO");
        }

        // ============================================================
        // ENTS / ENTSN stack overflow, as the control store does it.
        // CONT-STORE-10611: ENTS entry 000324B, ENTSN joins at 002416B.
        //   002421B  AM#34 - TOS, condition carry (new B + demand >= TOS, unsigned)
        //   002422B  clear the STO status bit (S1 bit 27)
        //   002423B  test trap enable bit 27
        //   002424B  set the STO status bit; enabled -> 000627B, the trap entry,
        //            before any frame word is written; not enabled -> 002425B,
        //            the frame is built as normal.
        // Mirrors nd500x test/test_stack_overflow.c tests 7 and 8 (commit e3828d9).
        // ============================================================

        private const uint OverflowOldB = 0x7000;
        private const uint OverflowNewB = 0x70F4;
        private const uint OverflowTos = 0x7100;
        private const uint OverflowDemand = 28;          // 0x70F4 + 28 >= 0x7100
        private const uint OverflowReturnAddress = 0x1234;
        private const uint OverflowArg1 = 0xAAAA;
        private const uint OverflowPoison = 0x5555;

        /// <summary>Set up an ENTS/ENTSN whose new frame ends past TOS.</summary>
        private void SetUpOverflowingEntry(uint ote1)
        {
            regs.OTE1 = ote1;
            regs.OTE2 = 0;
            regs.MTE1 = 0;
            regs.MTE2 = 0;
            regs.L = 0;
            regs.TOS = OverflowTos;
            regs.B = OverflowOldB;
            WriteWord(OverflowOldB + 8, OverflowNewB);   // old B.SP = new B
            WriteWord(OverflowNewB, OverflowPoison);      // PREVB slot, to see if it is written
            cpu.PendingCallReturnAddress = OverflowReturnAddress;
            cpu.PendingCallArgCount = 1;
            cpu.PendingCallArgAddresses[0] = OverflowArg1;
        }

        /// <summary>
        /// Run an entry instruction that must go to the trap entry. No trap handler is installed
        /// (THA is 0), so the trap ends in "trap handler missing", which stops the processor.
        /// </summary>
        private void ExecuteIntoMissingHandler()
        {
            Assert.Throws<CPUException>(() => ExecuteInstruction(), "an enabled stack overflow is a trap");
        }

        private void AssertOverflowFrameBuilt(string mnemonic)
        {
            Assert.That(regs.B, Is.EqualTo(OverflowNewB), mnemonic + " set B to the new frame past TOS");
            Assert.That(regs.L, Is.EqualTo(OverflowReturnAddress), mnemonic + " loaded L with the return address");
            Assert.That(ReadWord(OverflowNewB + 0), Is.EqualTo(OverflowOldB), "frame PREVB = old B");
            Assert.That(ReadWord(OverflowNewB + 4), Is.EqualTo(OverflowReturnAddress), "frame RETA = return address");
            Assert.That(ReadWord(OverflowNewB + 8), Is.EqualTo(OverflowNewB + OverflowDemand), "frame SP = new B + demand");
            Assert.That(ReadWord(OverflowNewB + 16), Is.EqualTo(1u), "frame N = 1");
            Assert.That(ReadWord(OverflowNewB + 20), Is.EqualTo(OverflowArg1), "frame ARG1 written");
            Assert.That(regs.ST.STO, Is.True, "STO status bit set (002424B)");
            Assert.That(cpu.PendingCallReturnAddress, Is.EqualTo(0u), "pending call state consumed");
        }

        private void AssertNoOverflowFrame(string mnemonic)
        {
            Assert.That(regs.B, Is.EqualTo(OverflowOldB), mnemonic + ": B unchanged when STO is enabled");
            Assert.That(ReadWord(OverflowNewB), Is.EqualTo(OverflowPoison), mnemonic + ": no frame word written");
        }

        [Test]
        [Description("ENTS past TOS with STO not enabled sets STO and still builds the frame (CONT-STORE-10611 002421B-002425B; nd500x test 7)")]
        public void Test_ENTS_Overflow_StoNotEnabled_BuildsFrame()
        {
            SetUpOverflowingEntry(0);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"ents ${OverflowDemand}"));
            ExecuteInstruction();
            AssertOverflowFrameBuilt("ENTS");
        }

        [Test]
        [Description("ENTS past TOS with STO enabled goes to the trap entry before any frame word is written (002424B -> 000627B; nd500x test 8)")]
        public void Test_ENTS_Overflow_StoEnabled_WritesNothing()
        {
            SetUpOverflowingEntry((uint)CpuND500.TrapCondition.STO);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"ents ${OverflowDemand}"));
            ExecuteIntoMissingHandler();
            AssertNoOverflowFrame("ENTS");
        }

        [Test]
        [Description("ENTSN past TOS with STO not enabled sets STO and still builds the frame (ENTSN joins ENTS at 002416B)")]
        public void Test_ENTSN_Overflow_StoNotEnabled_BuildsFrame()
        {
            SetUpOverflowingEntry(0);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"entsn ${OverflowDemand}, $2"));
            ExecuteInstruction();
            AssertOverflowFrameBuilt("ENTSN");
        }

        [Test]
        [Description("ENTSN past TOS with STO enabled writes nothing (002424B -> 000627B)")]
        public void Test_ENTSN_Overflow_StoEnabled_WritesNothing()
        {
            SetUpOverflowingEntry((uint)CpuND500.TrapCondition.STO);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"entsn ${OverflowDemand}, $2"));
            ExecuteIntoMissingHandler();
            AssertNoOverflowFrame("ENTSN");
        }

        // ============================================================
        // ENTM stack overflow, as the control store does it.
        // CONT-STORE-10611: ENTM entry 000322B, body 002367B-002402B.
        //   002371B  AM#32 := bottom + main demand
        //   002372B  AL#30 := bottom + total demand ; JSR 002362B (the check INIT uses)
        //   002362B  AM#32 - AL#30, condition carry (unsigned, 32-bit sums)
        //   002363B-002365B  clear STO, test TE bit 27, set STO; enabled -> 000627B
        // The check runs before the old-TOS save at 002373B-002376B.
        // Mirrors nd500x test/test_stack_overflow.c tests 11-13.
        // ============================================================

        private const uint EntmOldB = 0x7000;
        private const uint EntmOldSp = 0x7050;
        private const uint EntmOldTos = 0x7100;
        private const uint EntmBottom = 0x6000;

        private void SetUpEntm(uint ote1)
        {
            regs.OTE1 = ote1;
            regs.OTE2 = 0;
            regs.MTE1 = 0;
            regs.MTE2 = 0;
            regs.L = 0;
            regs.TOS = EntmOldTos;
            regs.B = EntmOldB;
            regs.ST.STO = false;
            WriteWord(EntmOldB + 8, EntmOldSp);           // old B.SP
            WriteWord(EntmOldSp, OverflowPoison);          // where old TOS would be saved
            WriteWord(EntmBottom, OverflowPoison);         // new frame PREVB slot
            cpu.PendingCallReturnAddress = OverflowReturnAddress;
            cpu.PendingCallArgCount = 1;
            cpu.PendingCallArgAddresses[0] = OverflowArg1;
        }

        [Test]
        [Description("ENTM with main >= total and STO not enabled sets STO and still builds the new stack and frame (002362B-002365B POPRET to 002373B; nd500x test 11)")]
        public void Test_ENTM_Overflow_StoNotEnabled_BuildsFrame()
        {
            const uint main = 0x200;
            const uint total = 0x100;
            SetUpEntm(0);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"entm ${EntmBottom}, ${main}, ${total}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.True, "002365B sets S1 bit 27 (STO) on the overflow");
            Assert.That(regs.B, Is.EqualTo(EntmBottom), "B := bottom of stack");
            Assert.That(regs.TOS, Is.EqualTo(EntmBottom + total), "TOS := bottom + total");
            Assert.That(regs.L, Is.EqualTo(OverflowReturnAddress), "L := return address");
            Assert.That(ReadWord(EntmOldSp), Is.EqualTo(EntmOldTos), "old TOS saved at old B.SP (002373B-002376B)");
            Assert.That(ReadWord(EntmBottom + 0), Is.EqualTo(EntmOldB), "frame PREVB = old B");
            Assert.That(ReadWord(EntmBottom + 8), Is.EqualTo(EntmBottom + main), "frame SP = bottom + main");
            Assert.That(ReadWord(EntmBottom + 20), Is.EqualTo(OverflowArg1), "frame ARG1 written");
            Assert.That(cpu.PendingCallReturnAddress, Is.EqualTo(0u), "pending call state consumed");
        }

        [Test]
        [Description("ENTM with main >= total and STO enabled goes to the trap entry before anything is written (002365B -> 000627B; nd500x test 12)")]
        public void Test_ENTM_Overflow_StoEnabled_WritesNothing()
        {
            SetUpEntm((uint)CpuND500.TrapCondition.STO);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"entm ${EntmBottom}, $256, $256"));
            ExecuteIntoMissingHandler();

            Assert.That(regs.B, Is.EqualTo(EntmOldB), "B unchanged when STO is enabled");
            Assert.That(regs.TOS, Is.EqualTo(EntmOldTos), "TOS unchanged when STO is enabled");
            Assert.That(ReadWord(EntmOldSp), Is.EqualTo(OverflowPoison), "old TOS not saved");
            Assert.That(ReadWord(EntmBottom), Is.EqualTo(OverflowPoison), "no frame word written");
        }

        [Test]
        [Description("ENTM compares the 32-bit sums bottom+main and bottom+total (002362B), so a total that wraps past 2^32 overflows although main < total (nd500x test 13)")]
        public void Test_ENTM_Overflow_WrappedSum_SetsSto()
        {
            const uint main = 0x100;
            const uint total = 0xFFFFB000;   // 0x6000 + total wraps to 0x1000
            SetUpEntm(0);
            WriteInstruction(TEST_CODE_ADDRESS, Assemble($"entm ${EntmBottom}, ${main}, ${total}"));
            ExecuteInstruction();

            Assert.That(regs.ST.STO, Is.True, "STO set: bottom + main >= wrapped bottom + total");
            Assert.That(regs.B, Is.EqualTo(EntmBottom), "frame still built with STO not enabled");
        }

        // ============================================================
        // ENTB-specific checks
        // ============================================================

        [Test]
        [Description("ENTB heap exhaustion must set STO and must not switch B to a phantom block")]
        public void Test_ENTB_Exhaustion_SetsSTO()
        {
            const uint heapVars = TEST_DATA_ADDRESS;
            const uint oldB = 0x5000;

            regs.TOS = heapVars;
            WriteWord(heapVars + HeapMaxLOffset, 4);
            for (uint k = 0; k <= 4; k++)
            {
                WriteWord(heapVars + FlogOffset(k), 0); // all freelists empty
            }

            regs.B = oldB;
            cpu.PendingCallReturnAddress = 0x5100; // ENTB must be preceded by CALL/CALLG
            cpu.PendingCallArgCount = 0;

            WriteInstruction(TEST_CODE_ADDRESS, Assemble("entb $2"));
            ExecuteInstruction(); // STO is ignorable -- execution completes without throwing

            Assert.That(regs.ST.STO, Is.True, "ENTB exhaustion must set STO");
            Assert.That(regs.B, Is.EqualTo(oldB), "ENTB must not switch B when no heap block was allocated");
        }
    }
}
