//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The settings memory of the BBC Master 128: what is in it when the machine is new, and what can be
    /// written.
    /// </summary>
    /// <remarks>
    /// Sources: Acorn Support Group Application Note 203, "Master Series Configuration Guidelines" (the
    /// default of each *CONFIGURE setting), and "Master Reference Manual", part 1, F.3 "CMOS RAM" (what
    /// each byte is for) with the bits as in the list "CMOS configuration RAM allocation" of BeebWiki.
    /// The settings begin at register 14 of the clock chip.
    /// </remarks>
    [TestFixture]
    public class BbcMasterSettingsMemoryTests
    {
        private const int FirstSetting = 14;

        /// <summary>
        /// The defaults of Application Note 203, setting by setting.
        /// </summary>
        [TestCase(1, 0xFF, 254, "FS 0.254, station")]
        [TestCase(2, 0xFF, 0, "FS 0.254, network")]
        [TestCase(4, 0xFF, 0, "PS 0.235, network")]
        [TestCase(5, 0xF0, 0xC0, "Lang 12, BASIC")]
        [TestCase(10, 0x0F, 7, "Mode 7")]
        [TestCase(10, 0xE0, 0, "TV 0")]
        [TestCase(11, 0x07, 0, "FDrive 0")]
        [TestCase(12, 0xFF, 30, "Delay 30")]
        [TestCase(13, 0xFF, 8, "Repeat 8")]
        [TestCase(14, 0xFF, 0, "Ignore 0")]
        [TestCase(15, 0x1C, 0x0C, "Baud 4, kept as 3")]
        [TestCase(16, 0x04, 0, "InTube")]
        [TestCase(16, 0x08, 0, "Scroll")]
        [TestCase(16, 0x10, 0, "NoBoot")]
        [TestCase(17, 0x01, 0, "NoSpace")]
        public void Default_IsThatOfTheNote(int setting, int mask, int expected, string name)
        {
            BbcMasterCmosRtc memory = new BbcMasterCmosRtc();
            Assert.That(memory.PeekRegister(FirstSetting + setting) & mask, Is.EqualTo(expected), name);
        }

        /// <summary>
        /// The Econet station number is 1, ROMs 0 to 7 and 9 to 15 are inserted, ROM 8 is not, and the bytes for
        /// ROMs and users are 0.
        /// </summary>
        /// <remarks>
        /// No document was found for these: they are what RetroCore does.
        /// </remarks>
        [Test]
        public void Default_WithoutADocument()
        {
            BbcMasterCmosRtc memory = new BbcMasterCmosRtc();
            Assert.That(memory.PeekRegister(FirstSetting), Is.EqualTo((byte)1), "station");
            Assert.That(memory.PeekRegister(FirstSetting + 6), Is.EqualTo((byte)0xFF), "ROMs 0 to 7");
            Assert.That(memory.PeekRegister(FirstSetting + 7), Is.EqualTo((byte)0xFE), "ROMs 8 to 15");
            for (int setting = 17; setting < 50; setting++)
            {
                Assert.That(memory.PeekRegister(FirstSetting + setting), Is.EqualTo((byte)0), "setting " + setting);
            }
        }

        /// <summary>
        /// The 50 settings are 50 bytes of their own, read and written by their address.
        /// </summary>
        [Test]
        public void Settings_AreFiftyBytes()
        {
            BbcMasterCmosRtc memory = new BbcMasterCmosRtc();
            for (int register = FirstSetting; register < 64; register++)
            {
                memory.WriteAddress((byte)register);
                memory.WriteData((byte)(register * 5));
            }

            memory.Reset();
            for (int register = FirstSetting; register < 64; register++)
            {
                memory.WriteAddress((byte)register);
                Assert.That(memory.ReadData(), Is.EqualTo((byte)(register * 5)), "register " + register + " after a reset");
            }

            byte[] kept = memory.GetNvramSnapshot();
            Assert.That(kept.Length, Is.EqualTo(50), "bytes kept by the battery");
            BbcMasterCmosRtc other = new BbcMasterCmosRtc();
            other.LoadNvramSnapshot(kept);
            for (int register = FirstSetting; register < 64; register++)
            {
                Assert.That(other.PeekRegister(register), Is.EqualTo((byte)(register * 5)), "register " + register + " after power off and on");
            }
        }

        /// <summary>
        /// Registers C and D of the clock chip can only be read (HD146818 data sheet, "Registers").
        /// </summary>
        [TestCase(0x0C)]
        [TestCase(0x0D)]
        public void RegistersCAndD_AreReadOnly(int register)
        {
            BbcMasterCmosRtc memory = new BbcMasterCmosRtc();
            byte before = memory.PeekRegister(register);
            memory.WriteAddress((byte)register);
            memory.WriteData((byte)~before);
            Assert.That(memory.ReadData(), Is.EqualTo(before));
        }
    }
}
