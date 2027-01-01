//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Machines.Dragon.Cartridge;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Regression tests for the MC6883 SAM "all-RAM" (TY=1) memory map on the
    /// Dragon 64.
    /// </summary>
    /// <remarks>
    /// On the SAM, the TY (map-type) bit at $FFDE (clear) / $FFDF (set) selects
    /// between the normal ROM/RAM map (TY=0) and the all-RAM map (TY=1). In the
    /// all-RAM map every CPU read of $0000-$FEFF selects DRAM — the BASIC code
    /// ROMs (IC17 $8000-$BFFF, IC18 $C000-$FEFF) AND the cartridge ROM
    /// ($C000-$DFFF) all disappear so the full address space below the I/O page
    /// is RAM. NitrOS-9 relies on this: it sets TY=1 and runs its kernel from
    /// RAM at $C000-$FEFF.
    ///
    /// These tests drive the real path (a write to $FFDE/$FFDF reaches the SAM,
    /// which fires its register-update event, which the machine turns into
    /// overlay enable/disable on the canonical SystemBus) and assert through
    /// <see cref="Dragon32Machine.Bus"/> reads — exactly what the CPU sees.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    [Category("SAM")]
    public class Dragon64SamAllRamMappingTests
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

        // SAM TY (map-type) strobe addresses: even = clear (TY=0, normal map),
        // odd = set (TY=1, all-RAM map). The written value is irrelevant — the
        // SAM decodes the ADDRESS, not the data.
        private const uint SamTyClear = 0xFFDE;   // TY=0 — normal ROM/RAM map
        private const uint SamTySet = 0xFFDF;     // TY=1 — all-RAM map

        private const uint CartBase = 0xC000;     // DragonDOS cart ROM window ($C000-$DFFF)
        private const uint Ic17Base = 0x8000;     // IC17 BASIC ROM window ($8000-$BFFF, 32K-compat)

        /// <summary>
        /// Build a recognisable 8 KB DragonDOS image. <c>[0] = 0x7E</c> (JMP) plus
        /// the "DragonDOS" filename makes the cartridge factory install a
        /// <see cref="DragonDosCartridge"/> (ROM overlay at $C000-$DFFF).
        /// </summary>
        private static byte[] MakeDragonDosRom()
        {
            byte[] rom = new byte[8 * 1024];
            rom[0] = 0x7E;        // distinctive marker at $C000
            return rom;
        }

        private static Dragon64Machine NewMachineWithDragonDos(out byte cartFirstByte)
        {
            Dragon64Machine machine = new Dragon64Machine();
            byte[] rom = MakeDragonDosRom();
            cartFirstByte = rom[0];
            bool mounted = machine.Storage.Mount("cart", unit: 0, image: new MemoryStream(rom),
                name: "DragonDOS.rom", readOnly: true);
            Assert.That(mounted, Is.True, "DragonDOS cart must mount.");
            Assert.That(machine.InstalledCartridge, Is.InstanceOf<DragonDosCartridge>(),
                "Cart factory must install a DragonDosCartridge.");
            return machine;
        }

        // ── The fix: cart ROM must vanish in all-RAM mode ───────────────────

        /// <summary>
        /// A write to port B of PIA 1, which also chooses the BASIC ROM, leaves an interrupt that waits at CB1 alone:
        /// only a read of the port clears its flag (MC6821 data sheet, control register bit 7).
        /// </summary>
        [Test]
        public void WriteToTheRomSwitch_KeepsAWaitingInterrupt()
        {
            Dragon64Machine machine = new Dragon64Machine();
            ISystemBus bus = machine.Bus;
            MC6821PIA? pia = null;
            IReadOnlyList<IMemoryDevice> devices = bus.GetMemoryDevices();
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is MC6821PIA found && found.StartAddress == 0xFF20) pia = found;
            }

            bus.WriteMemory(0xFF23, 0x00);
            bus.WriteMemory(0xFF22, 0xFC);     // PB2 to PB7 are outputs
            bus.WriteMemory(0xFF23, 0x04);
            pia!.SetControlLine(ControlPin.CB1, SignalEdge.LOW_HIGH);
            pia!.SetControlLine(ControlPin.CB1, SignalEdge.HIGH_LOW);
            Assert.That(bus.ReadMemory(0xFF23) & 0x80, Is.EqualTo(0x80), "the interrupt waits");
            bus.WriteMemory(0xFF22, 0x04);
            bus.WriteMemory(0xFF22, 0x00);
            Assert.That(bus.ReadMemory(0xFF23) & 0x80, Is.EqualTo(0x80), "and waits still");
            _ = bus.ReadMemory(0xFF22);
            Assert.That(bus.ReadMemory(0xFF23) & 0x80, Is.Zero, "a read takes it");
        }

        [Test]
        public void AllRam_TY1_DisablesCartRom_C000ReadsRam()
        {
            Dragon64Machine machine = NewMachineWithDragonDos(out byte cartFirstByte);

            // Lay a RAM marker UNDER the cart ROM. Writes always fall through the
            // read-only overlay to the DRAM below it, so this writes RAM at $C000.
            const byte ramMarker = 0xA5;
            machine.Bus.WriteMemory(CartBase, ramMarker);

            // TY=0 (normal map): the cart ROM shadows the RAM → reads see the ROM.
            Assert.That(machine.Bus.ReadMemory(CartBase), Is.EqualTo(cartFirstByte),
                "With TY=0 the DragonDOS cart ROM must be visible at $C000.");

            // Switch to TY=1 (all-RAM). The cart ROM must disappear and the RAM
            // marker becomes visible — this is the bug the fix addresses.
            machine.Bus.WriteMemory(SamTySet, 0x00);
            Assert.That(machine.Bus.ReadMemory(CartBase), Is.EqualTo(ramMarker),
                "With TY=1 (all-RAM) the cart ROM must vanish so $C000 reads DRAM.");
        }

        [Test]
        public void AllRam_TY0_AfterTY1_ReenablesCartRom()
        {
            Dragon64Machine machine = NewMachineWithDragonDos(out byte cartFirstByte);
            machine.Bus.WriteMemory(CartBase, 0xA5);   // RAM under the cart

            // Round-trip: TY=1 (cart off) then back to TY=0 (cart on again).
            machine.Bus.WriteMemory(SamTySet, 0x00);
            Assert.That(machine.Bus.ReadMemory(CartBase), Is.EqualTo((byte)0xA5),
                "TY=1 must expose RAM at $C000.");

            machine.Bus.WriteMemory(SamTyClear, 0x00);
            Assert.That(machine.Bus.ReadMemory(CartBase), Is.EqualTo(cartFirstByte),
                "Returning to TY=0 must re-enable the DragonDOS cart ROM at $C000.");
        }

        // ── Pre-existing behaviour kept intact (regression guard) ────────────

        [Test]
        public void AllRam_TY1_DisablesIc17BasicRom_8000ReadsRam()
        {
            Dragon64Machine machine = new Dragon64Machine();

            // $8000 normally shows IC17 BASIC ROM (32K-compat is the reset map).
            byte romByte = machine.Bus.ReadMemory(Ic17Base);
            const byte ramMarker = 0x5A;
            machine.Bus.WriteMemory(Ic17Base, ramMarker);   // RAM under IC17

            Assert.That(machine.Bus.ReadMemory(Ic17Base), Is.EqualTo(romByte),
                "With TY=0 the IC17 BASIC ROM must be visible at $8000.");

            machine.Bus.WriteMemory(SamTySet, 0x00);        // TY=1 all-RAM
            Assert.That(machine.Bus.ReadMemory(Ic17Base), Is.EqualTo(ramMarker),
                "With TY=1 the IC17 BASIC ROM must vanish so $8000 reads DRAM.");
        }

        [Test]
        public void AllRam_NoCart_TySwitchIsSafe()
        {
            // Without a cartridge there is no "CartROM" overlay; toggling TY must
            // not throw and must still expose RAM at $C000 in all-RAM mode.
            Dragon64Machine machine = new Dragon64Machine();
            const byte ramMarker = 0x3C;
            machine.Bus.WriteMemory(CartBase, ramMarker);

            machine.Bus.WriteMemory(SamTySet, 0x00);
            Assert.That(machine.Bus.ReadMemory(CartBase), Is.EqualTo(ramMarker),
                "With no cart and TY=1, $C000 must read DRAM.");
        }
    }
}
