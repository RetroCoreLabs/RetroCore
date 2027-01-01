//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The two machine options of the 80-column chip: <c>vdc-ram</c> (16 or 64 KB of video RAM)
    /// and <c>vdc-version</c> (the number in status bits 0-2). No ROM is needed.
    /// </summary>
    [TestFixture]
    public class C128VdcOptionTests
    {
        // $D600: the VDC's status and register-select port; $D601: its data port.
        private const uint VdcStatus = 0xD600;
        private const uint VdcData = 0xD601;

        private static C128Machine NewMachine()
        {
            C128Machine c128 = new C128Machine(c64Rom: null);
            c128.Run(1);          // takes the RESET that building the machine left waiting
            return c128;
        }

        /// <summary>
        /// The 40/80 DISPLAY key is an option of the machine, so a setup keeps it: $D505 bit 7 is 0 with
        /// the key down.
        /// </summary>
        /// <param name="value">The option.</param>
        /// <param name="bit">Bit 7 of $D505.</param>
        [TestCase("80", 0x00)]
        [TestCase("40", 0x80)]
        public void TheColumnKey_IsAnOption(string value, int bit)
        {
            System.Collections.Generic.Dictionary<string, string> saved = new System.Collections.Generic.Dictionary<string, string> { ["column"] = value };
            string[] args = RetroCore.Abstractions.Machines.MachineOptionParser.BuildArgs(typeof(C128Machine), saved, out System.Collections.Generic.IReadOnlyList<string> errors);
            Assert.That(errors, Is.Empty);
            Assert.That(args, Is.EqualTo(new[] { "--column=" + value }));

            C128Machine c128 = NewMachine();
            c128.ConfigureFromArgs(args);
            Assert.That(c128.Bus.ReadMemory(0xD505) & 0x80, Is.EqualTo(bit));
        }

        /// <summary>With no option the machine is the plain C128: 16 KB of video RAM, chip version 1 (8563-R8).</summary>
        [Test]
        public void Default_Is16KAndVersion1()
        {
            C128Machine c128 = NewMachine();
            Assert.That(c128.Vdc.VideoRamSize, Is.EqualTo(16384));
            Assert.That(c128.Peek(VdcStatus) & 0x07, Is.EqualTo(1));
        }

        /// <summary><c>--vdc-ram=64</c> fits 64 KB, <c>--vdc-ram=16</c> goes back to 16 KB.</summary>
        [Test]
        public void VdcRam_64_Then16()
        {
            C128Machine c128 = NewMachine();
            c128.ConfigureFromArgs(new[] { "--vdc-ram=64" });
            Assert.That(c128.Vdc.VideoRamSize, Is.EqualTo(65536));
            c128.ConfigureFromArgs(new[] { "--vdc-ram=16" });
            Assert.That(c128.Vdc.VideoRamSize, Is.EqualTo(16384));
        }

        /// <summary>
        /// Other RAM chips mean the power was off: the machine restarts, so a register the
        /// program had set is back at its reset value. The same size again changes nothing.
        /// </summary>
        [Test]
        public void VdcRam_Changed_RestartsTheMachine_SameSizeDoesNot()
        {
            C128Machine c128 = NewMachine();
            c128.Poke(VdcStatus, 26);
            c128.Poke(VdcData, 0x5A);
            Assert.That(c128.Vdc.PeekRegister(26), Is.EqualTo(0x5A));

            c128.ConfigureFromArgs(new[] { "--vdc-ram=16" });
            Assert.That(c128.Vdc.PeekRegister(26), Is.EqualTo(0x5A), "16 KB was fitted already: no restart");

            c128.ConfigureFromArgs(new[] { "--vdc-ram=64" });
            Assert.That(c128.Vdc.PeekRegister(26), Is.Not.EqualTo(0x5A), "new RAM: the machine restarted");
        }

        /// <summary><c>--vdc-version=N</c> shows in status bits 0-2, which GEOS 128 reads.</summary>
        [Test]
        public void VdcVersion_ShowsInTheStatusPort()
        {
            C128Machine c128 = NewMachine();
            Assert.That(c128.Peek(VdcStatus) & 0x07, Is.EqualTo(1), "a new machine has the later version");
            c128.ConfigureFromArgs(new[] { "--vdc-version=2" });
            Assert.That(c128.Peek(VdcStatus) & 0x07, Is.EqualTo(2));
            c128.ConfigureFromArgs(new[] { "--vdc-version=1" });
            Assert.That(c128.Peek(VdcStatus) & 0x07, Is.EqualTo(1));
            c128.ConfigureFromArgs(new[] { "--vdc-version=0" });
            Assert.That(c128.Peek(VdcStatus) & 0x07, Is.EqualTo(0));
        }

        /// <summary>A value that is not in the list is refused with a message that names the values.</summary>
        [Test]
        public void UnknownValues_AreRefused()
        {
            C128Machine c128 = NewMachine();
            ArgumentException? ram = Assert.Throws<ArgumentException>(() => c128.ConfigureFromArgs(new[] { "--vdc-ram=32" }));
            Assert.That(ram!.Message, Does.Contain("16").And.Contain("64"));
            ArgumentException? version = Assert.Throws<ArgumentException>(() => c128.ConfigureFromArgs(new[] { "--vdc-version=3" }));
            Assert.That(version!.Message, Does.Contain("0, 1 or 2"));
            Assert.That(c128.Vdc.VideoRamSize, Is.EqualTo(16384), "nothing changed");
        }
    }
}
