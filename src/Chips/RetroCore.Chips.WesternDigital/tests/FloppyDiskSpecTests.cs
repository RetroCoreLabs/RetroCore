//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The geometry a disk image is given, and the files that are refused.
    /// </summary>
    /// <remarks>
    /// Sources:
    ///  - BBC Micro: BeebWiki, "Acorn DFS disc format" (40 or 80 tracks of ten sectors of 256 bytes, numbered from 0);
    ///    Acorn, "Advanced Disc Filing System User Guide", pages 16 and 100 (16 sectors of 256 bytes; 40 or 80 tracks on
    ///    one side, 80 on two).
    ///  - JVC: Tim Lindner, "JVC - The Jeff Vavasour Color Computer Disk Image format".
    ///  - VDK: the Dragon Archive, "Tape\Disk Preservation", "VDK File Format".
    ///  - OS-9: Microware, "OS-9 System Programmer's Manual", section 6.1.1; Tandy, "OS-9 Technical Reference", page 5-16.
    ///  - TIKI-100: technical handbook, section 3.6, for 40 tracks and sectors of 128 or 512 bytes. The number of sectors
    ///    and the disks with two sides are those of the disks in use; no document was found for them.
    /// The boot sector of the Atari ST has its own tests.
    /// </remarks>
    [TestFixture]
    public class FloppyDiskSpecTests
    {
        private static string Identify(string extension, byte[] image, out bool isKnown)
        {
            ImageStore store = new ImageStore(image);
            string name = "disk" + extension;
            WD17XXFDC fdc = new WD17XXFDC(chip: ChipType.FD1793);
            fdc.SetReady(true);
            fdc.WireStorageCallbacks("floppy0", store.Read, store.Write, (id, unit) => true,
                (id, unit) => new DeviceInfo { FilePath = name, Size = image.Length, IsReadOnly = false });
            isKnown = fdc.InsertMountedFloppy();
            return fdc.DebugGeometry;
        }

        private sealed class ImageStore
        {
            private readonly byte[] _image;

            internal ImageStore(byte[] image)
            {
                _image = image;
            }

            internal byte[] Read(string id, int unit, long position, int count)
            {
                byte[] bytes = new byte[count];
                long available = System.Math.Min(count, _image.Length - position);
                if (available > 0) System.Array.Copy(_image, position, bytes, 0, available);
                return bytes;
            }

            internal void Write(string id, int unit, long position, byte[] bytes)
            {
                System.Array.Copy(bytes, 0, _image, position, bytes.Length);
            }
        }

        private static void Check(string extension, byte[] image, int tracks, int sides, int sectors, int size, int first, int header = 0)
        {
            string geometry = Identify(extension, image, out bool isKnown);
            Assert.That(isKnown, Is.True, extension + " of " + image.Length);
            Assert.That(geometry, Does.StartWith("trk=" + tracks + " sides=" + (sides - 1) + " sec=" + sectors + " secsize=" + size + " first=" + first + " hdr=" + header + " "));
        }

        private static void Refused(string extension, byte[] image)
        {
            Identify(extension, image, out bool isKnown);
            Assert.That(isKnown, Is.False, extension + " of " + image.Length);
        }

        [TestCase(".ssd", 102400, 40, 1, 10)]
        [TestCase(".ssd", 204800, 80, 1, 10)]
        [TestCase(".dsd", 204800, 40, 2, 10)]
        [TestCase(".dsd", 409600, 80, 2, 10)]
        [TestCase(".adf", 163840, 40, 1, 16)]
        [TestCase(".adf", 327680, 80, 1, 16)]
        [TestCase(".adm", 327680, 80, 1, 16)]
        [TestCase(".adf", 655360, 80, 2, 16)]
        [TestCase(".adl", 655360, 80, 2, 16)]
        public void BbcMicro(string extension, int length, int tracks, int sides, int sectors)
        {
            Check(extension, new byte[length], tracks, sides, sectors, 256, 0);
        }

        /// <summary>
        /// A file that stops inside a track has that track. No document tells of such files.
        /// </summary>
        [TestCase(256, 1)]
        [TestCase(2560, 1)]
        [TestCase(2561, 2)]
        [TestCase(80000, 32)]
        public void BbcMicro_ShortFile(int length, int tracks)
        {
            Check(".ssd", new byte[length], tracks, 1, 10, 256, 0);
        }

        [TestCase(".dsk", 92160, 40, 1, 18, 128)]
        [TestCase(".dsk", 204800, 40, 1, 10, 512)]
        [TestCase(".dsk", 409600, 40, 2, 10, 512)]
        [TestCase(".dsk", 819200, 80, 2, 10, 512)]
        [TestCase(".tiki", 409600, 40, 2, 10, 512)]
        [TestCase(".d81", 819200, 80, 2, 10, 512)]
        public void ByLength(string extension, int length, int tracks, int sides, int sectors, int size)
        {
            Check(extension, new byte[length], tracks, sides, sectors, size, 1);
        }

        /// <summary>
        /// Without a header: 18 sectors of 256 bytes on one side, numbered from 1.
        /// </summary>
        [TestCase(".dsk", 161280, 35)]
        [TestCase(".dsk", 184320, 40)]
        [TestCase(".jvc", 184320, 40)]
        [TestCase(".dsk", 368640, 80)]
        [TestCase(".dsk", 256, 1)]
        public void Jvc_WithoutAHeader(string extension, int length, int tracks)
        {
            Check(extension, new byte[length], tracks, 1, 18, 256, 1);
        }

        private static byte[] Jvc(int body, params byte[] header)
        {
            byte[] image = new byte[header.Length + body];
            header.CopyTo(image, 0);
            return image;
        }

        /// <summary>
        /// Each byte of the header changes one thing, and a header that ends before it leaves the default.
        /// </summary>
        [Test]
        public void Jvc_Header()
        {
            Check(".dsk", Jvc(40 * 10 * 256, 10), 40, 1, 10, 256, 1, 1);
            Check(".dsk", Jvc(2 * 40 * 18 * 256, 18, 2), 40, 2, 18, 256, 1, 2);
            Check(".dsk", Jvc(40 * 9 * 512, 9, 1, 2), 40, 1, 9, 512, 1, 3);
            Check(".dsk", Jvc(2 * 80 * 5 * 1024, 5, 2, 3), 80, 2, 5, 1024, 1, 3);
            Check(".dsk", Jvc(40 * 16 * 128, 16, 1, 0, 0), 40, 1, 16, 128, 0, 4);
            Check(".jvc", Jvc(40 * 18 * 256, 18, 1, 1, 7, 0), 40, 1, 18, 256, 7, 5);
        }

        /// <summary>
        /// No sectors, more than two sides, a size code over 3, the attribute flag, and more tracks than the register counts.
        /// </summary>
        [Test]
        public void Jvc_Refused()
        {
            Refused(".dsk", Jvc(184320, 0));
            Refused(".dsk", Jvc(184320, 18, 0));
            Refused(".dsk", Jvc(184320, 18, 3));
            Refused(".dsk", Jvc(184320, 18, 1, 4));
            Refused(".dsk", Jvc(184320, 18, 1, 33));
            Refused(".dsk", Jvc(184320, 18, 1, 1, 1, 1));
            Refused(".dsk", Jvc(0, 18, 1));
            Refused(".dsk", new byte[256 * 4608]);
            Refused(".dsk", new byte[300 * 4608]);
            Check(".dsk", new byte[255 * 4608], 255, 1, 18, 256, 1);
        }

        private static byte[] Os9(int length, int total, int track, int format, int trackAgain)
        {
            byte[] image = new byte[length];
            image[0] = (byte)(total >> 16);
            image[1] = (byte)(total >> 8);
            image[2] = (byte)total;
            image[3] = (byte)track;
            image[0x10] = (byte)format;
            image[0x11] = (byte)(trackAgain >> 8);
            image[0x12] = (byte)trackAgain;
            return image;
        }

        [Test]
        public void Os9_IdentificationSector()
        {
            Check(".dsk", Os9(368640, 1440, 18, 3, 18), 40, 2, 18, 256, 1);
            Check(".dsk", Os9(368640, 1440, 18, 2, 18), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(40 * 16 * 256, 640, 16, 0, 16), 40, 1, 16, 256, 1);
            Check(".dsk", Os9(300 * 256, 1440, 18, 3, 18), 40, 2, 18, 256, 1);
        }

        /// <summary>
        /// Numbers that do not agree with each other or with the file are not an identification sector.
        /// </summary>
        [Test]
        public void Os9_NumbersThatDoNotAgree()
        {
            Check(".dsk", Os9(368640, 1440, 18, 3, 17), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(368640, 1440, 18, 3, 0x112), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(368640, 1439, 18, 3, 18), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(368640, 1441, 18, 3, 18), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(368640, 1404, 18, 3, 18), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(368640, 0, 18, 3, 18), 80, 1, 18, 256, 1);
            Check(".dsk", Os9(368640, 1440, 0, 3, 0), 80, 1, 18, 256, 1);
        }

        private static byte[] Vdk(int body, int header, byte tracks, byte sides, byte flags = 0, byte compression = 0)
        {
            byte[] image = new byte[header + body];
            byte[] start = { (byte)'d', (byte)'k', (byte)header, (byte)(header >> 8), 0x10, 0x10, 0, 0, tracks, sides, flags, compression };
            start.CopyTo(image, 0);
            return image;
        }

        [Test]
        public void Vdk_Header()
        {
            Check(".vdk", Vdk(184320, 12, 40, 1), 40, 1, 18, 256, 1, 12);
            Check(".vdk", Vdk(737280, 256, 80, 2), 80, 2, 18, 256, 1, 256);
            Check(".dsk", Vdk(184320, 12, 40, 1), 40, 1, 18, 256, 1, 12);

            // The length is one of the table, the header says otherwise.
            Check(".vdk", Vdk(204800 - 12, 12, 45, 1), 45, 1, 18, 256, 1, 12);

            Refused(".vdk", Vdk(184320, 12, 0, 1));
            Refused(".vdk", Vdk(184320, 12, 40, 3));
            Refused(".vdk", Vdk(184320, 12, 40, 1, 0, 1));
            Refused(".vdk", new byte[184320]);
        }

        /// <summary>
        /// Bit 0 of the flags is write protect.
        /// </summary>
        [TestCase(0, 0)]
        [TestCase(1, 0x40)]
        public void Vdk_WriteProtect(byte flags, int status)
        {
            WD17XXFDC fdc = new WD17XXFDC(chip: ChipType.FD1793);
            FloppyTestHarness.WireInMemory(fdc, Vdk(184320, 12, 40, 1, flags), "disk.vdk", writeProtected: false);
            fdc.Write(0, 0x00);
            Assert.That(fdc.Read(0) & 0x40, Is.EqualTo(status));
        }

        [TestCase(".ssd", 0)]
        [TestCase(".ssd", 255)]
        [TestCase(".dsk", 0)]
        [TestCase(".st", 0)]
        [TestCase(".st", 1000)]
        [TestCase(".st", 51200)]
        [TestCase(".img", 51200)]
        [TestCase(".ssd", 1000000)]
        [TestCase(".adl", 1000000)]
        [TestCase(".bin", 184320)]
        [TestCase("", 1000)]
        [TestCase(".xyz", 204801)]
        public void NoDisk(string extension, int length)
        {
            Refused(extension, new byte[length]);
        }

        /// <summary>
        /// A disk of the Atari ST with one side and ten sectors has as many bytes as one of the TIKI-100 with two sides.
        /// The extension <c>.st</c> says which it is.
        /// </summary>
        [Test]
        public void AtariSt_IsNotTakenForAnotherDisk()
        {
            Check(".st", new byte[409600], 80, 1, 10, 512, 1);
            Check(".msa", new byte[409600], 80, 1, 10, 512, 1);
            Check(".img", new byte[409600], 40, 2, 10, 512, 1);
            Check(".st", new byte[737280], 80, 2, 9, 512, 1);
            Check(".img", new byte[368640], 80, 1, 9, 512, 1);
        }

        /// <summary>
        /// A disk with no geometry is not put in the drive, and a drive keeps the one it has.
        /// </summary>
        [Test]
        public void DiskWithoutAGeometry()
        {
            FloppyDisk disk = new FloppyDisk { extensionName = ".DSK", fileSize = 184320 };
            Assert.That(disk.IsValid(), Is.False);
            WD17XXFDC fdc = new WD17XXFDC(chip: ChipType.FD1793);
            Assert.That(fdc.InsertFloppy(disk), Is.False);
            Assert.That(fdc.DebugGeometry, Is.EqualTo("none"));

            Assert.That(disk.AutoidentifyConfig(), Is.True);
            Assert.That(disk.IsValid(), Is.True);
            Assert.That(fdc.InsertFloppy(disk), Is.True);
            Assert.That(fdc.DebugGeometry, Does.StartWith("trk=40 "));
            disk.actualSectorSize = 100;
            Assert.That(disk.IsValid(), Is.False);
            disk.actualSectorSize = 256;
            disk.actualSides = 2;
            Assert.That(disk.IsValid(), Is.False);
        }

        /// <summary>
        /// Sectors are written where they are read: behind the header, side after side, track after track.
        /// </summary>
        [Test]
        public void PlaceOfASector()
        {
            byte[] image = Jvc(2 * 40 * 18 * 256, 18, 2);
            WD17XXFDC fdc = new WD17XXFDC(chip: ChipType.FD1797);
            fdc.SetReady(true);
            FloppyTestHarness.WireInMemory(fdc, image, "disk.dsk", writeProtected: false);
            fdc.Write(3, 7);
            fdc.Write(0, 0x10);
            fdc.Write(2, 4);
            fdc.Write(0, 0xAA);
            for (int i = 0; i < 256; i++) fdc.Write(3, 0x5A);

            int place = 2 + ((7 * 2 + 1) * 18 + 3) * 256;
            Assert.That(image[place - 1], Is.Zero);
            Assert.That(image[place], Is.EqualTo(0x5A));
            Assert.That(image[place + 255], Is.EqualTo(0x5A));
            Assert.That(image[place + 256], Is.Zero);
        }
    }
}
