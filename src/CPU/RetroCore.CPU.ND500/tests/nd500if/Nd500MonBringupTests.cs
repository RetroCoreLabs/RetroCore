//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500MonBringupTests.cs
// PURPOSE: Drive the EXACT SINTRAN / ND-500-MON bring-up IOX sequences against
//          the emulated 3022 (NDBusND500IF) and assert the documented outcomes.
//
// Every sequence below is transcribed from the byte-verified carve / NPL source
// (grades as noted per test). Authority:
//   E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md
//     section 5 (ACT50 + enable sequence), section 8.1 (CH5CPUPRESENT),
//     section 9 (5MCST / XTER500 / CLE5STATUS), section 11 (ECSLOAD gate)
//   ...\re\ND500-SYSTEM-MONITOR\ND500-3022-IOX-DRIVER.ASM (WRTAG, BYTES)
//   ...\re\ND500-SYSTEM-MONITOR\ND500-CONTROL-STORE-GATE.md (5CLOST, BYTES)
//
// Register offsets are DECIMAL enum indices; octal originals in comments:
//   0=RMAR5(0) 1=LMAR5(1) 2=RSTA5(2) 3=LSTA5(3) 5=LCON5(5) 6=MCLR5(6)
//   7=TERM5(7) 8=RTAG5(10) 9=LTAG5(11) 12=SLOC5(14) 14=UNLC5(16) 15=RETG5(17)
//
// CPU-TYPE NOTE (CH5CPUPRESENT, carve 8.1, grade NPL+SYMBOL): SINTRAN detects a
// 3022/ND-500 by arming the IOX-error trap and reading RSTA5 - NO IOX ERROR
// (A=0 after reading IIC) means the interface IS present. There is NO hardware
// CPU-type register on the 3022: the type value (CPUAVAILABLE: OLD500=1,
// SAMSON=3, mask 5CPUTYPE=7) lives in the SINTRAN datafield, and micro-program
// version / CPU type are read via MON 60B subfunctions 041B/057B/170B as
// MESSAGE answers, not registers. The emulator equivalent of "present" is that
// the RSTA5 read succeeds - tested below.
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
    [Category("Bringup")]
    public class Nd500MonBringupTests
    {
        private const ushort BIT5_5ILOCK = (ushort)NDBusND500IF.StatusRegisterBits.InterfaceLocked;       // 000040
        private const ushort BIT9_5CLOST = (ushort)NDBusND500IF.StatusRegisterBits.ND500MicroClockStopped; // 001000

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

        // ─── CH5CPUPRESENT (carve 8.1, grade NPL+SYMBOL) ───

        [Test]
        public void CpuPresent_Rsta5Probe_Succeeds()
        {
            // SINTRAN's presence test: read RSTA5 under the IOX-error trap; no error
            // = interface present. The emulator must answer the read (any value)
            // without faulting for the ND-500 to be detected at boot.
            ushort status = 0;
            Assert.DoesNotThrow(() => status = nd500IF.Read(2), "RSTA5 probe must not fault");

            // And a freshly powered, CS-loaded, idle ND-500 must present the ready
            // pattern the boot path expects: not locked (5ILOCK clear), clock
            // running (5CLOST clear).
            Assert.That(status & BIT5_5ILOCK, Is.Zero, "5ILOCK clear = not running");
            Assert.That(status & BIT9_5CLOST, Is.Zero, "5CLOST clear = control store loaded");
        }

        // ─── ACT50 - reactivate with a queued message (carve 5.2, grade NPL) ───

        [Test]
        public void Act50_MarMsFirst_ThenControl5_LocksAndPointsMarAtMessage()
        {
            // Step 1: A:=5MBBANK  ; LMAR5   % MAR (MS) := message bank
            nd500IF.Write(1, 0x00BB);
            // Step 2: A:=X        ; LMAR5   % MAR (LS) := message address
            nd500IF.Write(1, 0x1234);
            // Step 3: A:=5 (oct)  ; LCON5   % int-enable (bit0) + activate/lock (bit2)
            nd500IF.Write(5, 0x0005);

            // MAR must point at the message the microcode will DMA-fetch
            ushort marLo = nd500IF.Read(0);
            ushort marHi = nd500IF.Read(0);
            Assert.That(((uint)marHi << 16) | marLo, Is.EqualTo((uint)0x00BB1234),
                "MAR = bank:address of the queued message (MS written first)");

            // Activate locks the interface; with no valid mailbox message at MAR
            // (this test's MAR target holds no MSGN500 block), NO completion is
            // signalled (trace-proven 2026-07-16: spurious FINISHED hung STATUS).
            Assert.That(nd500IF.Read(2) & BIT5_5ILOCK, Is.EqualTo(BIT5_5ILOCK), "locked while running");
            Assert.That(nd500IF.isFinished, Is.False, "no completion without a processed message");
        }

        // ─── Enable sequence - no waiting message (carve 5.3, grade NPL) ───

        [Test]
        public void EnableSequence_TestClearStatus_EnableInt_SetLock()
        {
            // NOTE (carve dossier C5): the NPL comment "Enable for interrupt" sits on
            // the A:=10 write, but 10 (oct) is TEST MODE bit 3 - not int-enable.
            nd500IF.Write(5, 0x0008); // Step 1: A:=10(oct); LCON5  % enter TEST MODE
            nd500IF.Write(3, 0x0000); // Step 2: A:=0      ; LSTA5  % clear STATUS (legal only unlocked+test)
            nd500IF.Write(5, 0x0001); // Step 3: A:=1      ; LCON5  % leave test, enable interrupt
            nd500IF.Write(12, 0x0001); // Step 4:            SLOC5  % set lock (value unused)

            Assert.That(nd500IF.isLocked, Is.True, "SLOC5 must set the interface lock (STATUS bit 5)");
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero, "clock still running");
        }

        // ─── 5MCST "micro stop" (carve 9.1, grade NPL+BYTES) ───

        [Test]
        public void Mcst5_Unlock_DisableTagIn_StopBit()
        {
            // Precondition: ND-500 running (activate -> locked)
            nd500IF.Write(5, 0x0004);
            Assert.That(nd500IF.isLocked, Is.True, "precondition: running/locked");

            // 5MCST does NOT touch MCLR5 - it sets the microcode STOP bit via RETG5:
            nd500IF.Write(14, 0x0000); // Step 1: UNLC5           % unlock
            nd500IF.Write(5, 0x0020);  // Step 2: A:=40(oct); LCON5 % disable TAG-IN decoding (bit5)
            nd500IF.Write(15, 0x0002); // Step 3: A:=2      ; RETG5 % SET THE STOP BIT (bit1)

            ushort status = nd500IF.Read(2);
            Assert.That(status & BIT9_5CLOST, Is.EqualTo(BIT9_5CLOST), "micro clock stopped (5CLOST set)");
            Assert.That(status & BIT5_5ILOCK, Is.Zero, "unlocked");
            Assert.That(nd500IF.isBusy, Is.False, "not busy after stop");
        }

        // ─── XTER500 terminate (carve 9.2, grade NPL) ───

        [Test]
        public void Xter500_Terminate_ReleasesLock()
        {
            // Precondition: running (locked)
            nd500IF.Write(5, 0x0004);
            // Emulator completes the operation synchronously but stays locked until
            // terminate - verify from STATUS like the driver does.
            Assert.That(nd500IF.Read(2) & BIT5_5ILOCK, Is.EqualTo(BIT5_5ILOCK), "precondition: 5ILOCK set");

            // XTER500: write TERM5, then poll RSTA5 until 5ILOCK clears
            nd500IF.Write(7, 0x0000); // TERM5

            bool unlocked = false;
            for (int poll = 0; poll < 16; poll++) // bounded loop like the driver
            {
                if ((nd500IF.Read(2) & BIT5_5ILOCK) == 0) { unlocked = true; break; }
            }
            Assert.That(unlocked, Is.True, "TERM5 must release 5ILOCK (microcode acknowledges stop)");
            // FIX 2026-07-19: a bare XTER500 TERM5 (no pending completion - this is a plain
            // stop/unlock, mar=0) must NOT synthesize ND500Finished. Manufacturing it stuck the
            // finished bit through the CONTROL-STORE LOAD and hung SINTRAN; live status now completes.
            Assert.That(nd500IF.isFinished, Is.False, "bare terminate (no completion) does NOT set finished");
        }

        [Test]
        public void Xter500_TimeoutPath_McstForcesStop()
        {
            // Driver fallback: if 5ILOCK never clears, CALL X5MCST (forced stop).
            // Drive the full forced-stop sequence and verify the end state matches
            // what the driver requires before it reports ESPTIMOUT.
            nd500IF.Write(5, 0x0004);   // running/locked
            nd500IF.Write(14, 0x0000);  // UNLC5
            nd500IF.Write(5, 0x0020);   // LCON5 := 40(oct)
            nd500IF.Write(15, 0x0002);  // RETG5 := 2 (stop bit)

            ushort status = nd500IF.Read(2);
            Assert.That(status & BIT5_5ILOCK, Is.Zero, "forced stop leaves the interface unlocked");
            Assert.That(status & BIT9_5CLOST, Is.EqualTo(BIT9_5CLOST), "and the micro clock stopped");
        }

        // ─── CLE5STATUS - clear latched power status (carve 9.3, grade NPL) ───

        [Test]
        public void Cle5Status_ClearsPowerLatches_ViaTestModeStatusWrite()
        {
            // Preload the 5PFAIL (bit7) / 5POWOF (bit8) latches via test mode
            // (bits 7/8 ARE writable via LSTA5; bits 0/5/9/15 are not - TST26)
            nd500IF.Write(5, 0x0008);           // test mode
            nd500IF.Write(3, (ushort)0x0180);   // set bits 7+8
            nd500IF.Write(5, 0x0000);

            ushort latched = nd500IF.Read(2);
            Assert.That(latched & 0x0180, Is.EqualTo(0x0180), "precondition: 5PFAIL+5POWOF latched");

            // CLE5STATUS: enter test mode, write status back masked, leave test mode.
            // Mask 177177(oct) = 0xFE7F clears both 5POWOF and 5PFAIL.
            nd500IF.Write(5, 0x0008);                       // A:=10; LCON5 (test mode)
            ushort current = nd500IF.Read(2);               // read RSTA5
            nd500IF.Write(3, (ushort)(current & 0xFE7F));   // LSTA5 := status & 177177
            nd500IF.Write(5, 0x0000);                       // leave test mode

            ushort cleared = nd500IF.Read(2);               // re-read
            Assert.That(cleared & 0x0180, Is.Zero, "power latches cleared");
        }

        // ─── WRTAG - carved low-level helper (ND500-3022-IOX-DRIVER.ASM @051116B, grade BYTES) ───

        [Test]
        public void Wrtag_ByteVerifiedSequence_RunsClean()
        {
            // Step 1: A:=tag ; LTAG5   % write TAG value toward the 5015
            nd500IF.Write(9, 0x0013);
            // Step 2: A:=44(oct); LCON5  % activate (bit2) + disable TAG-IN decode (bit5)
            nd500IF.Write(5, 0x0024);
            // Step 3: UNLC5            % release lock
            nd500IF.Write(14, 0x0000);
            // Step 4: A:=40(oct); LCON5  % keep TAG-IN decode disabled, clear activate
            nd500IF.Write(5, 0x0020);

            Assert.That(nd500IF.Read(8), Is.EqualTo(0x0013), "TAG value latched (RTAG5 read-back)");
            Assert.That(nd500IF.isLocked, Is.False, "sequence ends unlocked");
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero, "TAG traffic never stops the clock");
        }

        // ─── The ECSLOAD gate decision (carve section 11 + CONTROL-STORE-GATE, BYTES) ───

        [Test]
        public void EcsloadGate_StoppedClock_MeansControlStoreMustBeLoaded()
        {
            // The driver's decision input for "return ECSLOAD=2032B, monitor must
            // download CONTROL-STORE:DATA and retry" is exactly RSTA5 bit 9.
            // Ready CPU -> proceed:
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.Zero, "ready: gate passes, no download");

            // Stopped clock -> the driver must see the download condition:
            nd500IF.Write(15, 0x0002); // RETG5 stop bit
            Assert.That(nd500IF.Read(2) & BIT9_5CLOST, Is.EqualTo(BIT9_5CLOST),
                "stopped: driver returns ECSLOAD (2032B) and nd-500-mon auto-loads CONTROL-STORE:DATA");
        }
    }
}
