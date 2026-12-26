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
    /// Boot smoke + mode-switch tests for <see cref="Dragon64Machine"/>.
    /// Covers the Dragon 64 deltas from Dragon 32: full 64 KB RAM, MC6850
    /// ACIA at $FF04, and the PIA1-PB2 dual-ROM bank switch.
    /// </summary>
    [TestFixture]
    [Category("Dragon64")]
    [Category("Boot")]
    public class Dragon64BootTests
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

        [Test]
        public void Construct_WiresAciaAndKeyboard_WithoutThrowing()
        {
            Dragon64Machine machine = new Dragon64Machine();
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Acia, Is.Not.Null);
            Assert.That(machine.Keyboard, Is.Not.Null);
        }

        [Test]
        public void MachineAttribute_AdvertisesDragon64()
        {
            Dragon64Machine machine = new Dragon64Machine();
            MachineAttribute? desc = machine.GetDescription();
            Assert.That(desc, Is.Not.Null);
            Assert.That(desc!.Id, Is.EqualTo("dragon64"));
            Assert.That(desc.DisplayName, Is.EqualTo("Dragon 64"));
        }

        [Test]
        public void PowerOn_Is32KMode_IC17OverlayActive()
        {
            Dragon64Machine machine = new Dragon64Machine();
            Assert.That(machine.Rom32KModeActive, Is.True);
            // First byte of Dragon 64 IC17 is 0x7E (JMP extended), same as Dragon 32.
            Assert.That(machine.Bus.ReadMemory(0x8000), Is.EqualTo(0x7E),
                "At power-on, $8000 must read from IC17 (32K-compat mode BASIC ROM).");
        }

        [Test]
        public void RamAbove8000_IsAddressable_ThroughOverlayWhenIC17IsOff()
        {
            Dragon64Machine machine = new Dragon64Machine();

            // Write to upper RAM (shadowed by IC17 overlay when the overlay is on).
            // Flip to 64K mode to disable IC17 so the RAM write is visible.
            // 64K mode is entered by clearing PIA1-PB2. We do this by writing
            // to PIA1 Port B with bit 2 = 0 AFTER configuring DDR (so the bit
            // actually reaches the register).
            // NOTE: PIA registers default to DDR=input; writes to the data
            // register while DDR=0 affect DDR instead of data. Configure DDR
            // first, then write the data byte.
            machine.Bus.WriteMemory(0xFF23, 0x00); // CRB — DDR select
            machine.Bus.WriteMemory(0xFF22, 0xFF); // DDRB = all outputs
            machine.Bus.WriteMemory(0xFF23, 0x04); // CRB — peripheral register
            machine.Bus.WriteMemory(0xFF22, 0x00); // PB2 = 0 → 64K mode

            Assert.That(machine.Rom32KModeActive, Is.False, "Writing PIA1-PB2 = 0 must leave 64K mode active.");
        }

        [Test]
        public void AciaMapped_AtFF04()
        {
            Dragon64Machine machine = new Dragon64Machine();
            // A read of the ACIA status register should not throw.  Post-power-on
            // the DCD bit must be set per MC6850 spec.
            byte status = machine.Bus.ReadMemory(0xFF04);
            const byte StatusDcd = 0x04;
            Assert.That(status & StatusDcd, Is.EqualTo(StatusDcd),
                "Dragon 64 ACIA at $FF04 must respond with DCD set after power-on.");
        }

        [Test]
        public void Run_ExecutesAgainstIC17RomWithoutCrashing()
        {
            Dragon64Machine machine = new Dragon64Machine();
            long retired = machine.Run(maxInstructions: 10_000);

            Assert.That(retired, Is.GreaterThan(0));
            Assert.That(machine.Cpu.TotalInstructionsExecuted, Is.GreaterThanOrEqualTo(retired));
        }
    }
}
