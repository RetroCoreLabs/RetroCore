//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The clock chip of the compact Macintoshes answers a program that uses it as Inside
    /// Macintosh describes.
    /// </summary>
    /// <remarks>
    /// Until 2026-12-28 the machine took the enable line the wrong way round. Measured that day
    /// with the ROMs of all four models: in 30 million instructions the chip got no byte at all,
    /// so no Macintosh could read its settings or the time, or keep a setting.
    /// </remarks>
    [TestFixture]
    public class MacClockChipWiringTests
    {
        // Commands from the table on page III-38: write protect 00110101, RAM $00-$0F z1aaaa01,
        // RAM $10-$13 z010aa01, seconds z00aa01.
        [TestCase("128")]
        [TestCase("512")]
        [TestCase("Plus")]
        [TestCase("SE")]
        public void ABytePutInTheParameterRam_IsReadBack(string model)
        {
            MacClassicMachine machine = new MacClassicMachine(model);
            MacClockChipLines.Write(machine, 0b0011_0101, 0x00);

            MacClockChipLines.Write(machine, 0b0100_0001, 0xA8);
            MacClockChipLines.Write(machine, 0b0010_0101, 0x35);

            Assert.That(MacClockChipLines.Read(machine, 0b1100_0001), Is.EqualTo(0xA8), "RAM $00");
            Assert.That(MacClockChipLines.Read(machine, 0b1010_0101), Is.EqualTo(0x35), "RAM $11");
        }

        // Page III-37 step by step, every step a write of its own; the text does not say how the
        // clock line stands before the first step, so both are tried.
        [TestCase("128", true)]
        [TestCase("128", false)]
        [TestCase("512", true)]
        [TestCase("Plus", true)]
        [TestCase("SE", true)]
        [TestCase("SE", false)]
        public void AByteSentInTheStepsOfTheManual_IsReadBack(string model, bool clockHighAtRest)
        {
            MacClassicMachine machine = new MacClassicMachine(model);
            MacClockChipLines.WriteInSteps(machine, 0b0011_0101, 0x00, clockHighAtRest);

            MacClockChipLines.WriteInSteps(machine, 0b0100_0001, 0xA8, clockHighAtRest);
            MacClockChipLines.WriteInSteps(machine, 0b0010_0101, 0x35, clockHighAtRest);

            Assert.That(machine.RTC.ReadPRAM(0x10), Is.EqualTo(0xA8), "RAM $00 in the chip");
            Assert.That(machine.RTC.ReadPRAM(0x09), Is.EqualTo(0x35), "RAM $11 in the chip");
            Assert.That(MacClockChipLines.ReadInSteps(machine, 0b1100_0001, clockHighAtRest), Is.EqualTo(0xA8), "RAM $00");
            Assert.That(MacClockChipLines.ReadInSteps(machine, 0b1010_0101, clockHighAtRest), Is.EqualTo(0x35), "RAM $11");
        }

        [Test]
        public void TheSeconds_AreRead()
        {
            MacClassicMachine machine = new MacClassicMachine("Plus");
            machine.RTC.UseHostClock = false;
            uint expected = machine.RTC.Seconds;

            uint read = MacClockChipLines.Read(machine, 0b1000_0001);
            read |= (uint)MacClockChipLines.Read(machine, 0b1000_0101) << 8;
            read |= (uint)MacClockChipLines.Read(machine, 0b1000_1001) << 16;
            read |= (uint)MacClockChipLines.Read(machine, 0b1000_1101) << 24;

            Assert.That(read, Is.EqualTo(expected));
        }
    }
}
