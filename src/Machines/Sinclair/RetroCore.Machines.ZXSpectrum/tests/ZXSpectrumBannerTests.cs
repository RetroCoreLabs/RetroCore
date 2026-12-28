//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.ZXSpectrum.Rom;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// THE regression gate: the 48K ROM must boot far enough to lay the
    /// "© 1982 Sinclair Research Ltd" banner into screen memory. Without a
    /// working ULA video path, 50 Hz IM 1 interrupt, keyboard read, and memory
    /// map, the banner never appears.
    /// </summary>
    /// <remarks>
    /// The 48K ROM is loaded from disk (not embedded), so each test skips when
    /// <c>48.rom</c> is absent from the machine's ROM folder.
    /// </remarks>
    [TestFixture]
    public class ZXSpectrumBannerTests
    {
        // The bitmap region ($4000-$57FF) is blank (all zero) on a freshly cleared
        // screen; the © message at the bottom writes non-zero bitmap bytes. (The
        // attributes stay at the default $38, so the banner shows up in the BITMAP,
        // not the attribute map.)
        private const uint BitmapStart = 0x4000;
        private const uint BitmapEnd = 0x57FF;

        [Test]
        [Timeout(60_000)]
        public void Spectrum48K_Boots_BannerRenderedToScreen()
        {
            if (!ZXSpectrumRoms.Has48kRom)
                Assert.Ignore("48.rom not present in ROOT/Machines/ZXSpectrum/ROMs.");

            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            machine.Reset();

            // Run up to ~10M instructions, checking periodically so we stop as soon
            // as the banner is on screen (boot prints it within a few frames).
            const long MaxInstructions = 10_000_000;
            long executed = 0;
            int nonZero = 0;
            while (executed < MaxInstructions)
            {
                executed += machine.Run(250_000);
                nonZero = CountNonZeroBitmap(machine);
                if (nonZero >= 50) break;
            }

            Assert.That(executed, Is.GreaterThan(0), "CPU advanced");
            Assert.That(nonZero, Is.GreaterThanOrEqualTo(50),
                "48K ROM must render the copyright banner (non-zero bitmap bytes) into screen RAM");

            // The framebuffer must be pullable and non-null for the host.
            uint[]? fb = machine.Ula.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
        }

        [Test]
        [Timeout(60_000)]
        public void Spectrum48K_InterruptFires_DuringBoot()
        {
            if (!ZXSpectrumRoms.Has48kRom)
                Assert.Ignore("48.rom not present in ROOT/Machines/ZXSpectrum/ROMs.");

            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            machine.Reset();

            int irqs = 0;
            machine.Ula.OnInterruptRaised += () => irqs++;

            machine.Run(1_000_000);   // ~14 frames of T-states
            Assert.That(irqs, Is.GreaterThan(0), "50 Hz IM 1 interrupt must fire during boot");
        }

        /// <summary>
        /// A frame interrupt that comes while interrupts are off is gone when the program turns
        /// them on again later: the ULA holds the line for 32 T-states only
        /// (<see cref="RetroCore.Chips.Sinclair.UlaConstants.InterruptTStates"/>).
        /// </summary>
        [Test]
        public void Spectrum48K_AFrameInterruptMissedWithInterruptsOff_DoesNotComeLater()
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            machine.Reset();
            bool raised = false;
            machine.Ula.OnInterruptRaised += () => raised = true;
            // DI and then NOPs: 48 KB of RAM is empty, so the program runs through zeros.
            machine.Bus.WriteMemory(0x8000, 0xF3);
            machine.Z80.Registers.PC = 0x8000;
            while (!raised)
            {
                machine.Run(1);
            }
            machine.Run(20);   // 80 T-states of NOP
            Assert.That(machine.Z80.Registers.IFF1, Is.False);

            uint before = machine.Z80.Registers.PC;
            machine.Z80.Registers.InterruptMode = RetroCore.CPU.Z80.InterruptMode.Mode1;
            machine.Z80.Registers.IFF1 = true;
            machine.Run(1);

            Assert.That(machine.Z80.Registers.PC, Is.EqualTo(before + 1), "the next NOP ran, no interrupt");
        }

        // FRAMES system variable (23672 = $5C78, 3-byte little-endian counter)
        // is incremented once per frame by the ROM's 0x0038 interrupt handler.
        // It only advances if the CPU (a) services the 50 Hz IM 1 interrupt and
        // (b) returns from the handler to the right place — i.e. only if HALT
        // parks the CPU correctly. A stuck FRAMES = the post-banner hang.
        private const uint Frames = 0x5C78;

        [Test]
        [Timeout(60_000)]
        public void Spectrum48K_ReachesMainLoop_FramesCounterKeepsIncrementing()
        {
            if (!ZXSpectrumRoms.Has48kRom)
                Assert.Ignore("48.rom not present in ROOT/Machines/ZXSpectrum/ROMs.");

            ZXSpectrumMachine machine = new ZXSpectrumMachine("48k");
            machine.Reset();

            // Run well past the RAM test / banner into the EI+HALT main loop.
            machine.Run(6_000_000);
            long first = ReadFrames(machine);

            // Several more frames' worth of execution.
            machine.Run(3_000_000);
            long second = ReadFrames(machine);

            Assert.That(second, Is.GreaterThan(first),
                "FRAMES must keep incrementing — a stuck counter is the post-banner HALT hang "
                + "(CPU ran away past HALT and the interrupt return address was corrupted).");
        }

        private static long ReadFrames(ZXSpectrumMachine m)
            => m.Bus.ReadMemory(Frames)
             | ((long)m.Bus.ReadMemory(Frames + 1) << 8)
             | ((long)m.Bus.ReadMemory(Frames + 2) << 16);

        private static int CountNonZeroBitmap(ZXSpectrumMachine machine)
        {
            int count = 0;
            for (uint addr = BitmapStart; addr <= BitmapEnd; addr++)
            {
                if (machine.Bus.ReadMemory(addr) != 0) count++;
            }
            return count;
        }
    }
}
