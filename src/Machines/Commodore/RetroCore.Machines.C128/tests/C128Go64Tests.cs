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
    /// Phase D4 — the C128's GO64 / C64 personality. Verifies the mode-switch + the
    /// C64-mode banking, and (with the genuine ROMs) that the C64-mode KERNAL boots to
    /// the "COMMODORE 64 BASIC V2" banner.
    /// </summary>
    /// <remarks>
    /// The (Commodore-copyright) C128 ROMs are not shipped; every test self-skips when
    /// they are absent from the repository ROM library, exactly like the native boot
    /// fixture.
    /// </remarks>
    [TestFixture]
    public class C128Go64Tests
    {
        // The C64 native screen lives at $0400 (the same place as on a real C64).
        private const int C64ScreenBase = 0x0400;

        // The screen codes for "COMMODORE" — scanned in the $0400 screen matrix. These
        // are the same screen codes the C64 boot test asserts for the BASIC banner.
        private static readonly byte[] CommodoreScreenCodes = { 3, 15, 13, 13, 15, 4, 15, 18, 5 };

        /// <summary>
        /// Entering C64 mode flips the personality to <see cref="C128Mode.C64"/>.
        /// </summary>
        [Test]
        public void EnterC64Mode_SwitchesPersonality()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null || !c128.C64ModeAvailable)
            {
                Assert.Ignore("C128 C64-mode ROM not found in the repository ROM library — GO64 test skipped.");
                return;
            }

            Assert.That(c128.Mode, Is.EqualTo(C128Mode.Native), "machine powers on in native mode");

            bool entered = c128.EnterC64Mode();

            Assert.That(entered, Is.True, "EnterC64Mode should succeed when a C64-mode ROM is present");
            Assert.That(c128.Mode, Is.EqualTo(C128Mode.C64), "machine is now in C64 mode");
        }

        /// <summary>
        /// In C64 mode with the standard 8502 port value ($37 = LORAM/HIRAM/CHAREN all
        /// high) the C64 banking is correct: C64 BASIC is visible at $A000, the C64
        /// KERNAL at $E000, and the I/O block is selected at $D000 — exactly as on a
        /// Commodore 64. This is the strong, deterministic D4 banking gate.
        /// </summary>
        [Test]
        public void C64Mode_DefaultPort_BanksLikeC64()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null || !c128.C64ModeAvailable)
            {
                Assert.Ignore("C128 C64-mode ROM not found in the repository ROM library — GO64 banking test skipped.");
                return;
            }

            c128.EnterC64Mode();

            // The 8502 reset leaves the on-chip port at its power-on value, which the
            // KERNAL would set to $37 (all three control lines high) → BASIC, KERNAL and
            // I/O all banked in. Drive $01 = $37 explicitly so the test does not depend
            // on the reset-default and reflects the standard running configuration.
            c128.Poke(0x0001, 0x37);

            // The C64 KERNAL reset vector at $FFFC/$FFFD points into the C64 KERNAL ROM.
            // It must NOT be the all-RAM value (0/0); a genuine C64 KERNAL has a non-zero
            // reset vector that points back into the $E000-$FFFF ROM.
            int resetVector = c128.Peek(0xFFFC) | (c128.Peek(0xFFFD) << 8);
            Assert.That(resetVector, Is.GreaterThanOrEqualTo(0xE000),
                "the C64 KERNAL reset vector at $FFFC should point into the C64 KERNAL ROM ($E000-$FFFF)");

            // BASIC at $A000: a genuine C64 BASIC ROM starts with the cold/warm start
            // vectors; byte $A000 is the low byte of the BASIC cold-start vector and is
            // not the RAM fill value. We only assert the region is ROM (not flat RAM) by
            // checking the well-known "CBMBASIC" signature that sits at $A004.
            byte[] cbmBasic = { 0x43, 0x42, 0x4D, 0x42, 0x41, 0x53, 0x49, 0x43 }; // "CBMBASIC"
            bool basicSignature = true;
            for (int i = 0; i < cbmBasic.Length; i++)
            {
                if (c128.Peek((uint)(0xA004 + i)) != cbmBasic[i])
                {
                    basicSignature = false;
                    break;
                }
            }
            Assert.That(basicSignature, Is.True,
                "C64 BASIC ROM should be visible at $A000 (the \"CBMBASIC\" signature at $A004)");

            // I/O at $D000: with CHAREN high the VIC-II is banked in at $D000-$DFFF.
            Assert.That(c128.IoMode, Is.EqualTo(C128IoMode.Io),
                "with $01 = $37 the $D000-$DFFF window is the I/O block, as on a C64");

            // CHAREN low ($01 = $33) banks the character ROM into $D000-$DFFF.
            c128.Poke(0x0001, 0x33);
            Assert.That(c128.IoMode, Is.EqualTo(C128IoMode.CharGen),
                "clearing CHAREN ($01 = $33) banks the character ROM into $D000-$DFFF");

            // LORAM + HIRAM low ($01 = $30) banks RAM over the I/O / ROM windows.
            c128.Poke(0x0001, 0x30);
            Assert.That(c128.IoMode, Is.EqualTo(C128IoMode.Ram),
                "clearing LORAM+HIRAM ($01 = $30) banks RAM into $D000-$DFFF");

            // With BASIC no longer forced, $A000-$BFFF is RAM. Prove it: write a marker
            // through the bus (the C64 BASIC overlay is read-only, so a write lands in
            // the DRAM underneath) and read it back — a ROM would not change.
            c128.Poke(0xA004, 0x5A);
            Assert.That(c128.Peek(0xA004), Is.EqualTo(0x5A),
                "with LORAM+HIRAM low the $A000 window is writable RAM, not the BASIC ROM");
        }

        /// <summary>
        /// Full GO64 boot: switch to C64 mode and run; the real C64-mode KERNAL prints
        /// the "COMMODORE 64 BASIC V2" banner into screen RAM at $0400 — the D4 gate.
        /// </summary>
        [Test]
        public void C64Mode_RealRoms_PrintsC64Banner()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null || !c128.C64ModeAvailable)
            {
                Assert.Ignore("C128 C64-mode ROM not found in the repository ROM library — GO64 boot test skipped.");
                return;
            }

            c128.EnterC64Mode();

            // Run enough cycles for the C64 RESET → RAMTAS → IOINIT → CINT → BASIC cold
            // start, exactly as the C64 boot test does.
            for (int batch = 0; batch < 60; batch++)
            {
                c128.Run(100_000);
                if (C128TestSupport.ScreenContains(c128, C64ScreenBase, CommodoreScreenCodes))
                {
                    Assert.Pass("C64-mode KERNAL printed the COMMODORE 64 BASIC V2 banner into screen RAM.");
                    return;
                }
            }

            Assert.That(C128TestSupport.ScreenContains(c128, C64ScreenBase, CommodoreScreenCodes), Is.True,
                "the C64-mode KERNAL should have printed COMMODORE 64 BASIC V2 into screen RAM at $0400");
        }

        [Test]
        public void C64Mode_IsInteractive_TakesInterruptsAndAcceptsKeys()
        {
            // Regression for "after go64 it starts commodore64, but no blinking cursor, no
            // keypress is read (all keys ignored). assuming its hanging/crashed" (2026-09-04).
            //
            // It was never hanging: the CPU sat in the KERNAL's wait-for-a-key loop at
            // $E5CD/$E5D1, which is where a healthy C64 waits at READY. The 60 Hz IRQ simply
            // never arrived, and the cursor blink AND the keyboard scan both live in that
            // handler — one cause, both symptoms.
            //
            // Cause: IRQ is a WIRED-OR, but CIA 1 and the VIC each called the CPU's clear
            // directly, so whichever reported "not asserted" last wiped the other's still-
            // pending interrupt. C128Machine.SetIrqSource now ORs the sources.
            //
            // Banner tests cannot catch this — the banner is printed before any of it matters.
            // Interactivity has to be asserted directly.
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null) { Assert.Ignore("C128 ROMs not present"); return; }

            c128.Reset();
            for (int i = 0; i < 200; i++) c128.Run(20_000);
            Assert.That(c128.EnterC64Mode(), Is.True, "C64-mode ROM must be present for this test");
            for (int i = 0; i < 120; i++) c128.Run(20_000);

            // The jiffy clock at $A0-$A2 is incremented BY the 60 Hz IRQ handler. Frozen means
            // the interrupt is not being delivered, however healthy the screen looks.
            uint Jiffy() => (uint)((c128.Peek(0xA0) << 16) | (c128.Peek(0xA1) << 8) | c128.Peek(0xA2));
            uint before = Jiffy();
            for (int i = 0; i < 40; i++) c128.Run(20_000);
            uint after = Jiffy();

            Assert.That(after, Is.Not.EqualTo(before),
                "the C64-mode jiffy clock must advance — it is incremented by the 60 Hz IRQ "
                + "handler, so a frozen value means the interrupt never reaches the CPU (no "
                + "cursor blink, no keyboard)");

            // And the symptom the user actually reported: keys must reach the screen.
            for (int i = 0; i < 5; i++)
            {
                ((RetroCore.Machines.Base.IMatrixKeyboardMachine)c128)
                    .QueueChar("PRINT"[i]);
            }
            for (int i = 0; i < 600 && c128.Keyboard.QueuedCount > 0; i++) c128.Run(8_000);
            for (int i = 0; i < 40; i++) c128.Run(20_000);

            byte[] print = { 0x10, 0x12, 0x09, 0x0E, 0x14 };   // P R I N T in screen codes
            Assert.That(C128TestSupport.ScreenContains(c128, C64ScreenBase, print), Is.True,
                "a key typed after GO64 must be scanned by the IRQ handler and echoed to the "
                + "C64 screen");
        }
    }
}
