//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The --cart=mooh command-line option, and the Dragon 64 without it staying the machine it was.
    /// </summary>
    [TestFixture]
    [Category("Dragon64")]
    [Category("MOOH")]
    public class Dragon64MoohOptionTests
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

        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-mooh-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, recursive: true);
        }

        private string MakeFile(string name, int size, byte fill)
        {
            string path = Path.Combine(_folder, name);
            byte[] data = new byte[size];
            Array.Fill(data, fill);
            File.WriteAllBytes(path, data);
            return path;
        }

        [Test]
        public void Default_NoMooh_Nx32InFront_NothingAtFF6CorFFA0()
        {
            Dragon64Machine machine = new Dragon64Machine();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(machine.Mooh, Is.Null);

            // Nothing answers at the MOOH addresses: they read as the unmapped bus, before and after a write.
            byte ff6c = bus.ReadMemory(0xFF6C);
            byte ffa0 = bus.ReadMemory(0xFFA0);
            bus.WriteMemory(0xFF6F, 0x0E);
            bus.WriteMemory(0xFFA0, 0x05);
            bus.WriteMemory(0xFF90, 0x40);
            Assert.That(bus.ReadMemory(0xFF6F), Is.EqualTo(ff6c));
            Assert.That(bus.ReadMemory(0xFFA0), Is.EqualTo(ffa0));

            // The NX32 window is still the expansion in front of the bus.
            bus.WriteMemory(0xFFBF, 0x03);
            bus.WriteMemory(0x8000, 0x5A);
            Assert.That(machine.Nx32.SelectedBank, Is.EqualTo(3));
            Assert.That(machine.Nx32.Memory[3 * 0x8000], Is.EqualTo(0x5A));

            // No SD slot on the plain machine.
            IReadOnlyList<Abstractions.Storage.StorageSlotDescriptor> slots = machine.Storage.GetSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                Assert.That(slots[i].SlotId, Is.Not.EqualTo("sd"));
            }
        }

        [Test]
        public void UnrelatedArguments_ChangeNothing()
        {
            Dragon64Machine machine = new Dragon64Machine();
            machine.ConfigureFromArgs(new[] { "--machine", "dragon64", "--font", "x.ttf", "--dap" });
            Assert.That(machine.Mooh, Is.Null);
            Assert.That(machine.InstalledCartridge, Is.Null);
        }

        [Test]
        public void CartMooh_FitsCartridge_MountsSd_AndPowerCycles()
        {
            string rom = MakeFile("boot.rom", 0x10000, 0xB7);
            string sd = MakeFile("card.img", 1024 * 1024, 0x00);
            Dragon64Machine machine = new Dragon64Machine();
            machine.ConfigureFromArgs(new[] { "--cart=mooh", "--cart-rom=" + rom, "--sd=" + sd, "--sd-readonly=true" });

            Assert.That(machine.Mooh, Is.Not.Null);
            Assert.That(machine.InstalledCartridge, Is.SameAs(machine.Mooh));
            Assert.That(machine.Mooh!.SdCard.IsMounted, Is.True);
            Assert.That(machine.Mooh.SdCard.CapacityBlocks, Is.EqualTo(2048));
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(0xB7), "the EPROM is at $C000");

            // Close the image so the temporary folder can go.
            Assert.That(machine.Storage.Unmount("sd", 0), Is.True);
            Assert.That(machine.Mooh.SdCard.IsMounted, Is.False);
        }

        [Test]
        public void CartNone_TakesTheMoohOut_AndGivesTheBusBackToNx32()
        {
            string rom = MakeFile("boot.rom", 0x2000, 0xB7);
            Dragon64Machine machine = new Dragon64Machine();
            machine.ConfigureFromArgs(new[] { "--cart=mooh", "--cart-rom=" + rom });
            machine.ConfigureFromArgs(new[] { "--cart=none" });
            Assert.That(machine.Mooh, Is.Null);
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WriteMemory(0xFFBF, 0x01);
            bus.WriteMemory(0x8000, 0x77);
            Assert.That(machine.Nx32.Memory[0x8000], Is.EqualTo(0x77));
        }

        [Test]
        public void BadOptions_AreRefused()
        {
            Dragon64Machine machine = new Dragon64Machine();
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--cart=mooh" }), "no --cart-rom");
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--cart=spinx" }), "unknown cartridge");
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--sd=x.img" }), "no MOOH");
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--cart=mooh", "--cart-rom=" + Path.Combine(_folder, "missing.rom") }));
            Assert.That(machine.Mooh, Is.Null);
        }

        [Test]
        public void Options_AreDeclaredForMachineInfo()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(Dragon64Machine));
            string names = string.Empty;
            for (int i = 0; i < options.Count; i++)
            {
                names += options[i].Name + " ";
            }

            Assert.That(names, Does.Contain("cart "));
            Assert.That(names, Does.Contain("cart-rom "));
            Assert.That(names, Does.Contain("sd "));
            Assert.That(names, Does.Contain("sd-readonly "));

            // The launcher builds --name=value tokens from the declared options; check the cartridge one validates.
            Dictionary<string, string> chosen = new Dictionary<string, string> { { "cart", "mooh" } };
            string[] args = MachineOptionParser.BuildArgs(typeof(Dragon64Machine), chosen, out IReadOnlyList<string> errors);
            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args, Is.EqualTo(new[] { "--cart=mooh" }));
        }
    }
}
