//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Dragon.Cartridge;
using RetroCore.Machines.Dragon.Floppy;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// Tests for the DragonDOS active cartridge pipeline — factory detection,
    /// <see cref="DragonDosCartridge"/> install (ROM overlay + WD2797
    /// controller + floppy slots), and floppy mount / unmount through the
    /// Dragon 32 machine's <c>cart</c> slot.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("DragonDOS")]
    public class DragonDosCartridgeTests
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
        public void Factory_RecognisesDragonDosByFilename()
        {
            byte[] rom = new byte[8 * 1024];
            rom[0] = 0x7E;
            IExpansionCard card = DragonCartridgeFactory.Identify(rom, "DRAGONDOS.rom");
            Assert.That(card, Is.InstanceOf<DragonDosCartridge>());
        }

        [Test]
        public void Factory_PassiveRom_FallsThrough_ForShortFiles()
        {
            // DragonDOS needs >= 8 KB and DOS/DDOS/DRAGONDOS in the name.
            byte[] rom = new byte[4 * 1024];
            rom[0] = 0x7E;
            IExpansionCard card = DragonCartridgeFactory.Identify(rom, "DRAGONDOS.rom"); // < 8 KB
            Assert.That(card, Is.InstanceOf<RomCartridge>());
        }

        [Test]
        public void Factory_ArbitraryGameRom_ReturnsRomCartridge()
        {
            byte[] rom = new byte[8 * 1024];
            IExpansionCard card = DragonCartridgeFactory.Identify(rom, "Adventure.rom");
            Assert.That(card, Is.InstanceOf<RomCartridge>());
        }

        [Test]
        public void DragonDosCart_InstallsRomAtC000_AndFdcAtFF40()
        {
            Dragon32Machine machine = new Dragon32Machine();
            // 16 KB of made-up bytes, first byte $7E (a JMP, as a DragonDOS ROM starts).
            // Force DragonDOS install via filename even though the bytes are not a DragonDOS ROM —
            // we're testing the cartridge install pipeline, not the BIOS itself.
            byte[] rom = new byte[16 * 1024];
            for (int i = 0; i < rom.Length; i++)
            {
                rom[i] = (byte)((i * 5 + 1) & 0xFF);
            }
            rom[0] = 0x7E;
            MemoryStream ms = new MemoryStream(rom);

            bool mounted = machine.Storage.Mount("cart", unit: 0, image: ms, name: "DragonDOS.rom", readOnly: true);

            Assert.That(mounted, Is.True);
            Assert.That(machine.InstalledCartridge, Is.InstanceOf<DragonDosCartridge>());

            // ROM overlay live at $C000 (DragonDOS BIOS).
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(rom[0]));

            // WD2797 controller installed at $FF40 — a read should go through
            // the controller rather than returning RAM default 0.
            // The WD2797 command/status register returns $FF when the drive
            // has no floppy, but after install it should NOT equal 0.
            byte cmd = machine.Bus.ReadMemory(0xFF40);
            Assert.That(cmd, Is.Not.EqualTo(0),
                "After DragonDOS install, $FF40 must go through the WD2797 FDC (returning non-zero status).");
        }

        [Test]
        public void DragonDosCart_AddsFloppyControllers_AfterInstall()
        {
            Dragon32Machine machine = new Dragon32Machine();
            byte[] rom = new byte[8 * 1024];
            rom[0] = 0x7E;
            machine.Storage.Mount("cart", 0, new MemoryStream(rom), "DragonDOS.rom", true);

            // The cart registers each WD2797 drive as its own single-unit block
            // controller (dragondos-floppy0..3) via AddController.
            for (byte d = 0; d < DragonDosFloppyController.MaxDrives; d++)
            {
                string id = DragonDosCartridge.FloppySlotId + d.ToString();
                Assert.That(machine.GetController(id), Is.Not.Null,
                    $"DragonDOS cart must register block controller '{id}' on install.");
            }
        }

        [Test]
        public void DragonDosCart_Uninstall_DisablesOverlay()
        {
            Dragon32Machine machine = new Dragon32Machine();
            byte[] rom = new byte[8 * 1024];
            rom[0] = 0x7E;
            machine.Storage.Mount("cart", 0, new MemoryStream(rom), "DragonDOS.rom", true);
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(rom[0]));

            bool unmounted = machine.Storage.Unmount("cart", 0);

            Assert.That(unmounted, Is.True);
            // v1 carts (RequiresReset = true) leave block controllers registered
            // for the bus lifetime; Uninstall disables the ROM overlay so $C000
            // no longer reads the cart ROM.
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.Not.EqualTo(rom[0]),
                "Uninstall must disable the DragonDOS ROM overlay.");
        }

        [Test]
        public void DragonDosFdc_ControlRegister_DriveSelectBitsStick()
        {
            DragonDosFloppyController fdc = new DragonDosFloppyController();

            // Control register at offset 8 ($FF48 relative to $FF40 base).
            // Drive select = 2, motor on, NMI enabled.
            const byte ctl = 0x02 | 0x04 | 0x20;
            fdc.WriteByte(0xFF48, ctl);

            Assert.That(fdc.SelectedDrive, Is.EqualTo(2));
            Assert.That(fdc.MotorEnabled, Is.True);
            Assert.That(fdc.NmiEnabled, Is.True);
            Assert.That(fdc.ReadByte(0xFF48), Is.EqualTo(ctl),
                "Reading $FF48 must return the last value written.");
        }

        [Test]
        public void Describe_ReportsTheRomAndControllerItWires()
        {
            DragonDosCartridge card = new DragonDosCartridge(new byte[8 * 1024], "DragonDOS 1.0");

            CartridgeInfo? info = CartridgeInfo.FromCard(card, isBuiltIn: true);

            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Name, Is.EqualTo("DragonDOS 1.0"));
            Assert.That(info.IsBuiltIn, Is.True);
            Assert.That(info.GetDetail("Kind"), Is.EqualTo("DragonDOS disk controller"));
            Assert.That(info.GetDetail("ROM size"), Is.EqualTo("8 KB"));
            Assert.That(info.GetDetail("ROM at"), Is.EqualTo("$C000-$DFFF"));
            Assert.That(info.GetDetail("WD2797 at"), Is.EqualTo("$FF40-$FF48"));
            Assert.That(info.GetDetail("Drives"), Is.EqualTo(DragonDosFloppyController.MaxDrives.ToString()));
        }

        [Test]
        public void Describe_RomLongerThanTheWindowIsCutAtTheWindowEnd()
        {
            // The overlay never runs past $DFFF, and the details must show what is mapped.
            DragonDosCartridge card = new DragonDosCartridge(new byte[16 * 1024]);

            Assert.That(CartridgeInfo.FromCard(card, false)!.GetDetail("ROM at"), Is.EqualTo("$C000-$DFFF"));
        }
    }
}
