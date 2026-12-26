//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The CoCo 1/2 cartridge ROM slot at $C000-$FEFF (<c>--rom:cart=FILE</c>). No BASIC ROM is needed: the tests read
    /// the window through the bus.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    public class Coco12CartridgeSlotTests
    {
        private string _dir = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "coco12-cart-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_dir, recursive: true);
        }

        [Test]
        public void EmptySlot_ReadsAsUnmapped()
        {
            Coco2Machine machine = new Coco2Machine();

            Assert.That(machine.HasCartridgeRom, Is.False, "no cartridge until --rom:cart gives one");
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(0xFF));
            Assert.That(machine.Bus.ReadMemory(0xFEFF), Is.EqualTo(0xFF));
        }

        [Test]
        public void Rom8K_RepeatsThroughTheWindow()
        {
            byte[] rom = Pattern(0x2000);
            Coco2Machine machine = new Coco2Machine();

            machine.ConfigureFromArgs(new[] { "--rom:cart=" + Write("cart8.rom", rom) });

            Assert.That(machine.HasCartridgeRom, Is.True);
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(rom[0]));
            Assert.That(machine.Bus.ReadMemory(0xC001), Is.EqualTo(rom[1]));
            Assert.That(machine.Bus.ReadMemory(0xDFFF), Is.EqualTo(rom[0x1FFF]));
            // An 8 KB ROM has 13 address lines, so $E000 is $C000 again.
            Assert.That(machine.Bus.ReadMemory(0xE000), Is.EqualTo(rom[0]));
            Assert.That(machine.Bus.ReadMemory(0xFEFF), Is.EqualTo(rom[0x1EFF]));
        }

        [Test]
        public void Rom16K_FillsTheWindowOnce()
        {
            byte[] rom = Pattern(0x4000);
            Coco1Machine machine = new Coco1Machine();

            machine.ConfigureFromArgs(new[] { "--rom:cart=" + Write("cart16.rom", rom) });

            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(rom[0]));
            Assert.That(machine.Bus.ReadMemory(0xE000), Is.EqualTo(rom[0x2000]));
            Assert.That(machine.Bus.ReadMemory(0xFEFF), Is.EqualTo(rom[0x3EFF]));
        }

        [Test]
        public void SecondRom_ReplacesTheFirst()
        {
            byte[] first = Pattern(0x2000);
            byte[] second = new byte[0x2000];
            for (int i = 0; i < second.Length; i++) second[i] = (byte)~first[i];
            Coco2Machine machine = new Coco2Machine();

            machine.ConfigureFromArgs(new[] { "--rom:cart=" + Write("first.rom", first) });
            machine.ConfigureFromArgs(new[] { "--rom:cart=" + Write("second.rom", second) });

            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(second[0]));
            Assert.That(machine.Bus.ReadMemory(0xD234), Is.EqualTo(second[0x1234]));
        }

        [Test]
        public void WrongSizedFile_IsRefused()
        {
            Coco2Machine machine = new Coco2Machine();

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--rom:cart=" + Write("short.rom", new byte[100]) }));
            Assert.That(machine.HasCartridgeRom, Is.False);
        }

        [Test]
        public void OtherRomSlot_IsRefused()
        {
            Coco2Machine machine = new Coco2Machine();

            ArgumentException? e = Assert.Throws<ArgumentException>(
                () => machine.ConfigureFromArgs(new[] { "--rom:basic=" + Write("basic.rom", new byte[0x2000]) }));
            Assert.That(e!.Message, Does.Contain("--rom:cart"));
        }

        private string Write(string name, byte[] data)
        {
            string path = Path.Combine(_dir, name);
            File.WriteAllBytes(path, data);
            return path;
        }

        // Every byte differs from its neighbours and from the byte 8 KB away, so a wrong offset shows.
        private static byte[] Pattern(int length)
        {
            byte[] rom = new byte[length];
            for (int i = 0; i < length; i++) rom[i] = (byte)(i * 7 + (i >> 8) + (i >> 13) * 0x55);
            return rom;
        }
    }
}
