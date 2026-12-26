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
    /// Brings up the authentic C128 power-on sequence (opt-in <see cref="C128Machine.Z80FirstBoot"/>):
    /// the Z80 is the RESET CPU, runs its BIOS, then writes $D505 to hand control to the 8502 which
    /// boots BASIC. This staging is the prerequisite for the CP/M boot's <c>JMP $FFD0</c> path.
    /// </summary>
    [TestFixture]
    public class C128Z80FirstBootTests
    {
        // Screen codes for "READY" (R=18, E=5, A=1, D=4, Y=25).
        private static readonly byte[] ReadyCodes = { 18, 5, 1, 4, 25 };

        [Test]
        public void Z80FirstBoot_HandsOffToM8502_AndReachesBasic()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null)
            {
                Assert.Ignore("C128 ROMs not present — skipping the Z80-first boot diagnostic.");
                return;
            }
            if (!c128.Z80BiosAvailable)
            {
                Assert.Ignore("Z80 BIOS (z80bios.bin) not present — skipping the Z80-first boot diagnostic.");
                return;
            }

            c128.Z80FirstBoot = true;
            c128.Reset();

            bool z80ActiveAtReset = c128.IsZ80Active;
            ushort z80StartPc = (ushort)c128.Z80.Registers.PC;

            bool handedOffTo8502 = false;
            bool reachedReady = false;
            long z80Instrs = 0;
            for (int i = 0; i < 300 && !reachedReady; i++)
            {
                c128.Run(100_000);
                if (c128.IsZ80Active) { z80Instrs += 100_000; }
                if (!c128.IsZ80Active) { handedOffTo8502 = true; }
                reachedReady = C128TestSupport.ScreenContains(c128, 0x0400, ReadyCodes);
            }

            TestContext.Out.WriteLine(
                $"Z80-first: z80ActiveAtReset={z80ActiveAtReset} z80StartPC=${z80StartPc:X4} " +
                $"handedOffTo8502={handedOffTo8502} reachedReady={reachedReady} " +
                $"final 8502PC=${c128.ProgramCounter:X4} z80PC=${(ushort)c128.Z80.Registers.PC:X4} " +
                $"isZ80Active={c128.IsZ80Active}");

            // Authentic power-on: the Z80 is the reset CPU (starts at its BIOS $0000)...
            Assert.That(z80ActiveAtReset, Is.True, "Z80 must be the active CPU at reset (Z80-first power-on).");
            Assert.That(z80StartPc, Is.EqualTo((ushort)0x0000), "Z80 starts at its BIOS reset vector $0000.");
            // ...then it runs the BIOS (scanning the keyboard via port I/O wired to memory) and writes
            // $D505 to hand control to the 8502, which boots BASIC to READY.
            Assert.That(handedOffTo8502, Is.True, "the Z80 BIOS must hand control to the 8502 via $D505.");
            Assert.That(reachedReady, Is.True, "the 8502 must reach the BASIC 7.0 READY prompt after the hand-off.");
        }
    }
}
