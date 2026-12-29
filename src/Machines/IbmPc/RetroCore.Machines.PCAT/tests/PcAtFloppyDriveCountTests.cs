//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// How many floppy drives the settings memory names. The equipment byte (14h) has the number less
    /// one in bits 7-6, the drive type byte (10h) has the two types (IBM PC AT Technical Reference,
    /// real-time clock RAM). They must agree: the 80286 machine's BIOS counts the drives by the first.
    /// </summary>
    [TestFixture]
    public class PcAtFloppyDriveCountTests
    {
        /// <summary>
        /// A disk put in drive B makes it two drives; without one there is only drive A. DOS took A for
        /// B, and asked for the disk to be changed, when the first byte still said one.
        /// </summary>
        [Test]
        public void ADiskInDriveB_MakesItTwoDrives()
        {
            using PcAt286Machine machine = new PcAt286Machine();
            Assert.That(machine.MountFloppy(0, new byte[360 * 1024], "a.img"), Is.True);
            Assert.That(machine.Rtc.ReadRegisterDirect(0x14) >> 6, Is.Zero, "one drive");

            Assert.That(machine.MountFloppy(1, new byte[1440 * 1024], "b.img"), Is.True);

            Assert.That(machine.Rtc.ReadRegisterDirect(0x10), Is.EqualTo((byte)0x14), "A: 360 KB, B: 1.44 MB");
            Assert.That(machine.Rtc.ReadRegisterDirect(0x14) >> 6, Is.EqualTo(1), "two drives");
        }

        /// <summary>
        /// The 80286 machine's BIOS counts two drives too: the word it leaves for DOS at 40:10 has the
        /// number less one in bits 7-6.
        /// </summary>
        [Test]
        public void TheBiosOfThe286_CountsTwoDrives()
        {
            using PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.MountFloppy(0, new byte[360 * 1024], "a.img");
            machine.MountFloppy(1, new byte[1440 * 1024], "b.img");
            machine.Reset();
            machine.Run(15_000_000); // the word is there after 3 million

            Assert.That(machine.Bus.ReadMemory(0x410) >> 6, Is.EqualTo(1));
        }
    }
}
