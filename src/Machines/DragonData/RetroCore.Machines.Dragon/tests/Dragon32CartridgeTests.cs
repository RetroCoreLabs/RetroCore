//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Dragon.Cartridge;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Tests for the passive cartridge slot pipeline — <see cref="DragonCartridgeFactory"/>
    /// sniffing, <see cref="RomCartridge"/> installation into the canonical
    /// <c>SystemBus</c>, and the <c>cart</c> storage slot mount / unmount
    /// round-trip on <see cref="Dragon32Machine"/>.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cartridge")]
    public class Dragon32CartridgeTests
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
        public void Factory_PassiveRom_ReturnsRomCartridge_AtC000()
        {
            byte[] rom = { 0x7E, 0xC1, 0x23 }; // "JMP $C123" — representative cart entry
            IExpansionCard card = DragonCartridgeFactory.Identify(rom, "Game.rom");

            Assert.That(card, Is.InstanceOf<RomCartridge>());
            RomCartridge rc = (RomCartridge)card;
            Assert.That(rc.StartAddress, Is.EqualTo(DragonCartridgeFactory.CartBaseAddress));
            Assert.That(rc.EndAddress, Is.EqualTo(DragonCartridgeFactory.CartBaseAddress + 2));
        }

        [Test]
        public void MountCart_InstallsOverlay_VisibleAtCartBase()
        {
            Dragon32Machine machine = new Dragon32Machine();

            // 16-byte "cart" whose first byte is 0xCC (sentinel)
            byte[] rom = new byte[16];
            rom[0] = 0xCC;
            MemoryStream ms = new MemoryStream(rom);

            bool mounted = machine.Storage.Mount("cart", unit: 0, image: ms, name: "Test.rom", readOnly: true);

            Assert.That(mounted, Is.True);
            Assert.That(machine.InstalledCartridge, Is.Not.Null);
            Assert.That(machine.Bus.ReadMemory(DragonCartridgeFactory.CartBaseAddress), Is.EqualTo(0xCC),
                "Cart overlay must be live at $C000 after mount — factory → RomCartridge → bus.InstallOverlay(enabled=true) round-trip.");
        }

        [Test]
        public void UnmountCart_DisablesOverlay_CartBaseFallsThroughToRam()
        {
            Dragon32Machine machine = new Dragon32Machine();

            byte[] rom = new byte[4];
            rom[0] = 0xCC;
            MemoryStream ms = new MemoryStream(rom);
            machine.Storage.Mount("cart", unit: 0, image: ms, name: "Test.rom", readOnly: true);
            Assert.That(machine.Bus.ReadMemory(DragonCartridgeFactory.CartBaseAddress), Is.EqualTo(0xCC));

            bool unmounted = machine.Storage.Unmount("cart", unit: 0);

            Assert.That(unmounted, Is.True);
            Assert.That(machine.InstalledCartridge, Is.Null);
            // With the overlay disabled, the cart window reads from whatever
            // mapping answers there — RAM is only installed at $0000-$7FFF, so
            // $C000 returns 0xFF (bus default for unmapped reads) or 0x00
            // depending on the mapper. Just assert it is no longer the sentinel.
            Assert.That(machine.Bus.ReadMemory(DragonCartridgeFactory.CartBaseAddress), Is.Not.EqualTo(0xCC),
                "After unmount, the cart overlay must be disabled so $C000 no longer returns cart data.");
        }

        [Test]
        public void MountingSecondCart_UninstallsFirst_InstallsSecond()
        {
            Dragon32Machine machine = new Dragon32Machine();

            byte[] rom1 = new byte[4]; rom1[0] = 0x11;
            byte[] rom2 = new byte[4]; rom2[0] = 0x22;

            machine.Storage.Mount("cart", 0, new MemoryStream(rom1), "A.rom", true);
            Assert.That(machine.Bus.ReadMemory(DragonCartridgeFactory.CartBaseAddress), Is.EqualTo(0x11));

            machine.Storage.Mount("cart", 0, new MemoryStream(rom2), "B.rom", true);
            Assert.That(machine.Bus.ReadMemory(DragonCartridgeFactory.CartBaseAddress), Is.EqualTo(0x22),
                "Second mount must supersede the first — cart slot holds at most one image.");
        }

        [Test]
        public void Factory_RejectsEmptyData()
        {
            Assert.Throws<System.ArgumentException>(() => DragonCartridgeFactory.Identify(new byte[0], "empty.rom"));
        }
    }
}
