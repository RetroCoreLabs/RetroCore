//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Boots EmuTOS on the <b>Mega ST</b> (the ST + BLiTTER) far enough to reach
    /// the GEM desktop, where EmuTOS routes its VDI blits (work-area fill, mouse
    /// cursor save/restore) through the BLiTTER. Asserts the blitter is actually
    /// exercised and that the resulting framebuffer is a real screen — not the
    /// all-black / corrupted field a broken blit produces, and not a CPU derail.
    /// </summary>
    /// <remarks>
    /// This is the regression guard for the BLiTTER's correctness on a real OS:
    /// the EmuTOS cursor / menu save-restore path uses skew + FXSR + NFSR, which is
    /// exactly where an algorithm divergence corrupts memory. The fixture
    /// <see cref="Assert.Ignore(string)"/>s when no 256 KB EmuTOS image is staged,
    /// so CI without the media skips rather than fails.
    /// </remarks>
    [TestFixture]
    public class AtariMegaSTBlitterBootTests
    {
        private const uint EmuTosResetPc = 0xE00030u;
        private const int BootChunk = 20_000_000;
        private const int BootChunks = 8;

        private static readonly string[] EmuTosCandidates =
        {
            "emutos.img",
            "emutos-us.img",
            "etos256uk.img",
            "etos256us.img",
        };

        /// <summary>Resolve a 256 KB EmuTOS image, or <see cref="Assert.Ignore(string)"/> when none is staged.</summary>
        /// <returns>The EmuTOS ROM bytes.</returns>
        private static byte[] LoadEmuTosOrIgnore()
        {
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");

            for (int i = 0; i < EmuTosCandidates.Length; i++)
            {
                string candidate = Path.Combine(romFolder, EmuTosCandidates[i]);
                if (File.Exists(candidate))
                {
                    byte[] bytes = File.ReadAllBytes(candidate);
                    if (bytes.Length == 256 * 1024) return bytes;
                }
            }

            Assert.Ignore($"No 256 KB EmuTOS image in {romFolder}; stage emutos.img to run the Mega ST blitter boot test.");
            return Array.Empty<byte>();
        }

        /// <summary>Build a Mega ST (2 MB) with EmuTOS installed, reset and ready to run.</summary>
        /// <returns>A reset Mega ST booting EmuTOS, with the blitter fitted.</returns>
        private static AtariMegaSTMachine BuildMegaStWithEmuTos()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            AtariMegaSTMachine machine = new AtariMegaSTMachine("MEGA2", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS 256 KB image must install at $E00000");
            machine.Reset();
            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(EmuTosResetPc), "Mega ST must reset into the EmuTOS header vector");
            Assert.That(machine.Blitter, Is.Not.Null, "Mega ST must have a BLiTTER fitted");
            return machine;
        }

        [Test]
        public void MegaST_EmuTos_ReadsTheRtc_DuringBoot()
        {
            // Proves the Mega ST actually USES the RP5C15: EmuTOS reads the RTC's
            // BCD registers during boot to seed the GEMDOS date/time, so the
            // register-read counter must advance. (The chip reports the host clock;
            // here we only care that the firmware touches it.)
            AtariMegaSTMachine machine = BuildMegaStWithEmuTos();
            Assert.That(machine.Rtc, Is.Not.Null);

            long before = machine.Rtc!.RegisterReadCount;
            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            Assert.That(machine.Rtc!.RegisterReadCount, Is.GreaterThan(before),
                "EmuTOS should read the Mega ST RTC registers during boot to set the system clock");
        }

        [Test, Explicit("Diagnostic — dumps the first blits EmuTOS programs on the Mega ST.")]
        public void Dump_FirstBlits()
        {
            AtariMegaSTMachine machine = BuildMegaStWithEmuTos();
            int n = 0;
            machine.Blitter!.OnStarted += (src, dst, xc, yc, sxi, syi, dxi, dyi, hop, lop, ctrl, skew, em1, em2, em3) =>
            {
                if (n < 40)
                {
                    TestContext.Out.WriteLine(
                        $"#{n,2} src={src:X6} dst={dst:X6} x={xc} y={yc} sxi={sxi} syi={syi} dxi={dxi} dyi={dyi} " +
                        $"HOP={hop} LOP={lop:X} ctrl={ctrl:X2} skew={skew:X2} em=({em1:X4},{em2:X4},{em3:X4})");
                }
                n++;
            };
            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);
            TestContext.Out.WriteLine($"TOTAL BLITS: {n}");
        }

        [Test]
        public void MegaST_EmuTos_DesktopDraw_UsesBlitter_WithoutCorruptionOrDerail()
        {
            AtariMegaSTMachine machine = BuildMegaStWithEmuTos();

            // Count blits — proves EmuTOS actually routes VDI draws through the
            // BLiTTER once it detects one on the Mega ST.
            int blitCount = 0;
            machine.Blitter!.OnDone += () => blitCount++;

            for (int c = 0; c < BootChunks; c++)
            {
                machine.Run(BootChunk);
            }

            // 1) The CPU must not have derailed into a halt / address-error spin —
            //    PC should still be executing EmuTOS ROM or RAM trampolines, not
            //    parked at 0 / open bus.
            uint pc = machine.Cpu68000.State.PC;
            Assert.That(pc, Is.Not.EqualTo(0u), "CPU derailed to PC=0 (a broken blit corrupting a vector would do this)");

            // 2) EmuTOS must actually have used the blitter by the time the desktop
            //    is up (work-area fill + mouse cursor save/restore go through it).
            Assert.That(blitCount, Is.GreaterThan(0),
                "EmuTOS should route GEM/VDI blits through the BLiTTER on the Mega ST");

            // 3) The framebuffer must be a REAL screen — a broken blit floods it with
            //    one value (all-black / all-set). Require BOTH a large field AND a
            //    meaningful amount of content, like the base-ST boot-progress test.
            uint[]? fb = machine.Shifter.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null, "Shifter must produce a framebuffer");

            int black = 0, white = 0, other = 0;
            for (int i = 0; i < fb!.Length; i++)
            {
                if (fb[i] == 0xFF000000u) black++;
                else if (fb[i] == 0xFFFFFFFFu) white++;
                else other++;
            }

            // A corrupted blit floods the screen black; a healthy mono desktop is a
            // mostly-white field with dithered/menu/icon content.
            Assert.That(black, Is.LessThan(fb.Length * 9 / 10),
                $"framebuffer is almost entirely black — a broken blit flooded it (black={black}/{fb.Length})");
            Assert.That(white + other, Is.GreaterThan(fb.Length / 10),
                $"framebuffer has too little non-black content (white={white} other={other} black={black})");
        }
    }
}
