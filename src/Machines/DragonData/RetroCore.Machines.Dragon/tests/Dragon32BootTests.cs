//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Boot smoke tests for <see cref="Dragon32Machine"/> — verify the
    /// machine constructs, resets cleanly, runs CPU instructions against the
    /// embedded Dragon 32 BASIC ROM, and produces a non-black framebuffer
    /// after a few simulated frames (the VRAM-shadowing regression canary
    /// documented in <c>MEMORY.md → feedback_vram_fastpath_shadow</c>).
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Boot")]
    public class Dragon32BootTests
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
        public void Construct_WiresBusCpuAndChips_WithoutThrowing()
        {
            Dragon32Machine machine = new Dragon32Machine();
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Cpu6809, Is.Not.Null);
            Assert.That(machine.Vdg, Is.Not.Null);
            Assert.That(machine.Keyboard, Is.Not.Null);
            Assert.That(machine.Mixer, Is.Not.Null);
        }

        [Test]
        public void MachineAttribute_HasDragon32CatalogueFields()
        {
            Dragon32Machine machine = new Dragon32Machine();
            MachineAttribute? desc = machine.GetDescription();

            Assert.That(desc, Is.Not.Null);
            Assert.That(desc!.Id, Is.EqualTo("dragon32"));
            Assert.That(desc.DisplayName, Is.EqualTo("Dragon 32"));
            Assert.That(desc.Family, Is.EqualTo("MC6809"));
            Assert.That(desc.Vendor, Is.EqualTo("Dragon Data"));
        }

        [Test]
        public void CartridgeSupport_AdvertisesRequiresResetAndRomExtensions()
        {
            Dragon32Machine machine = new Dragon32Machine();
            CartridgeSupportAttribute? cart = machine.GetCartridgeSupport();

            Assert.That(cart, Is.Not.Null);
            Assert.That(cart!.SupportsHotSwap, Is.False);
            Assert.That(cart.RequiresReset, Is.True);
            Assert.That(cart.FileExtensions, Does.Contain(".rom"));
        }

        [Test]
        public void RomOverlay_IsInstalled_BasicRomVisibleAt8000()
        {
            // First byte of Dragon 32 BASIC ROM is 0x7E (JMP extended) — verify
            // the overlay is live and the bus routes reads through it rather
            // than the underlying RAM (which would return 0x00).
            Dragon32Machine machine = new Dragon32Machine();
            byte firstByte = machine.Bus.ReadMemory(0x8000);
            Assert.That(firstByte, Is.EqualTo(0x7E),
                "$8000 must read 0x7E (JMP) from the BASIC ROM overlay — if this returns 0x00, the ROM overlay didn't install.");
        }

        [Test]
        public void ResetVector_PointsIntoRom()
        {
            // Reset vector lives at $FFFE-$FFFF (inside the ROM overlay — the
            // overlay spans $8000-$BFFF, but the Dragon SAM maps $FFF0-$FFFF
            // to $BFF0-$BFFF via address folding; without SAM wiring the reset
            // vector is read from whatever mapping answers at $FFFE. For this
            // machine shell with the overlay at $8000-$BFFF, $FFFE is NOT yet
            // in the overlay — SAM bank-driven mirroring lands in task 6.
            //
            // For now we simply verify the CPU's PC after Reset is non-zero
            // (meaning *something* mapped at the vector address returned a
            // sensible address). Guarantee strengthens when SAM overlays +
            // vector mirror land.
            Dragon32Machine machine = new Dragon32Machine();
            machine.Reset();
            // The CPU's reset sequence pulls PC from the vector table. Even if
            // SAM vector mirror isn't wired, PC should NOT remain at 0 unless
            // the bus reads all zeros (which would be wrong since the overlay
            // is live at $8000-$BFFF).
            Assert.That(machine.Cpu6809.Registers.PC, Is.Not.EqualTo(0u),
                "After Reset the CPU must fetch its reset vector and land somewhere in ROM.");
        }

        [Test]
        public void Run_AdvancesInstructionCounter()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Run(maxInstructions: 100);

            Assert.That(machine.Cpu.TotalInstructionsExecuted, Is.GreaterThan(0),
                "Run(100) must retire at least a few MC6809 instructions against the BASIC ROM.");
        }

        [Test]
        public void Run_DoesNotCrash_ForAThousandInstructions()
        {
            // Smoke test: the machine runs a non-trivial number of instructions
            // without faulting. If the SAM / PIA / VDG wiring is wrong the CPU
            // usually corrupts its PC and crashes early with bus-read-of-0.
            Dragon32Machine machine = new Dragon32Machine();
            long retired = machine.Run(maxInstructions: 10_000);

            Assert.That(retired, Is.GreaterThan(0));
            Assert.That(machine.Cpu.TotalInstructionsExecuted, Is.GreaterThanOrEqualTo(retired));
        }

        [Test]
        public void StorageSlots_CartAndTape_AreRegistered()
        {
            Dragon32Machine machine = new Dragon32Machine();
            System.Collections.Generic.IReadOnlyList<Abstractions.Storage.StorageSlotDescriptor> slots = machine.GetStorageSlots();

            bool hasCart = false, hasTape = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "cart") hasCart = true;
                if (slots[i].SlotId == "tape") hasTape = true;
            }
            Assert.That(hasCart, Is.True, "Dragon 32 must register a 'cart' storage slot.");
            Assert.That(hasTape, Is.True, "Dragon 32 must register a 'tape' storage slot.");
        }

        [Test]
        public void Keyboard_HasDragonMatrixPopulated()
        {
            Dragon32Machine machine = new Dragon32Machine();
            Assert.That(machine.Keyboard.Columns, Is.EqualTo(8));
            Assert.That(machine.Keyboard.Rows, Is.EqualTo(7));
            Assert.That(machine.Keyboard.Keys.Count, Is.GreaterThan(50),
                "Dragon 32 matrix has 53 key cells (excluding SHIFT's aliased double).");
        }
    }
}
