//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd3022RegisterTests.cs
// PURPOSE: PCB 3022 IOX register semantics - four-mode decode, MAR two-step,
//          STATUS/CONTROL bit behaviour. Positive AND negative (wrong-mode)
//          cases per ND500-BUS-INTERFACE-DESIGN.md section 8.
//
// The four decode modes are (locked x test-mode):
//   locked   = STATUS bit 5 (set by CONTROL activate, bit 2)
//   test     = CONTROL bit 3
//
// Authority: byte-verified carve section 3.1,
//   E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md
// ============================================================================

using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.SharedMemory;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public class Nd3022RegisterTests
    {
        private NDSharedMemory sharedMemory;
        private SimulatedND500 simND500;
        private NDBusND500IF nd500IF;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            simND500 = new SimulatedND500(sharedMemory);
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            simND500 = null;
            sharedMemory = null;
        }

        // ─── MAR (offsets 0/1): 24-bit two-step flip-flop ───

        [Test]
        public void Mar_TwoStepWrite_TwoStepRead()
        {
            // Write order is MS FIRST (carve 3.2 "Load MAR - 2 writes, MS first";
            // ACT50 writes the bank first). Read order is LS first.
            nd500IF.Write(1, 0x0055); // high 8 (MS part / bank)
            nd500IF.Write(1, 0xABCD); // low 16 -> MAR = 0x55ABCD

            ushort lo = nd500IF.Read(0);
            ushort hi = nd500IF.Read(0);
            Assert.That(lo, Is.EqualTo(0xABCD), "first read = low 16 bits");
            Assert.That(hi, Is.EqualTo(0x0055), "second read = high 8 bits");
        }

        [Test]
        public void Mar_HighWrite_MaskedTo8Bits()
        {
            nd500IF.Write(1, 0xFFFF); // MS write: only bits 0-7 may land -> MAR high = 0xFF
            nd500IF.Write(1, 0x0000); // LS write

            nd500IF.Read(0); // low
            ushort hi = nd500IF.Read(0);
            Assert.That(hi, Is.EqualTo(0x00FF), "MAR is 24-bit: high write masked to 8 bits");
        }

        [Test]
        public void Mar_FlipFlops_ResetByReset()
        {
            nd500IF.Write(1, 0x0011); // MS write - leaves write flip-flop on the LS half
            nd500IF.Reset();

            // After reset the flip-flop must start at the MS half again
            nd500IF.Write(1, 0x0033); // MS
            nd500IF.Write(1, 0x4444); // LS
            ushort lo = nd500IF.Read(0);
            ushort hi = nd500IF.Read(0);
            Assert.That(((uint)hi << 16) | lo, Is.EqualTo((uint)0x00334444),
                "Reset must clear the MAR write flip-flop (MS half first again)");
        }

        // ─── STATUS (offsets 2/3) ───

        [Test]
        public void Status_ReadableInEveryMode()
        {
            // Unlocked, not test
            Assert.DoesNotThrow(() => nd500IF.Read(2));

            // Unlocked, test
            nd500IF.Write(5, 0x0008);
            Assert.DoesNotThrow(() => nd500IF.Read(2));
            nd500IF.Write(5, 0x0000);

            // Locked, not test
            nd500IF.Write(5, 0x0004); // activate -> locked
            Assert.DoesNotThrow(() => nd500IF.Read(2));
        }

        [Test]
        public void Status_Load_RequiresUnlockedTestMode()
        {
            // POSITIVE: unlocked + test mode
            nd500IF.Write(5, 0x0008);  // test mode
            nd500IF.Write(3, 0x0004);  // LSTA5: set busy
            Assert.That(nd500IF.Read(2) & 0x0004, Is.Not.Zero, "LSTA5 works in unlocked+test");
            nd500IF.Write(3, 0x0000);
            nd500IF.Write(5, 0x0000);
        }

        [Test]
        public void Status_Load_Negative_IgnoredWithoutTestMode()
        {
            // NEGATIVE: not test mode -> LSTA5 must be a no-op
            ushort before = nd500IF.Read(2);
            nd500IF.Write(3, 0xFFFF);
            Assert.That(nd500IF.Read(2), Is.EqualTo(before),
                "LSTA5 outside test mode must not change STATUS");
        }

        // ─── CONTROL (offsets 4/5) ───

        [Test]
        public void Control_LoadAndReadBack_Unlocked()
        {
            nd500IF.Write(5, 0x0009); // int-enable (0) + test (3) so RCON5 is readable
            ushort control = nd500IF.Read(4);
            Assert.That(control, Is.EqualTo(0x0009), "RCON5 reads back what LCON5 loaded");
        }

        [Test]
        public void Control_Read_Negative_HiddenWhileLockedNotTest()
        {
            nd500IF.Write(5, 0x0004); // activate -> locked, not test
            Assert.That(nd500IF.isLocked, Is.True, "precondition: locked");

            ushort control = nd500IF.Read(4);
            Assert.That(control, Is.Zero, "RCON5 must read 0 while locked and not in test mode");
        }

        [Test]
        public void Control_Load_Negative_IgnoredWhileLockedNotTest()
        {
            nd500IF.Write(5, 0x0004); // activate -> locked
            Assert.That(nd500IF.isLocked, Is.True, "precondition: locked");

            // LCON5 while locked + not test must be a no-op - lock stays
            nd500IF.Write(5, 0x0000);
            Assert.That(nd500IF.isLocked, Is.True,
                "LCON5 while locked (not test) must be ignored - still locked");
        }

        [Test]
        public void Control_Activate_LocksAndRunsCompletionProtocol()
        {
            nd500IF.Write(5, 0x0004); // activate

            Assert.That(nd500IF.isLocked, Is.True, "activate locks the interface");
            // TRACE-PROVEN 2026-07-16: a bare activate (no mailbox message at MAR)
            // must NOT signal completion - SINTRAN's WRTAG helper wraps every TAG
            // strobe in LCON5:=44B, and a spurious FINISHED hung STATUS at $28.
            Assert.That(nd500IF.isFinished, Is.False, "bare activate must NOT set finished");
        }

        // ─── MCLR5 / TERM5 (offsets 6/7) - mode-dependent ───

        [Test]
        public void MasterClear_LockedNotTest_ResetsInterface()
        {
            nd500IF.Write(5, 0x0004); // activate -> locked
            Assert.That(nd500IF.isLocked, Is.True, "precondition: locked");

            nd500IF.Write(6, 0x0000); // MCLR5 in locked+not-test = master clear
            Assert.That(nd500IF.isLocked, Is.False, "master clear resets the interface");
            Assert.That(nd500IF.Read(2), Is.Zero, "STATUS = 0 after master clear");
        }

        [Test]
        public void MasterClearTerminate_TestMode_LoadData()
        {
            // In unlocked+test mode, offsets 6/7 re-decode to LOAD DATA low/high.
            nd500IF.Write(5, 0x0008); // test mode
            nd500IF.Write(6, 0x1234); // DATA low
            nd500IF.Write(7, 0x0056); // DATA high

            // Read DATA low back via MCLR5-in-test-mode
            ushort dataLow = nd500IF.Read(6);
            Assert.That(dataLow, Is.EqualTo(0x1234), "test-mode offset 6 reads DATA low");
        }

        [Test]
        public void Terminate_LockedNotTest_UnlocksBareActivate_NoSpuriousFinish()
        {
            nd500IF.Write(5, 0x0004); // bare activate (mar=0, no message) -> locked, no completion
            nd500IF.Write(7, 0x0000); // TERM5

            Assert.That(nd500IF.isLocked, Is.False, "terminate unlocks");
            Assert.That(nd500IF.isBusy, Is.False, "terminate clears busy");
            // FIX 2026-07-19 (root-caused via the CS-load stall + FUNCS carve + 3022 RegisterTrace):
            // TERM5 must NOT MANUFACTURE a completion on a bare unlock. A real ND500 MESSAGE has
            // SetOperationComplete set ND500Finished BEFORE TERM5 (so TERM5 re-affirms it + raises the
            // second level-12), but XTER500/XACT500 driving the ND-500 during the CONTROL-STORE LOAD
            // issue a bare TERM5 with NO pending completion; synthesizing ND500Finished there stuck the
            // finished bit through the CS-load and hung SINTRAN in an infinite LCON5/TERM5/LSTA5 retry.
            // The CS-LOAD-TRACE doc: "Bare CONTROL-activate: lock only - no busy, no finished, no
            // completion." Verified: live `status` now reaches "Loading Swapper" + the flag dump.
            Assert.That(nd500IF.isFinished, Is.False, "bare terminate does NOT synthesize finished");
        }

        [Test]
        public void Terminate_Negative_NoEffectWhenUnlockedNotTest()
        {
            // Not locked + not test: TERM5 must be a no-op
            ushort before = nd500IF.Read(2);
            nd500IF.Write(7, 0x0000);
            Assert.That(nd500IF.Read(2), Is.EqualTo(before),
                "TERM5 outside locked+not-test must not change STATUS");
        }

        // ─── TAG registers (offsets 8/9) ───

        [Test]
        public void TagIn_WriteViaLTAG5_ReadBackViaRTAG5()
        {
            nd500IF.Write(9, 0x0007); // TAG-IN strobe code 7 (CNTCLK)
            Assert.That(nd500IF.Read(8), Is.EqualTo(0x0007), "RTAG5 reads back the TAG-IN value");
        }

        [Test]
        public void TagIn_Negative_NoStrobeSideEffectsOn3022()
        {
            // TAG-IN strobes act on the 5015 (Phase 3) - the 3022's own registers
            // must be untouched (the old code clobbered MAR via WACLK).
            nd500IF.Write(1, 0x0011); // MS first per carve
            nd500IF.Write(1, 0x4321); // MAR = 0x114321

            nd500IF.Write(9, 0x0004); // WACLK strobe

            ushort lo = nd500IF.Read(0);
            ushort hi = nd500IF.Read(0);
            Assert.That(((uint)hi << 16) | lo, Is.EqualTo((uint)0x00114321),
                "WACLK must NOT touch the 3022 MAR");
        }

        [Test]
        public void TagOut_FromND500_OperatesOn3022Registers()
        {
            // TAG-OUT code 0: MAR -> DATA (read back via test-mode offset 6)
            nd500IF.Write(1, 0x0000); // MS first per carve
            nd500IF.Write(1, 0x9876); // MAR = 0x009876

            simND500.WriteTag(0x0000); // microcode drives TAG-OUT code 0

            nd500IF.Write(5, 0x0008); // test mode to read DATA
            Assert.That(nd500IF.Read(6), Is.EqualTo(0x9876), "TAG-OUT 0 copies MAR low to DATA");
        }

        [Test]
        public void TagOut_Negative_NeverSignalsCompletion()
        {
            for (ushort code = 0; code <= 5; code++)
            {
                simND500.WriteTag(code);
                Assert.That(nd500IF.isFinished, Is.False, $"TAG-OUT code {code} must not set finished");
            }
        }
    }
}
