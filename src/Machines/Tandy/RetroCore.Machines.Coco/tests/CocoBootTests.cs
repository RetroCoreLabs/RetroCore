//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Phase 1 boot tests for the VDG-based Color Computers (CoCo 1 / CoCo 2).
    /// </summary>
    /// <remarks>
    /// The real Color BASIC ROM is copyrighted and user-supplied, so the
    /// real-ROM boot test is <c>Ignore</c>d when no ROM is present. The
    /// construction / metadata / keyboard tests cover the non-boot wiring even
    /// without a ROM.
    /// </remarks>
    [TestFixture]
    [Category("Coco")]
    [Category("Boot")]
    public class CocoBootTests
    {
        // ── ROM-independent: construction + catalogue metadata ───────────────

        [Test]
        public void Coco1_Constructs_WithoutThrowing()
        {
            Coco1Machine machine = new Coco1Machine();
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu6809, Is.Not.Null);
            Assert.That(machine.Vdg, Is.Not.Null);
            Assert.That(machine.Keyboard, Is.Not.Null);
        }

        [Test]
        public void Coco2_Constructs_WithoutThrowing()
        {
            Coco2Machine machine = new Coco2Machine();
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Vdg, Is.Not.Null);
        }

        [Test]
        public void MachineAttributes_HaveCocoCatalogueFields()
        {
            Assert.That(new Coco1Machine().GetDescription()!.Id, Is.EqualTo("coco1"));
            Assert.That(new Coco2Machine().GetDescription()!.Id, Is.EqualTo("coco2"));
            Assert.That(new Coco1Machine().GetDescription()!.Family, Is.EqualTo("MC6809"));
        }

        [Test]
        public void Keyboard_HasCocoMatrixPopulated()
        {
            Coco2Machine machine = new Coco2Machine();
            Assert.That(machine.Keyboard.Columns, Is.EqualTo(8));
            Assert.That(machine.Keyboard.Rows, Is.EqualTo(7));
            Assert.That(machine.Keyboard.Keys.Count, Is.GreaterThan(50),
                "CoCo matrix has 53 key cells (excluding SHIFT's aliased double).");
        }

        // ── Real-ROM boot (Ignored until the user supplies a Color BASIC ROM) ─

        [Test]
        public void RealRom_BootsToRenderedScreen()
        {
            Coco2Machine machine = new Coco2Machine();
            if (machine.HasMissingRequiredRoms)
            {
                Assert.Ignore("Color BASIC ROM not present — drop bas13.rom (8 KB) " +
                              "into the Coco machine-home ROMs folder to enable this boot test.");
            }

            // Cold-start so the ROM takes its power-on path, then run to the
            // sign-on banner + OK prompt.
            machine.ColdReset();
            machine.Run(maxInstructions: 3_000_000);

            uint[]? fb = machine.Vdg.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);
            Assert.That(DistinctColorCount(fb!), Is.GreaterThan(1),
                "Color BASIC should render its sign-on banner + OK prompt (non-uniform framebuffer).");
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>Count distinct ARGB values in a framebuffer (capped scan for speed).</summary>
        private static int DistinctColorCount(uint[] framebuffer)
        {
            System.Collections.Generic.HashSet<uint> colors = new System.Collections.Generic.HashSet<uint>();
            for (int i = 0; i < framebuffer.Length; i++)
            {
                colors.Add(framebuffer[i]);
                if (colors.Count > 8) break; // enough to prove non-uniformity
            }
            return colors.Count;
        }
    }
}
