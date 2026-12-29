//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Pins what <see cref="IecDeviceFactory"/> offers: every kind id, the order, the address
    /// ranges, the disk file types and the class each kind builds. Saved settings and the
    /// <c>machine.iec.*</c> commands store the kind ids, so none may change by accident.
    /// </summary>
    [TestFixture]
    public class IecDeviceFactoryTests
    {
        /// <summary>The six kinds, in the order the user is shown them, with their descriptors.</summary>
        [Test]
        public void Catalogue_HasEveryKind_InOrder_WithItsDescriptor()
        {
            IReadOnlyList<IecDeviceKindInfo> kinds = IecDeviceFactory.Catalogue;
            Assert.That(kinds.Count, Is.EqualTo(9));

            AssertKind(kinds[0], "1541", "Commodore 1541 (HLE)", IecDeviceCategory.Drive, 8, 11, false, ".d64");
            AssertKind(kinds[1], "1571", "Commodore 1571 (HLE)", IecDeviceCategory.Drive, 8, 11, false, ".d64", ".d71");
            AssertKind(kinds[2], "1581", "Commodore 1581 (HLE)", IecDeviceCategory.Drive, 8, 11, false, ".d81");
            AssertKind(kinds[3], "lle1571", "Commodore 1571 (genuine ROM / LLE)", IecDeviceCategory.Drive, 8, 11, false, ".d64", ".d71", ".g64");
            AssertKind(kinds[4], "lle1581", "Commodore 1581 (genuine ROM / LLE)", IecDeviceCategory.Drive, 8, 11, false, ".d81");
            AssertKind(kinds[5], "lle1541", "Commodore 1541 (genuine ROM / LLE)", IecDeviceCategory.Drive, 8, 11, false, ".d64", ".g64");
            AssertKind(kinds[6], "cmdhd", "CMD HD hard drive (real boot ROM)", IecDeviceCategory.Drive, 8, 30, false, ".dhd");
            AssertKind(kinds[7], "dir", "Directory floppy (host folder as disk)", IecDeviceCategory.Drive, 8, 11, true, ".d64", ".d71", ".d81");
            AssertKind(kinds[8], "printer-mps803", "Commodore MPS-803 printer", IecDeviceCategory.Printer, 4, 7, false);
        }

        /// <summary>The public id constants are the catalogue ids.</summary>
        [Test]
        public void KindIdConstants_AreTheCatalogueIds()
        {
            Assert.That(IecDeviceFactory.Kind1541, Is.EqualTo("1541"));
            Assert.That(IecDeviceFactory.Kind1571, Is.EqualTo("1571"));
            Assert.That(IecDeviceFactory.Kind1581, Is.EqualTo("1581"));
            Assert.That(IecDeviceFactory.KindLle1571, Is.EqualTo("lle1571"));
            Assert.That(IecDeviceFactory.KindLle1541, Is.EqualTo("lle1541"));
            Assert.That(IecDeviceFactory.KindLle1581, Is.EqualTo("lle1581"));
            Assert.That(IecDeviceFactory.KindCmdHd, Is.EqualTo("cmdhd"));
            Assert.That(IecDeviceFactory.KindDir, Is.EqualTo("dir"));
            Assert.That(IecDeviceFactory.KindPrinterMps803, Is.EqualTo("printer-mps803"));
        }

        /// <summary>Each kind builds its own class at the device number asked for.</summary>
        [TestCase("1541", 8, typeof(IECDiskDrive), 1)]
        [TestCase("1571", 9, typeof(IECDiskDrive), 1)]
        [TestCase("1581", 10, typeof(IECDiskDrive), 1)]
        [TestCase("dir", 11, typeof(IECDiskDrive), 1)]
        [TestCase("lle1571", 9, typeof(Lle1571Drive), Lle1571Drive.RomImageSize)]
        [TestCase("lle1541", 10, typeof(Lle1541Drive), Lle1541Drive.RomImageSize)]
        [TestCase("lle1581", 9, typeof(Lle1581Drive), Lle1581Drive.RomImageSize)]
        [TestCase("printer-mps803", 4, typeof(IECPrinter), 1)]
        public void Create_BuildsTheKindsClass_AtTheDeviceNumber(string kindId, int deviceNumber, Type expected, int romSize)
        {
            // A real-ROM drive is built only on ROM bytes of the drive's ROM size (see
            // Create_RealRomDrive_RomOfTheWrongSize_IsRefused). Bytes are handed in, all zero,
            // so the test stays away from the user's data folder; the other kinds do not read them.
            IecDeviceOptions options = new IecDeviceOptions { RomBytes = new byte[romSize] };
            IECDevice device = IecDeviceFactory.Create(kindId, deviceNumber, options);
            Assert.That(device, Is.InstanceOf(expected));
            Assert.That(device.DeviceNumber, Is.EqualTo(deviceNumber));
        }

        /// <summary>
        /// No real-ROM floppy drive is built on ROM bytes of the wrong size: the factory
        /// throws and names the drive and both sizes.
        /// </summary>
        [TestCase("lle1571", "1571")]
        [TestCase("lle1541", "1541")]
        [TestCase("lle1581", "1581")]
        [TestCase("cmdhd", "CMD HD")]
        public void Create_RealRomDrive_RomOfTheWrongSize_IsRefused(string kindId, string model)
        {
            IecDeviceOptions options = new IecDeviceOptions { RomBytes = new byte[1] };
            ArgumentException? thrown = Assert.Throws<ArgumentException>(() => IecDeviceFactory.Create(kindId, 9, options));
            Assert.That(thrown!.Message, Does.Contain(model));
            Assert.That(thrown.Message, Does.Contain("1 bytes"));
        }

        /// <summary>
        /// The <c>cmdhd</c> kind builds a CMD HD labelled with the device number asked for, on
        /// the disk file of the options: a file that is not there is made in the size of the
        /// model named, and a second drive on the same path opens that file as it is.
        /// </summary>
        [Test]
        public void Create_CmdHd_MakesTheDiskFileOfTheModel_AndOpensItAgain()
        {
            // The drive makes its SCSI disk through the SCSI bus factory (a machine registers
            // the disk model before it attaches the kind).
            RetroCore.Devices.SCSI.SCSIConfigurableHDDRegistration.Register();
            string folder = Path.Combine(Path.GetTempPath(), "rc-cmdhd-kind-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                IecDeviceOptions options = new IecDeviceOptions();
                options.RomBytes = new byte[CmdHdDrive.RomImageSize];     // empty, so no look in the data folder
                options.HardDiskPath = Path.Combine(folder, "disk" + CmdHdDiskImage.FileExtension);
                options.HardDiskModel = "HD-20";

                using (CmdHdDrive drive = (CmdHdDrive)IecDeviceFactory.Create("cmdhd", 12, options))
                {
                    Assert.That(drive.DeviceNumber, Is.EqualTo(12));
                    Assert.That(drive.Image, Is.Not.Null, "the drive has the disk of the options");
                    Assert.That(drive.Image!.SectorCount, Is.EqualTo(CmdHdDiskImage.SectorsOf(CmdHdModel.Hd20)));
                }
                Assert.That(new FileInfo(options.HardDiskPath).Length, Is.EqualTo(CmdHdDiskImage.BytesOf(CmdHdModel.Hd20)), "the file made");

                // The file is there now: the model named no longer matters.
                options.HardDiskModel = "HD-40";
                using (CmdHdDrive again = (CmdHdDrive)IecDeviceFactory.Create("cmdhd", 30, options))
                {
                    Assert.That(again.DeviceNumber, Is.EqualTo(30));
                    Assert.That(again.Image!.SectorCount, Is.EqualTo(CmdHdDiskImage.SectorsOf(CmdHdModel.Hd20)));
                }

                // No path: a drive with no disk.
                using (CmdHdDrive empty = (CmdHdDrive)IecDeviceFactory.Create("cmdhd", 12, new IecDeviceOptions { RomBytes = new byte[CmdHdDrive.RomImageSize] }))
                {
                    Assert.That(empty.Image, Is.Null);
                }
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>The three plain drives differ by drive model.</summary>
        [Test]
        public void Create_PlainDrives_GetTheirDriveModel()
        {
            Assert.That(((IECDiskDrive)IecDeviceFactory.Create("1541", 8, IecDeviceOptions.None)).Model, Is.EqualTo(DriveModel.Vic1541));
            Assert.That(((IECDiskDrive)IecDeviceFactory.Create("1571", 8, IecDeviceOptions.None)).Model, Is.EqualTo(DriveModel.Vic1571));
            Assert.That(((IECDiskDrive)IecDeviceFactory.Create("1581", 8, IecDeviceOptions.None)).Model, Is.EqualTo(DriveModel.Vic1581));
            Assert.That(((IECDiskDrive)IecDeviceFactory.Create("dir", 8, IecDeviceOptions.None)).Model, Is.EqualTo(DriveModel.Vic1541));
        }

        /// <summary>Lookup ignores case; an unknown id is not found and cannot be built.</summary>
        [Test]
        public void Lookup_IgnoresCase_AndRejectsUnknownIds()
        {
            Assert.That(IecDeviceFactory.TryGetKind("LLE1571", out IecDeviceKindInfo? info), Is.True);
            Assert.That(info!.KindId, Is.EqualTo("lle1571"));
            Assert.That(IecDeviceFactory.TryGetKind("1551", out info), Is.False);
            Assert.That(info, Is.Null);
            Assert.That(() => IecDeviceFactory.Create("1551", 8, IecDeviceOptions.None), Throws.ArgumentException);
        }

        /// <summary>A device number outside the kind's range is refused.</summary>
        [Test]
        public void Create_RefusesADeviceNumberOutsideTheKindsRange()
        {
            Assert.That(() => IecDeviceFactory.Create("1541", 4, IecDeviceOptions.None), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => IecDeviceFactory.Create("printer-mps803", 8, IecDeviceOptions.None), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        /// <summary>Only the real-ROM 1571 and 1581 ask for the C128 burst lines.</summary>
        [Test]
        public void NeedsBurstWiring_IsTrueOnlyForTheRealRom1571And1581()
        {
            IReadOnlyList<IecDeviceKindInfo> kinds = IecDeviceFactory.Catalogue;
            for (int i = 0; i < kinds.Count; i++)
            {
                bool expected = kinds[i].KindId == "lle1571" || kinds[i].KindId == "lle1581";
                Assert.That(IecDeviceFactory.NeedsBurstWiring(kinds[i].KindId), Is.EqualTo(expected), kinds[i].KindId);
            }
            Assert.That(IecDeviceFactory.NeedsBurstWiring("Lle1571"), Is.True, "case ignored");
            Assert.That(IecDeviceFactory.NeedsBurstWiring("nothing"), Is.False);
        }

        /// <summary>The three real-ROM drive kinds, and no other kind, are real-ROM drives.</summary>
        [Test]
        public void IsRealRomDrive_IsTrueForTheLleKindsOnly()
        {
            IReadOnlyList<IecDeviceKindInfo> kinds = IecDeviceFactory.Catalogue;
            for (int i = 0; i < kinds.Count; i++)
            {
                bool expected = kinds[i].KindId == "lle1571" || kinds[i].KindId == "lle1541" || kinds[i].KindId == "lle1581"
                    || kinds[i].KindId == "cmdhd";
                Assert.That(IecDeviceFactory.IsRealRomDrive(kinds[i].KindId), Is.EqualTo(expected), kinds[i].KindId);
            }
            Assert.That(IecDeviceFactory.IsRealRomDrive("LLE1541"), Is.True, "case ignored");
            Assert.That(IecDeviceFactory.IsRealRomDrive("nothing"), Is.False);
        }

        private static void AssertKind(IecDeviceKindInfo kind, string id, string name, IecDeviceCategory category,
            int min, int max, bool folder, params string[] extensions)
        {
            Assert.Multiple(() =>
            {
                Assert.That(kind.KindId, Is.EqualTo(id));
                Assert.That(kind.DisplayName, Is.EqualTo(name), id);
                Assert.That(kind.Category, Is.EqualTo(category), id);
                Assert.That(kind.MinAddress, Is.EqualTo(min), id);
                Assert.That(kind.MaxAddress, Is.EqualTo(max), id);
                Assert.That(kind.SupportsFolderMount, Is.EqualTo(folder), id);
                Assert.That(kind.FileExtensions, Is.EqualTo(extensions), id);
            });
        }
    }
}
