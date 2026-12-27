//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Machines.Amiga.Expansion;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The expansion slot, read and written the way Kickstart does it: Amiga Hardware Reference Manual,
    /// 3rd edition, appendix K.
    /// </summary>
    [TestFixture]
    public class Amiga500AutoconfigTests
    {
        // What the processor reads where nothing answers, as long as it stands in the ROM.
        private const int Nothing = 0;

        private const uint Slot = 0xE80000;
        private const uint Controller = 0xE90000;
        private const uint Memory = 0x200000;

        [Test]
        public void WithoutCards_NothingAnswers()
        {
            Amiga500Machine machine = new Amiga500Machine(512, TestRom.With(0x60FE));
            Assert.That(machine.Bus.ReadMemory16(Slot), Is.EqualTo(Nothing));
            Assert.That(string.Join("\n", machine.GetSchedulerInfo()), Does.Not.Contain("A590"));
        }

        [TestCase(false, 0xD1, TestName = "Controller alone")]
        [TestCase(true, 0xD9, TestName = "Controller with memory: one more card on the same board")]
        public void Controller_TellsWhatItIs(bool memory, int type)
        {
            Amiga500Machine machine = Machine(memory ? "--a590ram=512" : "--a590ram=0");
            Assert.That(Register(machine, 0x00), Is.EqualTo(type));
            Assert.That(Register(machine, 0x04), Is.EqualTo(3), "product");
            Assert.That(Register(machine, 0x08), Is.EqualTo(0), "flags");
            Assert.That(Register(machine, 0x10) << 8 | Register(machine, 0x14), Is.EqualTo(514), "Commodore");
            Assert.That(Register(machine, 0x28) << 8 | Register(machine, 0x2C), Is.EqualTo(0x2000), "ROM vector");
            Assert.That(machine.Bus.ReadMemory16(Slot + 0x40), Is.EqualTo(0), "reserved, and not inverted");
        }

        [Test]
        public void WithoutARom_TheControllerSaysSo()
        {
            Amiga500Machine machine = Machine("--a590ram=0");
            machine.A590!.SetRom(Array.Empty<byte>(), false);
            Assert.That(Register(machine, 0x00), Is.EqualTo(0xC1));
        }

        [TestCase(512, 0xE4)]
        [TestCase(1024, 0xE5)]
        [TestCase(2048, 0xE6)]
        public void Memory_IsTheSecondCard_AndWorksWhereItIsPut(int kilobytes, int type)
        {
            Amiga500Machine machine = Machine("--a590ram=" + kilobytes);
            Place(machine, Controller);
            Assert.That(Register(machine, 0x00), Is.EqualTo(type));
            Assert.That(Register(machine, 0x04), Is.EqualTo(10), "product");
            Assert.That(machine.Bus.ReadMemory16(Memory), Is.EqualTo(Nothing), "not there yet");

            Place(machine, Memory);
            uint last = Memory + (uint)(kilobytes * 1024) - 2;
            machine.Bus.WriteMemory16(Memory, 0x1234);
            machine.Bus.WriteMemory16(last, 0x5678);
            Assert.That(machine.Bus.ReadMemory16(Memory), Is.EqualTo(0x1234));
            Assert.That(machine.Bus.ReadMemory16(last), Is.EqualTo(0x5678));
            Assert.That(machine.Bus.ReadMemory16(last + 2), Is.EqualTo(Nothing), "nothing behind it");
            Assert.That(machine.Bus.ReadMemory16(Slot), Is.EqualTo(Nothing), "all cards have their address");
        }

        // The ROM chip has 14 address lines, so the first byte Kickstart sees at $2000 is at $2000 in it.
        [Test]
        public void PlacedController_ShowsItsRom()
        {
            Amiga500Machine machine = Machine("--a590ram=0");
            Place(machine, Controller);
            Assert.That(machine.Bus.ReadMemory16(Controller + 0x2000), Is.EqualTo(0x2000));
            Assert.That(machine.Bus.ReadMemory16(Controller + 0x4002), Is.EqualTo(0x0002));
            Assert.That(machine.Bus.ReadMemory(Controller), Is.EqualTo(0xD0), "the card still tells what it is");
        }

        [Test]
        public void CardToldToShutUp_LetsTheNextOneAnswer()
        {
            Amiga500Machine machine = Machine("--a590ram=512");
            machine.Bus.WriteMemory(Slot + 0x4C, 0);
            Assert.That(Register(machine, 0x04), Is.EqualTo(10));
            Assert.That(machine.Bus.ReadMemory16(Controller), Is.EqualTo(Nothing));
        }

        [Test]
        public void Reset_TakesTheAddressesAway_ButKeepsTheMemory()
        {
            Amiga500Machine machine = Machine("--a590ram=512");
            Place(machine, Controller);
            Place(machine, Memory);
            machine.Bus.WriteMemory16(Memory, 0x1234);
            machine.Reset();
            Assert.That(machine.Bus.ReadMemory16(Memory), Is.EqualTo(Nothing));
            Assert.That(Register(machine, 0x04), Is.EqualTo(3), "the first card answers again");

            Place(machine, Controller);
            Place(machine, Memory);
            Assert.That(machine.Bus.ReadMemory16(Memory), Is.EqualTo(0x1234));
            // Off the bus at that moment, so the bus itself cannot clear it.
            machine.Reset();
            machine.ColdReset();
            Place(machine, Controller);
            Place(machine, Memory);
            Assert.That(machine.Bus.ReadMemory16(Memory), Is.EqualTo(0), "power off clears it");
        }

        [Test]
        public void Off_TakesEverythingOut()
        {
            Amiga500Machine machine = Machine("--a590ram=512");
            Place(machine, Controller);
            Place(machine, Memory);
            machine.ConfigureFromArgs(new[] { "--a590=off" });
            Assert.That(machine.Bus.ReadMemory16(Slot), Is.EqualTo(Nothing));
            Assert.That(machine.Bus.ReadMemory16(Memory), Is.EqualTo(Nothing));
            Assert.That(string.Join("\n", machine.GetSchedulerInfo()), Does.Not.Contain("A590"));
            Assert.That(machine.HasController("scsi"), Is.False);
        }

        [TestCase("--a590=8.0")]
        [TestCase("--a590ram=256")]
        public void AWrongValue_IsRefused(string option) =>
            Assert.Throws<ArgumentException>(() => new Amiga500Machine(512, TestRom.With(0x60FE)).ConfigureFromArgs(new[] { option }));

        /// <summary>
        /// A machine with the unit, a processor that does nothing, and a boot ROM whose words are their own
        /// offsets.
        /// </summary>
        internal static Amiga500Machine Machine(string memoryOption)
        {
            Amiga500Machine machine = new Amiga500Machine(512, TestRom.With(0x60FE));
            machine.ConfigureFromArgs(new[] { "--a590=on", memoryOption });
            byte[] rom = new byte[A590Board.RomBytes];
            for (int i = 0; i < rom.Length; i += 2)
            {
                rom[i] = (byte)(i >> 8);
                rom[i + 1] = (byte)i;
            }
            machine.A590!.SetRom(rom, memoryOption != "--a590ram=0");
            return machine;
        }

        /// <summary>
        /// Gives the card that answers its address: the low half first, then the high half, which places it.
        /// </summary>
        internal static void Place(Amiga500Machine machine, uint address)
        {
            machine.Bus.WriteMemory(Slot + 0x4A, (byte)(address >> 12));
            machine.Bus.WriteMemory(Slot + 0x48, (byte)(address >> 16 & 0xF0));
        }

        private static int Register(Amiga500Machine machine, uint number)
        {
            int value = (machine.Bus.ReadMemory(Slot + number) & 0xF0) | (machine.Bus.ReadMemory(Slot + number + 2) >> 4);
            return number == 0 ? value : value ^ 0xFF;
        }
    }
}
