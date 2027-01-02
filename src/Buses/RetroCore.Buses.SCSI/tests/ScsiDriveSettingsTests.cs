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
    /// The two settings of a drive that turn a rule of the standard off: unit attention and the
    /// check of the logical unit. They live in the drive configuration, a preset can turn them off,
    /// and the factory hands them to the drive it makes.
    /// </summary>
    /// <remarks>
    /// The rules themselves are in ANSI X3.131-1994 7.9, page 83 (unit attention) and 7.5.3, page 75
    /// (a logical unit the target has not). That they can be turned off is a rule of this program.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    [NonParallelizable]
    public class ScsiDriveSettingsTests
    {
        /// <summary>
        /// A new configuration has both rules on, as the standard has them.
        /// </summary>
        [Test]
        public void ANewConfiguration_HasBothRulesOn()
        {
            SCSIDeviceConfig config = new();

            Assert.That(config.UnitAttention, Is.True);
            Assert.That(config.ChecksLogicalUnit, Is.True);
        }

        /// <summary>
        /// A copy of a configuration keeps both settings.
        /// </summary>
        [Test]
        public void ACopy_KeepsBothSettings()
        {
            SCSIDeviceConfig config = new() { UnitAttention = false, ChecksLogicalUnit = false };

            SCSIDeviceConfig copy = config.Clone();

            Assert.That(copy.UnitAttention, Is.False);
            Assert.That(copy.ChecksLogicalUnit, Is.False);
        }

        /// <summary>
        /// Both settings can be read and set by their names, like every other setting of a drive.
        /// </summary>
        /// <param name="key">
        /// The name of the setting.
        /// </param>
        [TestCase("UnitAttention")]
        [TestCase("ChecksLogicalUnit")]
        public void ASetting_IsReadAndSetByItsName(string key)
        {
            SCSIDeviceConfig config = new();

            Assert.That(config.GetConfigKeys(), Does.Contain(key));
            Assert.That(config.GetValue(key), Is.EqualTo("True"));
            Assert.That(config.SetValue(key, "false"), Is.True);
            Assert.That(config.GetValue(key), Is.EqualTo("False"));
            Assert.That(config.SetValue(key, "no"), Is.False, "not a truth value");
            Assert.That(config.GetValue(key), Is.EqualTo("False"));
        }

        /// <summary>
        /// The tape presets have both rules off; the disk and CD-ROM presets have them on. The
        /// Adaptec ACB-4000 preset has unit attention off and the unit check on.
        /// </summary>
        /// <param name="preset">
        /// The name of the preset.
        /// </param>
        /// <param name="unitAttention">
        /// The value of the unit attention setting.
        /// </param>
        /// <param name="checksLogicalUnit">
        /// The value of the unit check setting.
        /// </param>
        [TestCase("GenericTape", false, false)]
        [TestCase("QIC150Tape", false, false)]
        [TestCase("EmulexMT02", false, false)]
        [TestCase("EmulexMT02_NetBSD", false, false)]
        [TestCase("TME_Tape", false, false)]
        [TestCase("Sun3Disk", true, true)]
        [TestCase("AdaptecACB4000", false, true)]
        [TestCase("GenericCDROM", true, true)]
        public void APreset_HasTheSettingsOfItsDrive(string preset, bool unitAttention, bool checksLogicalUnit)
        {
            SCSIDeviceConfig config = SCSIDevicePresets.GetPreset(preset)!;

            Assert.That(config.UnitAttention, Is.EqualTo(unitAttention));
            Assert.That(config.ChecksLogicalUnit, Is.EqualTo(checksLogicalUnit));
        }

        /// <summary>
        /// The factory hands both settings to the drive it makes. A drive made with unit attention
        /// off has no condition waiting, although it was just switched on.
        /// </summary>
        /// <param name="value">
        /// The value of both settings in the configuration.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void TheFactory_HandsBothSettingsToTheDrive(bool value)
        {
            SCSIDeviceCreator? before = SCSIDeviceFactory.HardDiskFactory;
            SCSIDeviceFactory.HardDiskFactory = MakeHandTarget;
            try
            {
                SCSIDeviceConfig config = new()
                {
                    DeviceType = SCSIDeviceType.HardDisk,
                    UnitAttention = value,
                    ChecksLogicalUnit = value,
                };

                SCSIFullDevice drive = SCSIDeviceFactory.Create(new SCSIBus(), 3, 0, config);

                Assert.That(drive.UnitAttention, Is.EqualTo(value));
                Assert.That(drive.ChecksLogicalUnit, Is.EqualTo(value));
                Assert.That(drive.UnitAttentionWaits, Is.EqualTo(value));
            }
            finally
            {
                SCSIDeviceFactory.HardDiskFactory = before;
            }
        }

        private static SCSIFullDevice MakeHandTarget(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
        {
            return new HandTarget(bus, scsiId);
        }
    }
}
