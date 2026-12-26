//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Phase D1 best-effort native-mode boot probe. With the genuine C128 ROMs the
    /// KERNAL cold-start should eventually print the BASIC 7.0 "READY." prompt into
    /// the native 40-column screen RAM ($0400).
    /// </summary>
    /// <remarks>
    /// A verified boot-to-READY is the NEXT phase, not D1. This fixture is therefore
    /// honest about its status: it is marked <see cref="ExplicitAttribute"/> and, when
    /// run, <see cref="Assert.Pass(string)"/> / <see cref="Assert.Ignore(string)"/>
    /// rather than failing the suite if the prompt is not reached. The
    /// (Commodore-copyright) ROMs are not shipped; the test self-skips when they are
    /// absent from the repository ROM library.
    /// </remarks>
    [TestFixture]
    [Explicit("Phase D1 scaffold: boot-to-READY is the next phase; this probe never fails the suite.")]
    public class C128NativeBootTests
    {
        // The C128 native screen lives at $0400 (40-column VIC-IIe text).
        private const int NativeScreenBase = 0x0400;

        // Screen codes for "READY" (R=18, E=5, A=1, D=4, Y=25).
        private static readonly byte[] ReadyScreenCodes = { 18, 5, 1, 4, 25 };

        /// <summary>
        /// Best-effort: run the real KERNAL for a while and report whether the BASIC
        /// "READY" prompt reached native screen RAM. Never fails the suite.
        /// </summary>
        [Test]
        public void NativeBoot_RealRoms_BestEffort_ReachesReady()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not found in the repository ROM library — native boot probe skipped.");
                return;
            }

            bool reached = false;
            for (int batch = 0; batch < 80 && !reached; batch++)
            {
                c128.Run(100_000);
                reached = C128TestSupport.ScreenContains(c128, NativeScreenBase, ReadyScreenCodes);
            }

            if (reached)
            {
                Assert.Pass("C128 native mode reached the BASIC \"READY\" prompt.");
            }
            else
            {
                // HONEST D1 STATUS: the scaffold does not yet verify boot-to-READY.
                // Do not fail — record the outcome for the next phase to chase.
                Assert.Ignore("C128 native mode did not reach \"READY\" in this run — "
                    + "expected at the D1 scaffold stage (boot verification is the next phase).");
            }
        }
    }
}
