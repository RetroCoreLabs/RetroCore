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
    /// Verifies the Dragon machine forwards PIA1 Port B's VDG mode pins to the
    /// MC6847 in the bit layout the VDG decoder expects.
    /// </summary>
    /// <remarks>
    /// PIA1-PB bits 7-3 carry ¬A/G, GM2, GM1, GM0/¬INT-EXT and CSS. The VDG
    /// decoder expects them right-justified (¬A/G = bit4 ... CSS = bit0), so the
    /// machine must shift the byte down by 3 before calling
    /// <c>UpdateFromPia</c>. A regression where the bits were passed in place made
    /// the decoder read GM0 as ¬A/G — so a game switching into a PMODE graphics
    /// screen was drawn as alphanumeric/semigraphics garbage. The probe uses
    /// PB = 0xE0 (¬A/G=1, GM=110 → CG6/PMODE3, GM0 deliberately 0): the buggy
    /// in-place path read bit4=0 and stayed in alphanumeric mode.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    [Category("VDG")]
    public class Dragon64VdgModeWiringTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        private const uint RGB = 0x00FFFFFFu;
        private const uint GREEN = 0x1BFF00;
        private const uint YELLOW = 0xFFFF1F;
        private const uint BLUE = 0x3C12FF;
        private const uint RED = 0xB9003C;

        private static void WritePiaPortB(Dragon64Machine m, byte value)
        {
            // MC6821 sequence to put a value on PB data lines: select DDR, set all
            // outputs, select the peripheral register, then write the data.
            m.Bus.WriteMemory(0xFF23, 0x00); // CRB → DDR select
            m.Bus.WriteMemory(0xFF22, 0xFF); // DDRB = all outputs
            m.Bus.WriteMemory(0xFF23, 0x04); // CRB → peripheral register
            m.Bus.WriteMemory(0xFF22, value);
        }

        [Test]
        public void Pia1PortB_GraphicsMode_RendersGraphicsNotAlpha()
        {
            Dragon64Machine machine = new Dragon64Machine();

            // PB = 0xE0: ¬A/G=1 (bit7), GM2=1 (bit6), GM1=1 (bit5), GM0=0 (bit4),
            // CSS=0 (bit3) → colour-graphics CG6 (PMODE 3), 2 bits/pixel.
            WritePiaPortB(machine, 0xE0);

            // Fill the VDG display region (SAM default base $0400) with the 2bpp
            // pattern 0x1B = 00 01 10 11 → green / yellow / blue / red.
            for (uint a = 0x0400; a < 0x2000; a++) machine.Bus.WriteMemory(a, 0x1B);

            // Render a frame by ticking the VDG directly (do NOT run the CPU — it
            // would overwrite the PIA/VRAM setup with boot-ROM activity).
            for (int i = 0; i < 25_000; i++) machine.Vdg.Tick(1);

            uint[] fb = machine.Vdg.DisplayMemory;
            uint p0 = fb[0] & RGB;        // element 0 (bits 00)
            uint p2 = fb[2] & RGB;        // element 1 (bits 01) — 2px wide in CG6
            uint p4 = fb[4] & RGB;        // element 2 (bits 10)
            uint p6 = fb[6] & RGB;        // element 3 (bits 11)

            Assert.That(p0, Is.EqualTo(GREEN), "CG6 bits 00 → green (proves ¬A/G reached the VDG as graphics).");
            Assert.That(p2, Is.EqualTo(YELLOW), "CG6 bits 01 → yellow.");
            Assert.That(p4, Is.EqualTo(BLUE), "CG6 bits 10 → blue.");
            Assert.That(p6, Is.EqualTo(RED), "CG6 bits 11 → red.");
        }
    }
}
