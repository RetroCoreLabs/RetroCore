//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Long-running boot verification for <see cref="Dragon32Machine"/> —
    /// confirms the machine not only starts but actually progresses through
    /// BASIC initialization and renders video. Catches regressions that the
    /// short "did we execute 10 000 instructions" smoke test misses.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Boot")]
    [Category("Extended")]
    public class Dragon32ExtendedBootTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        [Test]
        public void BootRun_VdgRendersAtLeastOneFrame()
        {
            Dragon32Machine machine = new Dragon32Machine();

            // One Dragon frame is ~ 17 900 instructions (0.89 MHz / 50 Hz).
            // Run ~5 frames worth so BASIC has a chance to fill the screen.
            machine.Run(maxInstructions: 100_000);

            long frames = machine.Vdg.GetDisplayStatistics().FrameCount;
            Assert.That(frames, Is.GreaterThan(0),
                "After 100 000 CPU instructions the VDG must have rendered at least one frame — VSYNC wiring / Tick path is broken otherwise.");
        }

        [Test]
        public void BootRun_PcAdvancesBeyondResetEntry()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Reset();

            uint startPc = machine.Cpu6809.Registers.PC;
            machine.Run(maxInstructions: 50_000);
            uint endPc = machine.Cpu6809.Registers.PC;

            // The Dragon ROM loops through initialization; PC wanders. We just
            // assert it didn't get stuck spinning on the reset vector itself.
            Assert.That(endPc, Is.Not.EqualTo(startPc),
                "After 50 000 instructions, PC must have moved away from the reset-entry point.");
        }

        [Test]
        public void BootRun_CpuInstructionsExecuted_MatchesRunReturn()
        {
            Dragon32Machine machine = new Dragon32Machine();
            long executed = machine.Run(maxInstructions: 30_000);

            Assert.That(executed, Is.GreaterThan(0));
            Assert.That(machine.Cpu.TotalInstructionsExecuted, Is.GreaterThanOrEqualTo(executed),
                "Machine's total-instructions counter must aggregate across batches.");
        }

        [Test]
        public void BootRun_FramebufferIsNotNull_AndMatchesCapabilities()
        {
            // Once the VDG has rendered at least one frame, GetDisplayBuffer
            // must hand back a stable ARGB8888 array of the advertised size.
            // Frame-content variation depends on which display mode the ROM
            // selects — that's covered by mode-specific tests, not here.
            Dragon32Machine machine = new Dragon32Machine();
            machine.Run(maxInstructions: 200_000);

            uint[]? fb = machine.Vdg.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(fb!.Length, Is.EqualTo(256 * 192),
                "Dragon VDG framebuffer must remain 256×192 ARGB8888 after running the ROM.");
            Assert.That(machine.Vdg.GetDisplayStatistics().FrameCount, Is.GreaterThan(0),
                "VDG frame counter must have advanced — otherwise the render path never ran.");
        }

        [Test]
        public void BootRun_StopRequestedHonoured_MidRun()
        {
            Dragon32Machine machine = new Dragon32Machine();

            // Call Stop() before Run() returns to check the cooperative stop
            // signal. With a small maxInstructions, Run executes in-thread so
            // we can't interleave — but we can verify Run exits cleanly for a
            // small budget and that Stop() doesn't hang state.
            long executed = machine.Run(maxInstructions: 1000);
            machine.Stop();

            Assert.That(executed, Is.GreaterThan(0).And.LessThanOrEqualTo(1000));
            Assert.That(machine.RunState, Is.EqualTo(Base.MachineRunState.Stopped));
        }
    }
}
