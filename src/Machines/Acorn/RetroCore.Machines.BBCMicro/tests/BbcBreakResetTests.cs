//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// BREAK-key reset behaviour, matching a real BBC:
    ///  - plain BREAK is a SOFT reset — it unlinks the resident BASIC program but
    ///    leaves it in RAM, recoverable with <c>OLD</c>.
    ///  - CTRL / SHIFT + BREAK is a HARD reset — a full power-on that clears RAM, so
    ///    the program is gone for good.
    /// </summary>
    /// <remarks>
    /// Needs the real OS + BASIC ROMs; the tests are IGNORED (not failed) when they
    /// are absent, like <see cref="BBCMicroBootTests"/>.
    /// </remarks>
    [TestFixture]
    public class BbcBreakResetTests
    {
        private const string Marker = "ZXQ";
        private const string Program = "10REM " + Marker;

        /// <summary>Run a number of emulated 50 Hz frames so the MOS finishes (re)booting.</summary>
        private static void RunFrames(BBCMicroMachine m, int frames)
        {
            for (int i = 0; i < frames; i++)
                m.Run(40_000);
        }

        /// <summary>
        /// Plain BREAK must NOT destroy the BASIC program: after the soft reset the
        /// program is unlinked (a bare <c>LIST</c> shows nothing) but <c>OLD</c> relinks
        /// it. The earlier full-machine reset ran the MOS power-on path and NEWed the
        /// program, which is what "BREAK deleted my code" was.
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void Break_SoftReset_LeavesProgramRecoverableWithOld()
        {
            BBCMicroMachine? machine = BbcTestHarness.BootToBasic();
            if (machine == null) return;
            BBCMicroMachine m = machine;

            BbcTestHarness.TypeLine(m, Program);
            BbcTestHarness.TypeLine(m, "LIST");
            Assert.That(BbcTestHarness.ScanMode7Text(m), Does.Contain(Marker),
                "program must be entered + listable before BREAK");

            // Plain BREAK (no modifier) → soft reset.
            IInputMachine input = m;
            input.KeyDown(HostKey.Pause);
            input.KeyUp(HostKey.Pause);
            RunFrames(m, 80);

            // OLD relinks the still-resident program; LIST then shows it again.
            BbcTestHarness.TypeLine(m, "OLD");
            BbcTestHarness.TypeLine(m, "LIST");
            Assert.That(BbcTestHarness.ScanMode7Text(m), Does.Contain(Marker),
                "after a soft BREAK the program must be recoverable with OLD");
        }

        /// <summary>
        /// CTRL + BREAK is a hard reset: a full power-on that clears RAM, so the program
        /// is gone and not even <c>OLD</c> can bring it back.
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void CtrlBreak_HardReset_ClearsProgram()
        {
            BBCMicroMachine? machine = BbcTestHarness.BootToBasic();
            if (machine == null) return;
            BBCMicroMachine m = machine;

            BbcTestHarness.TypeLine(m, Program);
            BbcTestHarness.TypeLine(m, "LIST");
            Assert.That(BbcTestHarness.ScanMode7Text(m), Does.Contain(Marker),
                "program must be entered + listable before CTRL-BREAK");

            // CTRL held + BREAK → hard reset.
            IInputMachine input = m;
            input.KeyDown(HostKey.LeftCtrl);
            input.KeyDown(HostKey.Pause);
            input.KeyUp(HostKey.Pause);
            input.KeyUp(HostKey.LeftCtrl);
            RunFrames(m, 80);

            BbcTestHarness.TypeLine(m, "OLD");
            BbcTestHarness.TypeLine(m, "LIST");
            Assert.That(BbcTestHarness.ScanMode7Text(m), Does.Not.Contain(Marker),
                "after a hard CTRL-BREAK the program must be cleared (not even OLD recovers it)");
        }
    }
}
