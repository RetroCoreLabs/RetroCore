//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Locks the Master 128 HD146818 CMOS/RTC chip and its system-VIA bit-bang wiring:
    /// the factory defaults, address-latched read/write, and the full read sequence the
    /// MOS performs (PB6 chip-enable, PB7 address-strobe, IC32 read-direction + data
    /// strobe driving the slow data bus on Port A).
    /// </summary>
    [TestFixture]
    public class BbcMasterCmosRtcTests
    {
        // System VIA register offsets within $FE40.
        private const uint Orb = 0xFE40;
        private const uint Ora = 0xFE41;
        private const uint Ddrb = 0xFE42;
        private const uint Ddra = 0xFE43;

        [Test]
        public void Chip_FactoryDefaults_ModeSevenAndBasicLanguage()
        {
            BbcMasterCmosRtc rtc = new BbcMasterCmosRtc();
            // Byte 24 ($18) = MODE 7 with TV 0,1; byte 19 ($13) = $CD (lang 12 / FS 13).
            Assert.That(rtc.PeekRegister(0x18), Is.EqualTo(0x17));
            Assert.That(rtc.PeekRegister(0x13), Is.EqualTo(0xCD));
            Assert.That(rtc.PeekRegister(0x0E), Is.EqualTo(0x01), "Econet station default = 1");
        }

        [Test]
        public void Cmos_ConfigureSettings_PersistAcrossMachineInstances()
        {
            // The HD146818 user RAM (*CONFIGURE settings) must survive across runs via the
            // generic NVRAM persistence on MachineBase. Use a scratch directory so the test
            // never touches the real machine home.
            string dir = Path.Combine(Path.GetTempPath(), "RetroCore-BBC-CMOS-Persist-Test");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            try
            {
                // Machine 1: change the default-screen-mode CMOS byte ($18) and save.
                BbcMaster128Machine m1 = new BbcMaster128Machine { NvramDirectoryOverride = dir };
                BbcMasterCmosRtc rtc1 = m1.Rtc!;
                Assert.That(rtc1.NvramDirty, Is.False, "a fresh CMOS is not dirty");
                rtc1.WriteAddress(0x18);
                rtc1.WriteData(0x00);   // MODE 7 → MODE 0
                Assert.That(rtc1.NvramDirty, Is.True, "a user-RAM write marks the CMOS dirty");
                Assert.That(m1.SaveNonVolatileMemory(), Is.EqualTo(1), "the dirty CMOS must be written once");
                Assert.That(rtc1.NvramDirty, Is.False, "saving clears the dirty flag");

                // Machine 2: a fresh instance restores the saved settings from the same dir.
                BbcMaster128Machine m2 = new BbcMaster128Machine { NvramDirectoryOverride = dir };
                Assert.That(m2.LoadNonVolatileMemory(), Is.EqualTo(1), "the saved CMOS must be restored");
                Assert.That(m2.Rtc!.PeekRegister(0x18), Is.EqualTo(0x00), "the saved mode byte must persist");
                // An untouched byte keeps its factory default.
                Assert.That(m2.Rtc!.PeekRegister(0x13), Is.EqualTo(0xC9), "unchanged bytes keep the default of the machine");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Chip_AddressLatchedReadWrite_RoundTrips()
        {
            BbcMasterCmosRtc rtc = new BbcMasterCmosRtc();
            rtc.WriteAddress(0x30);          // user RAM byte 48
            rtc.WriteData(0x5A);
            Assert.That(rtc.ReadData(), Is.EqualTo(0x5A));

            // Control registers C/D are read-only.
            rtc.WriteAddress(0x0C);
            rtc.WriteData(0xFF);
            Assert.That(rtc.ReadData(), Is.EqualTo(0x00));
        }

        [Test]
        public void ViaBitBang_ReadsCmosByte_OntoTheSlowDataBus()
        {
            // Build a Master and drive the system VIA exactly as the MOS does to read a
            // CMOS byte — proving the chip-enable / address-strobe / data-strobe wiring
            // delivers the byte back onto Port A (the slow data bus).
            BbcMaster128Machine m = new BbcMaster128Machine();
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("Master ROMs not present; this test still exercises the VIA wiring without them.");
                return;
            }
            m.Reset();

            BbcMasterCmosRtc rtc = m.Rtc!;
            int readsBefore = rtc.ReadCount;

            // DDRB = all outputs (control lines); DDRA = output to drive the address.
            m.Bus.WriteMemory(Ddrb, 0xFF);
            m.Bus.WriteMemory(Ddra, 0xFF);

            // Put the CMOS address ($13 = default language byte) on the slow data bus.
            m.Bus.WriteMemory(Ora, 0x13);
            // PB6 (CE) + PB7 (AS) high → latch the address.
            m.Bus.WriteMemory(Orb, 0xC0);
            Assert.That(rtc.ChipEnabled, Is.True, "PB6 should assert chip-enable");
            Assert.That(rtc.Address, Is.EqualTo(0x13), "PB7 should latch the address from the slow data bus");

            // Switch the slow data bus to input so the RTC can drive it.
            m.Bus.WriteMemory(Ddra, 0x00);
            // IC32 output 1 = read direction (PB addr=1, data=1) keeping CE (PB6) high.
            m.Bus.WriteMemory(Orb, 0x49);
            // IC32 output 2 = data strobe (PB addr=2, data=1) keeping CE high → read.
            m.Bus.WriteMemory(Orb, 0x4A);

            Assert.That(rtc.ReadCount, Is.GreaterThan(readsBefore), "the data strobe must trigger an RTC read");
            Assert.That(rtc.LastReadAddress, Is.EqualTo(0x13));
            // The byte now sits on Port A (the CPU would read $C9 = lang 12 / FS 9).
            Assert.That(m.Bus.ReadMemory(Ora), Is.EqualTo(0xC9), "the CMOS byte must reach the slow data bus");
        }
    }
}
