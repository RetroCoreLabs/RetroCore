//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using NUnit.Framework;

using RetroCore.Devices.CommodoreExpansion;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The <c>expansion</c> option of the C128Machine: which device <c>--expansion=NAME</c> plugs
    /// into the expansion port. What the devices do is tested in the CommodoreExpansion package.
    /// No ROM.
    /// </summary>
    [TestFixture]
    public class C128ExpansionOptionTests
    {
        // $DF00: the status register of a RAM Expansion Unit. Bit 4 is set on a unit with
        // 256 KB or more (CommodoreReu, StatusSize); an empty port reads $FF there.
        private const uint ReuStatus = 0xDF00;

        private static C128Machine NewMachine()
        {
            C128Machine c128 = new C128Machine(c64Rom: null);
            c128.Run(1);          // takes the RESET that building the machine left waiting
            return c128;
        }

        /// <summary>With no option the port is empty.</summary>
        [Test]
        public void Default_PortIsEmpty()
        {
            C128Machine c128 = NewMachine();
            Assert.That(c128.ExpansionDevice, Is.Null);
        }

        /// <summary>Each name of the option plugs in the device it stands for, of the right size.</summary>
        [TestCase("reu1700", 128)]
        [TestCase("reu1764", 256)]
        [TestCase("reu1750", 512)]
        [TestCase("georam512", 512)]
        [TestCase("georam1024", 1024)]
        [TestCase("georam2048", 2048)]
        public void Name_PlugsInTheDevice(string name, int kilobytes)
        {
            C128Machine c128 = NewMachine();
            c128.ConfigureFromArgs(new[] { "--expansion=" + name });
            Assert.That(c128.ExpansionDevice, Is.InstanceOf<CommodoreExpansionRam>());
            CommodoreExpansionRam ram = (CommodoreExpansionRam)c128.ExpansionDevice!;
            Assert.That(ram.MemorySize, Is.EqualTo(kilobytes * 1024));
            Assert.That(ram, name.StartsWith("reu", StringComparison.Ordinal) ? Is.InstanceOf<CommodoreReu>() : Is.InstanceOf<GeoRam>());
        }

        /// <summary>The processor reaches the plugged-in unit at $DF00, and <c>none</c> empties the port again.</summary>
        [Test]
        public void Reu1750_AnswersAtDF00_NoneEmptiesThePort()
        {
            C128Machine c128 = NewMachine();
            Assert.That(c128.Peek(ReuStatus), Is.EqualTo(0xFF), "empty port");

            c128.ConfigureFromArgs(new[] { "--expansion=reu1750" });
            Assert.That(c128.Peek(ReuStatus) & 0x10, Is.EqualTo(0x10), "a 512 KB unit: size bit set");
            Assert.That(c128.Peek(ReuStatus), Is.Not.EqualTo(0xFF));

            c128.ConfigureFromArgs(new[] { "--expansion=none" });
            Assert.That(c128.ExpansionDevice, Is.Null);
            Assert.That(c128.Peek(ReuStatus), Is.EqualTo(0xFF));
        }

        /// <summary>A name that is not in the list is refused with a message that lists the names.</summary>
        [Test]
        public void UnknownName_IsRefused()
        {
            C128Machine c128 = NewMachine();
            ArgumentException? refused = Assert.Throws<ArgumentException>(() => c128.ConfigureFromArgs(new[] { "--expansion=reu9999" }));
            Assert.That(refused!.Message, Does.Contain("reu1750").And.Contain("georam512"));
            Assert.That(c128.ExpansionDevice, Is.Null);
        }
    }
}
