//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ControlStoreGateTests.cs
// PURPOSE: The control-store gate as seen by the SINTRAN monitor.
//
// The SINTRAN ND-500 monitor tests RSTA5 STATUS bit 9 (5CLOST = micro clock
// stopped = control store NOT loaded) before it will talk to the ND-500
// (VERSION etc.). A ready/idle ND-500 must present bit 9 CLEAR - this is the
// gate that hung the monitor before the fix.
//
// Authority: byte-verified carve,
//   E:\Dev\Ronny\NDInsight\SINTRAN\ND500\ND500-BUS-INTERFACE-REFERENCE.md
// Design + phase plan: Emulated.HW\ND\CPU\NDBUS\ND500-BUS-INTERFACE-DESIGN.md
// (section 5.3 "control-store load", locked decision 2: satisfy the gate only).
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
    public class ControlStoreGateTests
    {
        // RSTA5 STATUS bit 9 = 5CLOST (micro clock stopped = control store NOT loaded)
        private const ushort BIT9_5CLOST = (ushort)NDBusND500IF.StatusRegisterBits.ND500MicroClockStopped;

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

        private ushort ReadStatus()
        {
            return nd500IF.Read(2); // RSTA5
        }

        // ─── POSITIVE: the gate must pass on a ready/idle ND-500 ───

        [Test]
        public void Gate_InitialState_5CLOST_IsClear()
        {
            // Fresh interface: STATUS must read with bit 9 clear = control store loaded
            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Zero,
                "5CLOST (bit 9) must be CLEAR on a ready/idle ND-500 - the monitor gate must pass");
        }

        [Test]
        public void Gate_AfterReset_5CLOST_IsClear()
        {
            nd500IF.Reset();
            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Zero,
                "5CLOST must be CLEAR after Reset (STATUS = 0)");
        }

        [Test]
        public void Gate_AfterActivateCycle_5CLOST_StaysClear()
        {
            // Activate (CONTROL bit 2) runs the operation and completes - the gate
            // must still pass afterwards.
            nd500IF.Write(5, 0x0004); // LCON5: activate
            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Zero,
                "5CLOST must stay CLEAR through an activate/finish cycle");

            // Terminate back to idle
            nd500IF.Write(7, 0x0000); // TERM5
            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Zero,
                "5CLOST must stay CLEAR after terminate");
        }

        [Test]
        public void Gate_TagTraffic_DoesNotSet5CLOST()
        {
            // Neither ND-100 TAG-IN strobes nor ND-500 TAG-OUT codes may stop the clock
            for (ushort code = 0; code <= 15; code++)
            {
                nd500IF.Write(9, code); // LTAG5: TAG-IN strobe toward the 5015
            }
            for (ushort code = 0; code <= 5; code++)
            {
                simND500.WriteTag(code); // TAG-OUT from the microcode
            }

            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Zero,
                "TAG traffic must not set 5CLOST");
        }

        // ─── NEGATIVE: the one thing that DOES stop the clock ───

        [Test]
        public void Gate_MicroclockStop_Sets5CLOST()
        {
            // RETG5 (offset 15) bit 1 = micro STOP - used by SINTRAN 5MCST.
            // After it, the monitor gate must see "control store NOT loaded".
            nd500IF.Write(15, 0x0002);

            Assert.That(ReadStatus() & BIT9_5CLOST, Is.EqualTo(BIT9_5CLOST),
                "RETG5 MicroclockStop must SET 5CLOST (gate fails = clock stopped)");
        }

        [Test]
        public void Gate_MicroclockStop_ThenReset_ClearsAgain()
        {
            nd500IF.Write(15, 0x0002); // stop the clock
            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Not.Zero, "precondition: clock stopped");

            nd500IF.Reset(); // master clear
            Assert.That(ReadStatus() & BIT9_5CLOST, Is.Zero,
                "Reset must clear 5CLOST - gate passes again");
        }

        [Test]
        public void Gate_MicroclockStop_AlsoClearsBusyAndLock()
        {
            // Lock + busy via activate, then stop the clock
            nd500IF.Write(5, 0x0004);  // activate
            nd500IF.Write(15, 0x0002); // micro STOP

            ushort status = ReadStatus();
            Assert.That(status & (ushort)NDBusND500IF.StatusRegisterBits.ND500Busy, Is.Zero,
                "Micro STOP clears busy");
            Assert.That(status & (ushort)NDBusND500IF.StatusRegisterBits.InterfaceLocked, Is.Zero,
                "Micro STOP unlocks the interface");
        }
    }
}
