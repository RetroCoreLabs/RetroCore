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
    /// Phase 4 boot tests for <see cref="Coco3Machine"/> — the GIME-based CoCo 3.
    /// The real-ROM boot test is <c>Ignore</c>d when <c>coco3.rom</c> is absent.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("Coco3")]
    [Category("Boot")]
    public class Coco3BootTests
    {
        [Test]
        public void Constructs_WithGimeAndPias()
        {
            Coco3Machine machine = new Coco3Machine();
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu6809, Is.Not.Null);
            Assert.That(machine.Gime, Is.Not.Null);
            Assert.That(machine.Gime.Ram.Length, Is.EqualTo(512 * 1024));
        }

        [Test]
        public void MachineAttribute_IsCoco3()
        {
            MachineAttribute? desc = new Coco3Machine().GetDescription();
            Assert.That(desc, Is.Not.Null);
            Assert.That(desc!.Id, Is.EqualTo("coco3"));
            Assert.That(desc.Family, Is.EqualTo("MC6809"));
        }

        [Test]
        public void ResetVector_ResolvesIntoRom()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (32 KB) not present in the Coco ROMs folder.");

            machine.Reset();
            // The Super ECB reset vector must point into the ROM window ($8000+),
            // proving the vector overlay + ROM gating are wired.
            Assert.That(machine.Cpu6809.Registers.PC, Is.GreaterThanOrEqualTo(0x8000),
                "reset vector should land the CPU in the Super ECB ROM");
        }

        [Test]
        public void Boots_SuperExtendedColorBasic()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (32 KB) not present in the Coco ROMs folder.");

            machine.ColdReset();
            machine.Run(maxInstructions: 3_000_000);

            // The boot banner lands in the legacy 32x16 text page ($0400). Letters
            // are stored as ASCII, spaces as $60. (Verified live — reads
            // "EXTENDED COLOR BASIC ... COPR. 1982,1986 BY TANDY".)
            string screen = ReadTextScreen(machine);
            Assert.That(screen, Does.Contain("EXTENDED COLOR BASIC"),
                $"boot screen should show the Super ECB banner. Got:\n{screen}");
            Assert.That(screen, Does.Contain("BY TANDY"),
                "boot screen should show the Tandy copyright line.");

            uint pc = machine.Cpu6809.Registers.PC;
            Assert.That(pc, Is.GreaterThanOrEqualTo(0x8000),
                $"after boot the CPU should be in the ROM main loop, but PC=${pc:X4}");
        }

        [Test]
        public void ConfigureFromArgs_DiskRomOverride_SwapsCart()
        {
            // The CLI `machine.rom disk <hdblba.rom>` threads --rom:disk= through
            // ConfigureFromArgs. Without it the cart stays on Disk BASIC and a
            // NitrOS-9 boot fails ("DOS" reads an empty floppy → I/O error). This
            // locks the override actually re-applying to the GIME cart ROM.
            Coco3Machine machine = new Coco3Machine();
            string hdb = System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineRomsRoot("Coco"),
                "hdblba.rom");
            if (!System.IO.File.Exists(hdb))
                Assert.Ignore("hdblba.rom not present in the Coco ROMs folder.");

            byte[] expected = System.IO.File.ReadAllBytes(hdb);
            machine.ConfigureFromArgs(new[] { "--rom:disk=" + hdb });

            Assert.That(machine.Gime.CartRom, Is.EqualTo(expected),
                "the --rom:disk override must re-apply to the GIME cart ROM");
        }

        [Test]
        public void Boots_ToReadyPrompt()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (32 KB) not present in the Coco ROMs folder.");

            machine.ColdReset();
            machine.Run(maxInstructions: 6_000_000);

            // Reaching the "OK" READY prompt proves the full IRQ heartbeat works:
            // the VDG field-sync drives PIA0 CB1 → CPU IRQ → Super ECB's timing ISR,
            // which lets the boot finish instead of spinning in a wait-for-IRQ loop.
            string screen = ReadTextScreen(machine);
            Assert.That(screen, Does.Contain("OK"),
                $"boot should reach the BASIC READY prompt. Screen:\n{screen}");
        }

        [Test]
        public void Keyboard_TypedCommand_IsEchoedToActiveScreen()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom not present.");

            machine.ColdReset();
            machine.Run(maxInstructions: 2_000_000);

            // Type a command and verify it is ECHOED to the active text screen —
            // proves the full host -> matrix -> PIA0 -> BASIC keyboard path.
            machine.Keyboard.QueueText("DOS\r");
            machine.Run(maxInstructions: 6_000_000);

            string screen = ReadTextScreen(machine);
            Assert.That(screen, Does.Contain("DOS"),
                $"typed input should be echoed to the active screen. Screen:\n{screen}");
        }

        [Test]
        public void ActiveDisplay_CapsMatchFramebuffer()
        {
            // The SDL host (with [Machine] ScreenWidth/Height = 0) sizes its texture
            // from the active display's dynamic DisplayCapabilities. Those MUST equal
            // the framebuffer dimensions or the blit is misaligned (the black-screen
            // regression). ROM-independent — the display renders from construction.
            Coco3Machine machine = new Coco3Machine();
            RetroCore.Abstractions.Chips.IDisplayChip display =
                ((RetroCore.Machines.Base.IGraphicsMachine)machine).Display;

            uint[]? fb = display.GetDisplayBuffer(); // pull also refreshes the caps
            Assert.That(fb, Is.Not.Null, "the active display must expose a framebuffer");
            RetroCore.Abstractions.Chips.DisplayCapabilities caps = display.Capabilities;
            Assert.That(caps.Width * caps.Height, Is.EqualTo(fb!.Length),
                $"active display {caps.Width}x{caps.Height} must match its framebuffer ({fb.Length} px)");
        }

        [Test]
        public void LegacyVideo_RendersBannerToFramebuffer()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (32 KB) not present in the Coco ROMs folder.");

            machine.ColdReset();
            machine.Run(maxInstructions: 3_000_000);

            // The VDG (legacy CoCo-compatible display) should render the boot
            // screen — a non-uniform framebuffer (green text background + glyph
            // pixels), proving the GIME-RAM → VDG → framebuffer path works.
            uint[]? fb = machine.Vdg.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null, "VDG must expose a framebuffer");

            System.Collections.Generic.HashSet<uint> colors = new System.Collections.Generic.HashSet<uint>();
            for (int i = 0; i < fb!.Length && colors.Count <= 4; i++)
                colors.Add(fb[i]);
            Assert.That(colors.Count, Is.GreaterThan(1),
                "the rendered boot screen should contain more than one colour");
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// Decode the legacy 32x16 text page (CPU $0400-$05FF) to a string:
        /// space is screen code $60; uppercase letters and punctuation are
        /// stored as ASCII; other codes render as '.'.
        /// </summary>
        private static string ReadTextScreen(Coco3Machine machine)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(512);
            for (int i = 0; i < 512; i++)
            {
                byte b = machine.Gime.ReadCpu((ushort)(0x0400 + i));
                char c = b == 0x60 ? ' ' : (b >= 0x20 && b < 0x60 ? (char)b : '.');
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
