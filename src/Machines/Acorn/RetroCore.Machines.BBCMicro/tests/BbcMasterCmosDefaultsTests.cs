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
    /// The settings a Master 128 is delivered with.
    /// </summary>
    /// <remarks>
    /// Source: Acorn Application Note 203, "Master Series Configuration Guidelines", the settings "when the computer
    /// is supplied by Acorn"; the places of the bits are in the Advanced Reference Manual for the BBC Master, pages
    /// 33 to 36.
    /// </remarks>
    [TestFixture]
    public class BbcMasterCmosDefaultsTests
    {
        private const int First = 0x0E;

        [TestCase(1, 254, "FS 254")]
        [TestCase(3, 235, "PS 235")]
        [TestCase(5, 13 | 12 << 4, "FILE 13, LANG 12")]
        [TestCase(6, 0xFF, "all ROMs in")]
        [TestCase(7, 0xFE, "ROMs 9 to 15 in, nothing in socket 8")]
        [TestCase(10, 7 | 0 << 3 | 1 << 4 | 0 << 5, "MODE 7, TV 0,1")]
        [TestCase(11, 0 | 1 << 5 | 1 << 6 | 1 << 7, "FDRIVE 0, CAPS, NODIR, FLOPPY")]
        [TestCase(12, 30, "DELAY 30")]
        [TestCase(13, 8, "REPEAT 8")]
        [TestCase(14, 0, "IGNORE 0")]
        [TestCase(15, 0 | 3 << 2 | 0 << 5, "NOTUBE, BAUD 4, PRINT 0")]
        [TestCase(16, 0 << 1 | 0 << 3 | 0 << 4 | 4 << 5, "QUIET, SCROLL, NOBOOT, DATA 4")]
        public void Setting(int number, int value, string what)
        {
            BbcMasterCmosRtc rtc = new BbcMasterCmosRtc();
            Assert.That(rtc.PeekRegister((byte)(First + number)), Is.EqualTo((byte)value), what);
        }

        /// <summary>
        /// The memory is cleared by its reset, and nothing here sets the rest.
        /// </summary>
        [Test]
        public void UnusedBytes_AreZero()
        {
            BbcMasterCmosRtc rtc = new BbcMasterCmosRtc();
            for (int i = 17; i < 50; i++) Assert.That(rtc.PeekRegister((byte)(First + i)), Is.EqualTo((byte)0), "byte " + i);
        }

        /// <summary>
        /// Econet station numbers are 1 to 254 (Econet Advanced User Guide).
        /// </summary>
        [Test]
        public void Station_IsAllowed() =>
            Assert.That(new BbcMasterCmosRtc().PeekRegister(First), Is.InRange((byte)1, (byte)254));
    }
}
