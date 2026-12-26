//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: counts VIA1 port-A activity during the cold-init to confirm whether the KERNAL is
    /// talking to the MSM58321 RTC (driven over VIA1 PA) — i.e. whether the RTC is on the cold-init
    /// path and is the likely gate to a clean BASIC boot.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdRtcProbe
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        [Explicit("Diagnostic — reports VIA1/RTC access counts.")]
        public void Probe_Via1RtcAccess_DuringColdInit()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            long paWrites = 0;
            long pbWrites = 0;
            machine.Via1.OnPortAOutput += (data, mask) => paWrites++;
            machine.Via1.OnPortBOutput += (data, mask) => pbWrites++;

            machine.Run(20_000_000);

            // Also count total VIA1 bus accesses (reads + writes) and the PA input the RTC busy line uses.
            string report = $"VIA1 PA writes={paWrites} PB writes={pbWrites} totalAccess={machine.Via1.AccessCount}";
            TestContext.Progress.WriteLine(report);
            Assert.Pass(report);
        }
    }
}
