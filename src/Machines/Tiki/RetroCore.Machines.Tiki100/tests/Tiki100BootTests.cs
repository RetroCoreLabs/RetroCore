//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Boot-integration smoke tests for <see cref="Tiki100Machine"/>.
    ///
    /// <para>These tests drive the machine for a realistic number of CPU
    /// instructions and then assert that the emulator has <i>made
    /// progress</i> beyond the power-on state — most importantly that the
    /// ROM has had a chance to touch the display chip and put some
    /// non-zero content in the framebuffer.  This catches regressions
    /// like the CTC interrupt storm we had to fix in November 2026,
    /// where the Z80 got pinned inside an IM 2 handler and never
    /// reached the monitor's screen-init code.</para>
    ///
    /// <para>Not a boot-to-TIKO end-to-end test — that needs a floppy
    /// image + several seconds of real-time execution and belongs at
    /// the runner / integration-test level.  The bar here is much
    /// lower: "after N instructions, at least one pixel is not black".</para>
    /// </summary>
    [TestFixture]
    public class Tiki100BootTests
    {
        // Roughly one second of emulated time at 4 MHz (~8 cycles/instr).
        // Enough for the ROM to hand off to RAM, run device probes, fail
        // them (no disks mounted), drop to the monitor, and write its
        // "TIKI 100" splash to VRAM.
        private const int BootInstructions = 5_000_000;

        /// <summary>
        /// Every test here runs the boot ROM: fail them with the standard text when a required ROM
        /// file is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Tiki100Machine));
        }

        [Test]
        public void Boot_WithoutDisks_ProgressesPastInterruptHandlerArea()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();

            // Walk the machine in frame-sized chunks so a single bad Run
            // call doesn't freeze the test runner — each chunk is 10k
            // instructions (~50 Hz frame).
            int chunks = BootInstructions / 10_000;
            uint lastPc = m.Z80.Registers.PC;
            int sameLocationRuns = 0;

            for (int i = 0; i < chunks; i++)
            {
                m.Run(10_000);
                uint pc = m.Z80.Registers.PC;

                // Count how many consecutive chunks end with the PC in a
                // very narrow window (±16 bytes).  If 50 chunks in a row
                // land in the same window, the CPU is stuck.
                if (PcNear(pc, lastPc, 16))
                    sameLocationRuns++;
                else
                    sameLocationRuns = 0;
                lastPc = pc;
            }

            Assert.That(sameLocationRuns, Is.LessThan(50),
                $"Z80 appears stuck near PC=0x{lastPc:X4} for 50+ consecutive frames — likely an interrupt storm or tight polling loop with no exit.");
        }

        [Test]
        public void Boot_WithoutDisks_GeneratesNonBlackFramebuffer()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();

            // Drive the machine through a boot window.  Each chunk is
            // ~20 ms of emulated wall time; total ~10 seconds, more
            // than enough for KONTIKI to draw its boot splash.
            int chunks = BootInstructions / 10_000;
            for (int i = 0; i < chunks; i++)
                m.Run(10_000);

            uint[]? framebuffer = m.Display.GetDisplayBuffer();
            Assert.That(framebuffer, Is.Not.Null, "Display did not produce a framebuffer.");
            Assert.That(framebuffer!.Length, Is.GreaterThan(0), "Framebuffer is empty.");

            int nonZeroPixels = 0;
            for (int i = 0; i < framebuffer.Length; i++)
            {
                // A pixel is "non-black" if any colour channel is non-zero.
                // The ARGB alpha byte can be 0xFF on fully-transparent black
                // on some paths, so we mask it out before the check.
                if ((framebuffer[i] & 0x00FFFFFFu) != 0)
                    nonZeroPixels++;
            }

            long vramWrites = m.Display.VramWriteCount;
            long palWrites = m.Display.PaletteWriteCount;
            long palApplies = m.Display.PaletteApplyCount;
            long modeWrites = m.Display.ModeRegisterWriteCount;

            Assert.That(nonZeroPixels, Is.GreaterThan(0),
                $"Framebuffer is entirely black after boot.\n" +
                $"  Mode reg writes: {modeWrites}\n" +
                $"  VRAM writes:   {vramWrites}\n" +
                $"  Palette writes: {palWrites}\n" +
                $"  Palette applied: {palApplies}\n" +
                $"  Final PC: 0x{m.Z80.Registers.PC:X4}\n" +
                $"If VRAM=0 AND palette=0: ROM never touched the display — CPU stuck early (CTC storm, interrupt handler, device probe loop).\n" +
                $"If VRAM>0 but palette=0: ROM wrote the framebuffer but never set palette → everything renders as transparent black.\n" +
                $"If VRAM=0 but palette>0: ROM set palette but never wrote pixel data → index buffer is all zeros.\n" +
                $"If both>0 but pixels are still black: palette entry 0 is 0x000000 and every VRAM byte happens to reference slot 0.");
        }

        [Test]
        public void Boot_WithoutDisks_EnablesGfxOverlayAtLeastOnce()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.Reset();

            bool gfxWasEver = false;
            int chunks = BootInstructions / 10_000;
            for (int i = 0; i < chunks; i++)
            {
                m.Run(10_000);
                if (m.Display.IsEnabled)
                {
                    gfxWasEver = true;
                    break;
                }
            }

            Assert.That(gfxWasEver, Is.True,
                "The ROM never set the GFX bit in the system register (port 0x1C bit 3) during boot — screen-init code was not reached.");
        }

        private static bool PcNear(uint pc, uint reference, uint tolerance)
        {
            uint diff = pc > reference ? pc - reference : reference - pc;
            return diff <= tolerance;
        }
    }
}
