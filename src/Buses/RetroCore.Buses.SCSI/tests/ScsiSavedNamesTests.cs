//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Buses.SCSI.Tests
{
    /// <summary>
    /// Names that stand in saved settings and that a user types are read for ever, whatever the members are
    /// called in the code.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiSavedNamesTests
    {
        /// <summary>
        /// A drive is found by the name of its preset, and the list of presets shows that name.
        /// </summary>
        /// <param name="name">
        /// The name as it stands in saved settings.
        /// </param>
        [TestCase("Micropolis1375")]
        [TestCase("Micropolis1375_ND")]
        [TestCase("Micropolis1355")]
        [TestCase("SeagateST225N")]
        [TestCase("Sun3Disk")]
        [TestCase("GenericDisk")]
        [TestCase("GenericCDROM")]
        [TestCase("AppleCDSC")]
        [TestCase("GenericSCSIFloppy")]
        [TestCase("AdaptecACB4000")]
        [TestCase("EmulexMT02")]
        [TestCase("EmulexMT02_NetBSD")]
        [TestCase("TME_Disk")]
        [TestCase("TME_CDROM")]
        [TestCase("TME_Tape")]
        [TestCase("GenericTape")]
        [TestCase("QIC150Tape")]
        public void Preset_IsFoundByItsSavedName(string name)
        {
            Assert.That(SCSIDevicePresets.GetPreset(name), Is.Not.Null);
            Assert.That(SCSIDevicePresets.GetPresetNames(), Does.Contain(name));
        }

        /// <summary>
        /// A setting has the name it always had, and takes back the text it shows.
        /// </summary>
        /// <param name="key">
        /// The name of the setting.
        /// </param>
        [TestCase("DeviceType")]
        [TestCase("Removable")]
        [TestCase("Cylinders")]
        [TestCase("Heads")]
        [TestCase("SectorsPerTrack")]
        [TestCase("SectorBytes")]
        [TestCase("Vendor")]
        [TestCase("Product")]
        [TestCase("Revision")]
        [TestCase("ScsiVersion")]
        [TestCase("ResponseFormat")]
        [TestCase("AppleModePage30")]
        [TestCase("SupportLun")]
        [TestCase("RotationRateRPM")]
        [TestCase("ByteTransferNs")]
        [TestCase("SeekTimeMs")]
        [TestCase("NoInquiry")]
        [TestCase("NonExtendedSense")]
        [TestCase("DensityCode")]
        [TestCase("WriteProtected")]
        [TestCase("FixedBlockOnly")]
        [TestCase("DriveStatusInSense")]
        [TestCase("CapacityFromImage")]
        [TestCase("ShortSenseLength")]
        [TestCase("MicropolisVendorCommands")]
        [TestCase("UnitAttention")]
        [TestCase("ChecksLogicalUnit")]
        public void Setting_TakesBackTheTextItShows(string key)
        {
            SCSIDeviceConfig config = SCSIDevicePresets.Micropolis1375NorskData;
            string shown = config.GetValue(key);

            Assert.That(config.GetConfigKeys(), Does.Contain(key));
            Assert.That(shown, Is.Not.Empty);
            Assert.That(config.SetValue(key, shown), Is.True);
            Assert.That(config.GetValue(key), Is.EqualTo(shown));
        }

        /// <summary>
        /// The kinds of drive are read by the names they always had, in capitals or not.
        /// </summary>
        /// <param name="text">
        /// The name as it stands in saved settings.
        /// </param>
        /// <param name="number">
        /// The device type byte of the INQUIRY data for it.
        /// </param>
        [TestCase("HardDisk", 0x00)]
        [TestCase("Tape", 0x01)]
        [TestCase("CDROM", 0x05)]
        [TestCase("cdrom", 0x05)]
        [TestCase("OpticalDisk", 0x07)]
        public void DeviceType_IsReadByItsSavedName(string text, int number)
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig();
            Assert.That(config.SetValue("DeviceType", text), Is.True);
            Assert.That((int)config.DeviceType, Is.EqualTo(number));
        }

        /// <summary>
        /// A number is read in every way the repository's number reader knows, and refused when it does not fit.
        /// </summary>
        /// <param name="text">
        /// The number as typed.
        /// </param>
        /// <param name="expected">
        /// The value of the setting afterwards, or -1 when the text has to be refused.
        /// </param>
        [TestCase("512", 512)]
        [TestCase(" 512 ", 512)]
        [TestCase("0x200", 512)]
        [TestCase("01000", 512)]
        [TestCase("65535", 65535)]
        [TestCase("65536", -1)]
        [TestCase("-1", -1)]
        [TestCase("", -1)]
        public void Number_IsReadInEverySpelling(string text, int expected)
        {
            SCSIDeviceConfig config = new SCSIDeviceConfig { SectorBytes = 2048 };
            Assert.That(config.SetValue("SectorBytes", text), Is.EqualTo(expected >= 0));
            Assert.That((int)config.SectorBytes, Is.EqualTo(expected >= 0 ? expected : 2048));
        }
    }
}
