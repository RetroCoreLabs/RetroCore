//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Comprehensive regression tests for <see cref="AppleIISoftSwitches"/> — the
    /// $C00x memory-management control pairs, the $C01x status register, the
    /// $C05x video / annunciator toggles, the $C08x Language-Card state machine,
    /// reset defaults, and the IIe-memory-management gate.
    /// </summary>
    [TestFixture]
    public class AppleIISoftSwitchesTests
    {
        private static AppleIISoftSwitches New()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches();
            sw.Reset();
            return sw;
        }

        // ── Reset defaults ──────────────────────────────────────────────────────

        [Test]
        public void Reset_DefaultsMatchPowerOn()
        {
            AppleIISoftSwitches sw = New();
            Assert.Multiple(() =>
            {
                Assert.That(sw.TextMode, Is.True);
                Assert.That(sw.MixedMode, Is.False);
                Assert.That(sw.Page2, Is.False);
                Assert.That(sw.HiRes, Is.False);
                Assert.That(sw.Store80, Is.False);
                Assert.That(sw.Col80, Is.False);
                Assert.That(sw.AltCharSet, Is.False);
                Assert.That(sw.AuxRead, Is.False);
                Assert.That(sw.AuxWrite, Is.False);
                Assert.That(sw.AltZp, Is.False);
                Assert.That(sw.IntCxRom, Is.False);
                Assert.That(sw.SlotC3Rom, Is.False);
                Assert.That(sw.LcBank2, Is.True);    // bank 2 selected on power-up
                Assert.That(sw.LcReadRam, Is.False); // reads from ROM
                // Written to at once: Apple IIe Technical Reference Manual, page 81.
                Assert.That(sw.LcWriteRam, Is.True);
                Assert.That(sw.An2, Is.False);
                Assert.That(sw.An3, Is.False);
            });
        }

        // ── $C00x control pairs (even = off, odd = on) ──────────────────────────

        [Test]
        public void ControlPairs_SetAndClearEveryFlag()
        {
            AppleIISoftSwitches sw = New();

            sw.Write(0xC001, 0); Assert.That(sw.Store80, Is.True);
            sw.Write(0xC000, 0); Assert.That(sw.Store80, Is.False);
            sw.Write(0xC003, 0); Assert.That(sw.AuxRead, Is.True);
            sw.Write(0xC002, 0); Assert.That(sw.AuxRead, Is.False);
            sw.Write(0xC005, 0); Assert.That(sw.AuxWrite, Is.True);
            sw.Write(0xC004, 0); Assert.That(sw.AuxWrite, Is.False);
            sw.Write(0xC007, 0); Assert.That(sw.IntCxRom, Is.True);
            sw.Write(0xC006, 0); Assert.That(sw.IntCxRom, Is.False);
            sw.Write(0xC009, 0); Assert.That(sw.AltZp, Is.True);
            sw.Write(0xC008, 0); Assert.That(sw.AltZp, Is.False);
            sw.Write(0xC00B, 0); Assert.That(sw.SlotC3Rom, Is.True);
            sw.Write(0xC00A, 0); Assert.That(sw.SlotC3Rom, Is.False);
            sw.Write(0xC00D, 0); Assert.That(sw.Col80, Is.True);
            sw.Write(0xC00C, 0); Assert.That(sw.Col80, Is.False);
            sw.Write(0xC00F, 0); Assert.That(sw.AltCharSet, Is.True);
            sw.Write(0xC00E, 0); Assert.That(sw.AltCharSet, Is.False);
        }

        // ── $C01x status register (bit 7 = flag, IIe) ───────────────────────────

        [Test]
        public void StatusReads_ReflectFlags()
        {
            AppleIISoftSwitches sw = New();
            sw.Write(0xC003, 0);   // RAMRD on
            sw.Write(0xC00D, 0);   // 80COL on
            sw.Read(0xC055);       // PAGE2 on
            sw.Read(0xC057);       // HIRES on

            Assert.That(sw.Read(0xC013) & 0x80, Is.EqualTo(0x80), "RDRAMRD");
            Assert.That(sw.Read(0xC01F) & 0x80, Is.EqualTo(0x80), "RD80COL");
            Assert.That(sw.Read(0xC01C) & 0x80, Is.EqualTo(0x80), "RDPAGE2");
            Assert.That(sw.Read(0xC01D) & 0x80, Is.EqualTo(0x80), "RDHIRES");
            Assert.That(sw.Read(0xC019) & 0x80, Is.EqualTo(0x80), "RDVBLBAR = 1 (not in VBL)");
            Assert.That(sw.Read(0xC014) & 0x80, Is.EqualTo(0x00), "RAMWRT still off");
        }

        // ── $C05x video toggles + annunciators ──────────────────────────────────

        [Test]
        public void VideoToggles_FlipModes_OnReadOrWrite()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC050); Assert.That(sw.TextMode, Is.False);   // GRAPHICS
            sw.Read(0xC051); Assert.That(sw.TextMode, Is.True);    // TEXT
            sw.Read(0xC053); Assert.That(sw.MixedMode, Is.True);   // MIXED
            sw.Read(0xC052); Assert.That(sw.MixedMode, Is.False);  // FULL
            sw.Read(0xC055); Assert.That(sw.Page2, Is.True);       // PAGE2
            sw.Read(0xC054); Assert.That(sw.Page2, Is.False);      // PAGE1
            sw.Read(0xC057); Assert.That(sw.HiRes, Is.True);       // HIRES
            sw.Read(0xC056); Assert.That(sw.HiRes, Is.False);      // LORES
        }

        [Test]
        public void Annunciators2And3_Toggle()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC05D); Assert.That(sw.An2, Is.True);
            sw.Read(0xC05C); Assert.That(sw.An2, Is.False);
            sw.SetCpuCycleSource(() => 0);
            sw.Write(0xC07F, 0);   // IOUDIS off: the next pair is annunciator 3 and not DHIRES
            sw.Read(0xC05F); Assert.That(sw.An3, Is.True);
            sw.Read(0xC05E); Assert.That(sw.An3, Is.False);
        }

        /// <summary>
        /// The switches of double high resolution (Apple IIe Technical Reference Manual, page 29): $C07E and $C07F
        /// written to turn IOUDIS on and off, and read they give IOUDIS (1 = off) and DHIRES (1 = on) in
        /// bit 7. $C05E and $C05F work DHIRES only while IOUDIS is on.
        /// </summary>
        [Test]
        public void IIe_DoubleHighResSwitches_AreReadAtC07EAndC07F()
        {
            AppleIISoftSwitches sw = New();
            sw.SetCpuCycleSource(() => 0);
            Assert.That(sw.Read(0xC07E), Is.Zero, "the firmware normally leaves IOUDIS on");

            sw.Read(0xC05E);
            Assert.That(sw.Read(0xC07F), Is.EqualTo(0x80), "DHIRES on");
            Assert.That(sw.PeekByte(0xC07F), Is.EqualTo(0x80), "for the debugger");
            sw.Write(0xC05F, 0);
            Assert.That(sw.Read(0xC07F), Is.Zero, "DHIRES off");

            sw.Write(0xC07F, 0);
            Assert.That(sw.Read(0xC07E), Is.EqualTo(0x80), "IOUDIS off");
            sw.Read(0xC05E);
            Assert.That(sw.Read(0xC07F), Is.Zero, "DHIRES is out of reach");
            Assert.That(sw.DoubleHighRes, Is.False);

            sw.Write(0xC07E, 0);
            sw.Read(0xC05E);
            Assert.That(sw.Read(0xC07E), Is.Zero, "IOUDIS on again");
            Assert.That(sw.DoubleHighRes, Is.True);
            sw.Reset();
            Assert.That(sw.DoubleHighRes, Is.False, "after a reset");
        }

        /// <summary>A ][ has annunciator 3 at these addresses and nothing to read at $C07E.</summary>
        [Test]
        public void II_HasNoDoubleHighResSwitches()
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches { IIeMemoryManagement = false };
            sw.SetCpuCycleSource(() => 0);
            sw.Read(0xC05E);
            sw.Write(0xC07F, 0);
            Assert.That(sw.Read(0xC07E) | sw.Read(0xC07F), Is.Zero);
            Assert.That(sw.DoubleHighRes, Is.False);
        }

        // ── $C08x Language-Card state machine ───────────────────────────────────

        [Test]
        public void LanguageCard_ReadRam_Bank2_Default()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC080);   // x=0: read RAM, bank 2, write off
            Assert.That(sw.LcReadRam, Is.True);
            Assert.That(sw.LcBank2, Is.True);
            Assert.That(sw.LcWriteRam, Is.False);
        }

        [Test]
        public void LanguageCard_WriteEnable_NeedsTwoReads()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC082);   // x=2: write off
            sw.Read(0xC081);   // x=1: read ROM, arm write (1st read)
            Assert.That(sw.LcWriteRam, Is.False, "one read does not arm write");
            sw.Read(0xC081);   // 2nd read → write enabled
            Assert.That(sw.LcWriteRam, Is.True);
            Assert.That(sw.LcReadRam, Is.False, "x=1 reads ROM, not RAM");
        }

        [Test]
        public void LanguageCard_Write_ResetsWriteArm()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC082);            // write off
            sw.Read(0xC081);            // arm (1st)
            sw.Write(0xC081, 0);        // a WRITE access resets the arm
            sw.Read(0xC081);            // counts as 1st again
            Assert.That(sw.LcWriteRam, Is.False);
        }

        /// <summary>
        /// A write to $C081 with the RAM open for writing leaves it open; only an even address closes it (Sather,
        /// "Understanding the Apple II", chapter 5: "write access to an odd address in the $C08X range controls the
        /// READ ENABLE flip-flop without affecting the state of the WRITE ENABLE' flip-flop").
        /// </summary>
        [Test]
        public void LanguageCard_AWriteToAnOddAddress_LeavesTheRamOpenForWriting()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC083);
            sw.Read(0xC083);
            Assert.That(sw.LcWriteRam, Is.True);

            sw.Write(0xC081, 0);

            Assert.That(sw.LcReadRam, Is.False);
            Assert.That(sw.LcWriteRam, Is.True);
            sw.Write(0xC080, 0);
            Assert.That(sw.LcWriteRam, Is.False);
        }

        [Test]
        public void LanguageCard_Bank1Select_AndReadRam()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC088);   // x=8: read RAM, bank 1
            Assert.That(sw.LcBank2, Is.False);
            Assert.That(sw.LcReadRam, Is.True);
        }

        [Test]
        public void LanguageCard_ReadRomNoWrite_x2()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC080);   // first put it in read-RAM
            sw.Read(0xC082);   // x=2: read ROM, write off
            Assert.That(sw.LcReadRam, Is.False);
            Assert.That(sw.LcWriteRam, Is.False);
        }

        [Test]
        public void LanguageCard_Bank1_ReadAndWrite_x11()
        {
            AppleIISoftSwitches sw = New();
            sw.Read(0xC08B);   // x=B: read RAM, bank 1, arm write
            sw.Read(0xC08B);
            Assert.That(sw.LcBank2, Is.False);
            Assert.That(sw.LcReadRam, Is.True);
            Assert.That(sw.LcWriteRam, Is.True);
        }

        /// <summary>
        /// "When you turn power on or reset the Apple IIe, it initializes the bank switches for reading the ROM and
        /// writing the RAM, using the second bank of RAM. Note that this is different from the reset on the
        /// Apple II Plus, which didn't affect the bank-switched memory" (Technical Reference Manual, page 81).
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void LanguageCard_Reset_SetsTheSwitchesOnTheIIeOnly(bool iie)
        {
            AppleIISoftSwitches sw = new AppleIISoftSwitches { IIeMemoryManagement = iie };
            sw.Read(0xC088);   // read RAM, bank 1, write off

            sw.Reset();

            Assert.That(sw.LcReadRam, Is.EqualTo(!iie), "read RAM");
            Assert.That(sw.LcBank2, Is.EqualTo(iie), "bank 2");
            Assert.That(sw.LcWriteRam, Is.EqualTo(iie), "write RAM");
        }

        // ── IIe-memory-management gate (off on the ][ / ][+) ────────────────────

        [Test]
        public void Gated_ControlsAndStatus_AreInert_WhenNotIIe()
        {
            AppleIISoftSwitches sw = New();
            sw.IIeMemoryManagement = false;

            sw.Write(0xC003, 0);   // RAMRD on — ignored
            Assert.That(sw.AuxRead, Is.False);
            sw.Write(0xC00D, 0);   // 80COL — ignored
            Assert.That(sw.Col80, Is.False);
            Assert.That(sw.Read(0xC013), Is.EqualTo((byte)0x00), "status floats (0) on non-IIe");
        }

        [Test]
        public void Gated_VideoAndLanguageCard_StillWork_WhenNotIIe()
        {
            // $C05x video + $C08x LC are NOT IIe-only — they exist on the ][ / ][+.
            AppleIISoftSwitches sw = New();
            sw.IIeMemoryManagement = false;
            sw.Read(0xC055); Assert.That(sw.Page2, Is.True);
            sw.Read(0xC080); Assert.That(sw.LcReadRam, Is.True);
        }
    }
}
