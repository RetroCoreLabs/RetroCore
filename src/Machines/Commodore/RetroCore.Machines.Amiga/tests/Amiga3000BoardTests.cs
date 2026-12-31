//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Denise;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// What the board of the Amiga 3000 has that the Amiga 4000/030 has not. The shared parts are in <see cref="Amiga4000BoardTests"/>.
    /// </summary>
    [TestFixture]
    public class Amiga3000BoardTests
    {
        private static Amiga3000Machine Machine(params int[] program)
        {
            Amiga3000Machine machine = new Amiga3000Machine(TestRom.With(program.Length == 0 ? new[] { 0x60FE } : program));
            return machine;
        }

        internal static Amiga3000Machine WithMemoryAtZero()
        {
            Amiga3000Machine machine = Machine();
            machine.Bus.WriteMemory(0xBFE001, 0);
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            return machine;
        }

        [Test]
        public void AsBuilt_ItHas16Megabytes_AnMmu_AndAFloatingPointChip()
        {
            Amiga3000Machine machine = Machine(Amiga4000BoardTests.s_sixThroughFloatingPoint);
            machine.Bus.WriteMemory32(0x07000000, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(0x07000000), Is.EqualTo(0x12345678u));
            Assert.That(machine.Processor.HasMmu, Is.True);
            machine.Run(3);
            Assert.That(machine.Processor.State.D0, Is.EqualTo(6u));
            machine.ConfigureFromArgs(new[] { "--fastram=4096" });
            Assert.That(machine.Bus.ReadMemory32(0x07000000), Is.Zero);
            Assert.That(machine.Processor.HasMmu, Is.True);
        }

        [Test]
        public void TheEnhancedChips_AreOnTheBoard()
        {
            Amiga3000Machine machine = WithMemoryAtZero();
            Assert.That(machine.Agnus, Is.TypeOf<Agnus8372B>());
            Assert.That(machine.Bus.ReadMemory16(0xDFF004) & 0x7F00, Is.EqualTo(0x2000), "VPOSR");
            Assert.That(machine.Bus.ReadMemory16(0xDFF07C) & 0xFF, Is.EqualTo(0xFC), "DENISEID");
            machine.Bus.WriteMemory32(0x1FFFFC, 0x12345678);
            Assert.That(machine.Bus.ReadMemory32(0x1FFFFC), Is.EqualTo(0x12345678u), "2 MB of chip memory");
        }

        [Test]
        public void Ramsey_TellsVersion0D() => Assert.That(Machine().Bus.ReadMemory(0xDE0043), Is.EqualTo(0x0D));

        /// <summary>
        /// 50 periods of the mains in a second, where the chips draw 28,375,160 / 8 / 227 / 313 = 49.9 pictures.
        /// </summary>
        [Test]
        public void TheEventCounter_CountsTheMains_NotPictures()
        {
            Amiga3000Machine machine = WithMemoryAtZero();
            int blanks = 0;
            machine.Agnus.OnVerticalSync += () => blanks++;
            // TODHI first stops the counter, TODLO starts it.
            machine.Bus.WriteMemory(0xBFEA01, 0);
            machine.Bus.WriteMemory(0xBFE901, 0);
            machine.Bus.WriteMemory(0xBFE801, 0);
            TestRom.RunClocks(machine, 250_000_000);
            Assert.That(machine.Bus.ReadMemory(0xBFE801) + (machine.Bus.ReadMemory(0xBFE901) << 8), Is.EqualTo(500).Within(1));
            Assert.That(blanks, Is.EqualTo(499));
        }

        [TestCase("--cpu=68030")]
        [TestCase("--fpu=none")]
        [TestCase("--cdrom=on")]
        public void OptionsOfTheAmiga4000_AreNotOffered(string option)
        {
            string name = option.Substring(2, option.IndexOf('=') - 2);
            Attribute[] options = Attribute.GetCustomAttributes(typeof(Amiga3000Machine), typeof(RetroCore.Abstractions.Machines.MachineOptionAttribute));
            for (int i = 0; i < options.Length; i++)
                Assert.That(((RetroCore.Abstractions.Machines.MachineOptionAttribute)options[i]).Name, Is.Not.EqualTo(name));
            Amiga3000Machine machine = Machine();
            machine.ConfigureFromArgs(new[] { option });
            Assert.That(machine.Processor.HasMmu, Is.True);
        }
    }
}
