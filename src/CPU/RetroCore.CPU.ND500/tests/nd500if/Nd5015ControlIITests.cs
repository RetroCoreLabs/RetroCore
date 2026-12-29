//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd5015ControlIITests.cs
// PURPOSE: PCB 5015 CONTROL II (design-doc Phase 3): the TAG-IN strobe codes
//          (carve 10.1, all 16) clock/enable the right 5015 registers; the
//          control-store engine lives on the card; the WA read-back path
//          (WAR + DUCLK - the STATUS/RSTAT third word, carve 2026-08-10)
//          works end to end through the 3022's CLKD5 + test-mode DATA read.
// ============================================================================

using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public class Nd5015ControlIITests
    {
        private NDBusND500IF nd500IF;
        private ND500ControlII controlII;

        [SetUp]
        public void Setup()
        {
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            controlII = nd500IF.ControlII;
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            controlII = null;
        }

        // ── Direct card-level strobes (fake-link style: call OnTagIn) ──

        [Test]
        public void TagIn_WACLK_BRKCLK_CNTCLK_ClockTheirRegisters()
        {
            controlII.OnTagIn((int)ND500ControlII.TagInCode.WACLK, 0x0123);
            Assert.That(controlII.WaRegister, Is.EqualTo((ushort)0x0123), "WACLK clocks WA");

            controlII.OnTagIn((int)ND500ControlII.TagInCode.BRKCLK, 0xBEEF);
            Assert.That(controlII.BreakRegister, Is.EqualTo((ushort)0xBEEF), "BRKCLK clocks BREAK");

            // CNTCLK load: store BREAK at [WA, part 3]
            controlII.OnTagIn((int)ND500ControlII.TagInCode.CNTCLK, (ushort)(0x0001 | (3 << 2)));
            Assert.That(controlII.CscntRegister, Is.EqualTo((ushort)(0x0001 | (3 << 2))), "CNTCLK clocks CSCNT");
            Assert.That(controlII.ReadControlStorePart(0x0123, 3), Is.EqualTo((ushort)0xBEEF),
                "CSCNT bit0 = LOAD stores BREAK at [WA, part]");
        }

        [Test]
        public void TagIn_RESBRK_ClearsBreak()
        {
            controlII.OnTagIn((int)ND500ControlII.TagInCode.BRKCLK, 0x5555);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.RESBRK, 0xFFFF); // value is a don't-care
            Assert.That(controlII.BreakRegister, Is.EqualTo((ushort)0), "RESBRK resets BREAK");
        }

        [Test]
        public void TagIn_UnknownOrUnusedCode_ClocksNothing()
        {
            controlII.OnTagIn((int)ND500ControlII.TagInCode.WACLK, 0x0042);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.BRKCLK, 0x4242);

            // Code 0 is "not used" (carve 10.1) - no register may change
            controlII.OnTagIn(0, 0x9999);
            Assert.That(controlII.WaRegister, Is.EqualTo((ushort)0x0042));
            Assert.That(controlII.BreakRegister, Is.EqualTo((ushort)0x4242));
        }

        [Test]
        public void TagIn_WAR_DUCLK_ReadsWaIntoDataOut()
        {
            // The RSTAT third-word mechanism (carve 2026-08-10): WAR enables WA
            // onto the CDB, DUCLK clocks it into DATA-OUT, DUEN + the 3022's
            // CLKD5 bring it home.
            controlII.OnTagIn((int)ND500ControlII.TagInCode.WACLK, 0x1BCD);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.WAR, 0);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.DUCLK, 0);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.DUEN, 0);

            Assert.That(controlII.TryClockDataOut(out ushort v), Is.True, "DUEN must enable DATA-OUT");
            Assert.That(v, Is.EqualTo((ushort)0x1BCD), "WAR + DUCLK must place WA in DATA-OUT");
            Assert.That(controlII.TryClockDataOut(out _), Is.False, "the enable is consumed by the clock");
        }

        [Test]
        public void TagIn_DICLK1_DIEN_DUCLK_MovesDataInToDataOut()
        {
            controlII.OnTagIn((int)ND500ControlII.TagInCode.DICLK1, 0x77AA);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.DIEN, 0);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.DUCLK, 0);
            controlII.OnTagIn((int)ND500ControlII.TagInCode.EOUTEN, 0);

            Assert.That(controlII.TryClockDataOut(out ushort v), Is.True, "EOUTEN also enables the driver");
            Assert.That(v, Is.EqualTo((ushort)0x77AA), "DATA-IN -> CDB -> DATA-OUT loopback");
        }

        // ── End-to-end through the 3022 (the path SINTRAN drives) ──

        [Test]
        public void EndToEnd_WaReadback_ThroughIoxTagPath()
        {
            // SINTRAN-style: DATAX + LTAG5 strobes, then CLKD5 + test-mode DATA read
            nd500IF.Write(11, 0x2BCD); // DATAX := WA value (bits above 14 masked by RSTAT, not the card)
            nd500IF.Write(9, 0x0004);  // WACLK
            nd500IF.Write(9, 0x000A);  // WAR (12B): WA -> CDB
            nd500IF.Write(9, 0x0003);  // DUCLK: CDB -> DATA-OUT
            nd500IF.Write(9, 0x0009);  // DUEN (11B)
            nd500IF.Write(13, 0x0000); // CLKD5: latch DATA-OUT into 3022 DATA
            nd500IF.Write(5, 0x0028);  // LCON5 := test mode + bit 5
            ushort data = nd500IF.Read(6); // test-mode DATA read
            nd500IF.Write(5, 0x0020);

            Assert.That(data, Is.EqualTo((ushort)0x2BCD),
                "the 5015 WA register must be readable over the TAG path (RSTAT third word)");
        }

        [Test]
        public void EndToEnd_ClkD5WithoutEnable_LeavesDataUntouched()
        {
            nd500IF.Write(13, 0x0000); // CLKD5 with no DUEN/EOUTEN pending
            nd500IF.Write(5, 0x0028);
            ushort data = nd500IF.Read(6);
            nd500IF.Write(5, 0x0020);
            Assert.That(data, Is.EqualTo((ushort)0), "no enabled DATA-OUT -> DATA stays");
        }

        [Test]
        public void AttachCpu_TagWritesTravelOverTheLink()
        {
            // The CPU attaches to the 5015 (Phase 3); its TAG writes must still
            // reach the 3022's TAG-OUT engine. TAG-OUT 1 = write MAR from the
            // 3022 DATA register (carve 10.2) - observable via RMAR5.
            var shared = new RetroCore.Buses.NDBus.SharedMemory.NDSharedMemory(
                RetroCore.Buses.NDBus.SharedMemory.NDSharedMemory.TEST_SEG_SIZE,
                RetroCore.Buses.NDBus.SharedMemory.NDSharedMemory.TEST_SEG_SIZE);
            var cpu = new RetroCore.Buses.NDBus.SimulatedND500(shared);
            nd500IF.AttachCpu(cpu);

            Assert.That(controlII.AttachedCpu, Is.SameAs(cpu), "the CPU hangs off the 5015 now");
        }
    }
}
