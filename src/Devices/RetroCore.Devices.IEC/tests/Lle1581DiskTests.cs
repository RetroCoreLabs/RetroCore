//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The real-ROM 1581 working on a <c>.d81</c> image, driven over the serial bus the way
    /// a computer drives it: directory, LOAD, SAVE, block read and write, memory commands.
    /// The image is made and checked with the repository's own file-level
    /// <see cref="D81DiskImage"/>, so ROM and image code check each other.
    /// </summary>
    /// <remarks>
    /// One drive is powered on for the whole class and each test puts its own disk in: the
    /// ROM's power-on self test is 1.5 s of drive time, which would otherwise be paid by
    /// every test. A test that fails may leave the bus or the drive half way through
    /// something, so after a failed test the next one gets a newly powered-on drive.
    /// </remarks>
    [TestFixture]
    [Category(Lle1581TestHost.SlowCategory)]
    public class Lle1581DiskTests
    {
        // ── The shared drive ──

        private Lle1581TestHost? _shared;

        [TearDown]
        public void ForgetTheDriveAfterAFailure()
        {
            if (TestContext.CurrentContext.Result.Outcome.Status != NUnit.Framework.Interfaces.TestStatus.Passed)
            {
                _shared = null;
            }
        }

        // The powered-on drive, with the disk of the test before taken out and the status
        // channel read empty.
        private Lle1581TestHost PoweredOnDrive()
        {
            if (_shared == null)
            {
                _shared = new Lle1581TestHost();
                _shared.WaitForIdle();
            }
            else
            {
                _shared.Drive.Eject();
            }
            _shared.ReadStatus();
            return _shared;
        }

        // ── Directory and LOAD ──

        [Test]
        public void Directory_OfADiskMadeByTheImageCode_ListsNameIdFilesAndBlocksFree()
        {
            byte[] image = SyntheticD81.BuildEmpty("TESTDISK", "7A");
            D81DiskImage files = new D81DiskImage(image);
            Assert.That(files.WriteFile("HELLO", SyntheticD81.Pattern(300, 1)), Is.True);
            Assert.That(files.WriteFile("SECOND FILE", SyntheticD81.Pattern(5000, 2)), Is.True);

            Lle1581TestHost host = PoweredOnDrive();
            host.Drive.MountBytes(image);
            host.WaitForIdle();

            string listing = DirectoryText(host.Load("$"));

            Assert.That(listing, Does.Contain("0 \"TESTDISK        \" 7A 3D"));
            // machine.iec.state counts tracks as the DOS does: the directory is on track 40.
            Assert.That(host.Drive.ReadDriveState().Track, Is.EqualTo(D81PhysicalDisk.DirectoryTrack));
            Assert.That(listing, Does.Contain("2    \"HELLO\"            PRG"));
            Assert.That(listing, Does.Contain("20   \"SECOND FILE\"      PRG"));
            Assert.That(listing, Does.Contain((3160 - 22) + " BLOCKS FREE."));
            Assert.That(files.BlocksFree, Is.EqualTo(3160 - 22), "the image code counts the same");
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
        }

        [Test]
        public void Load_AFileOfManyBlocks_GivesItsBytes()
        {
            // 12000 bytes is 48 blocks: more than the 40 blocks of one track, so the file
            // runs over both sides of track 1 and on to track 2.
            byte[] data = SyntheticD81.Pattern(12000, 3);
            byte[] image = SyntheticD81.BuildEmpty("LOADTEST", "LT");
            Assert.That(new D81DiskImage(image).WriteFile("BIGFILE", data), Is.True);

            Lle1581TestHost host = PoweredOnDrive();
            host.Drive.MountBytes(image);
            host.WaitForIdle();

            byte[] loaded = host.Load("BIGFILE");

            Assert.That(loaded, Is.EqualTo(data));
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
        }

        [Test]
        public void Load_AFileThatIsNotThere_GivesNothingAndStatus62()
        {
            Lle1581TestHost host = PoweredOnDrive();
            host.Drive.MountBytes(SyntheticD81.BuildEmpty("EMPTY", "EM"));
            host.WaitForIdle();

            byte[] loaded = host.Load("NOSUCHFILE");

            Assert.That(loaded.Length, Is.EqualTo(0));
            Assert.That(host.ReadStatus(), Is.EqualTo("62, FILE NOT FOUND,00,00"));
        }

        // ── SAVE ──

        [Test]
        public void Save_ThenTheImageFileReadAfresh_HoldsTheFile()
        {
            string folder = NewWorkFolder();
            try
            {
                string path = Path.Combine(folder, "save.d81");
                File.WriteAllBytes(path, SyntheticD81.BuildEmpty("SAVETEST", "SV"));
                byte[] data = SyntheticD81.Pattern(4000, 4);

                Lle1581TestHost host = PoweredOnDrive();
                host.Drive.MountFile(path);
                host.WaitForIdle();
                host.Save("NEWFILE", data);
                Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));

                // The drive keeps the disk; only the ROM's own track cache is given time.
                Assert.That(host.Drive.SettleWrites(), Is.True, "the ROM put its activity light out");

                D81DiskImage fresh = new D81DiskImage(File.ReadAllBytes(path));
                Assert.That(fresh.ReadFile("NEWFILE"), Is.EqualTo(data));
                Assert.That(fresh.BlocksFree, Is.EqualTo(3160 - 16));

                // And the drive reads its own file back.
                Assert.That(host.Load("NEWFILE"), Is.EqualTo(data));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void Save_ThenEjectAtOnce_NothingIsLost()
        {
            string folder = NewWorkFolder();
            try
            {
                string path = Path.Combine(folder, "eject.d81");
                File.WriteAllBytes(path, SyntheticD81.BuildEmpty("EJECTTEST", "EJ"));
                byte[] data = SyntheticD81.Pattern(700, 5);

                Lle1581TestHost host = PoweredOnDrive();
                host.Drive.MountFile(path);
                host.WaitForIdle();
                host.Save("LASTWORDS", data);

                // No status read, no waiting: the disk is taken out right after the last
                // bus byte, while the ROM still holds the changed track in its cache.
                host.Drive.Eject();

                D81DiskImage fresh = new D81DiskImage(File.ReadAllBytes(path));
                Assert.That(fresh.ReadFile("LASTWORDS"), Is.EqualTo(data));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void OpenForWriting_OnAWriteProtectedDisk_GivesStatus26AndChangesNothing()
        {
            byte[] image = SyntheticD81.BuildEmpty("PROTECTED", "WP");
            byte[] before = (byte[])image.Clone();

            Lle1581TestHost host = PoweredOnDrive();
            host.Drive.MountBytes(image, readOnly: true);
            host.WaitForIdle();
            // Only the OPEN for writing: the ROM refuses it, and a drive that refused the
            // OPEN does not take data bytes afterwards.
            host.Open(1, "NOWAY");

            // Track 40 sector 3 is the directory sector the ROM wanted to write the new entry to.
            Assert.That(host.ReadStatus(), Is.EqualTo("26, WRITE PROTECT ON,40,03"));
            host.Close(1);
            host.Drive.SettleWrites();
            Assert.That(image, Is.EqualTo(before));
        }

        // ── Block read and write: where a DOS block is in the .d81 file ──

        // First and last track; sectors 0-19 are on the ROM's side 0, 20-39 on its side 1.
        [TestCase(1, 0)]
        [TestCase(1, 1)]
        [TestCase(1, 19)]
        [TestCase(1, 20)]
        [TestCase(1, 39)]
        [TestCase(80, 0)]
        [TestCase(80, 19)]
        [TestCase(80, 20)]
        [TestCase(80, 39)]
        public void BlockRead_U1_GivesTheBytesAtTheD81Offset(int track, int sector)
        {
            byte[] image = SyntheticD81.BuildEmpty("BLOCKS", "BL");
            byte[] block = SyntheticD81.Pattern(256, track * 100 + sector);
            int offset = ((track - 1) * 40 + sector) * 256;
            System.Array.Copy(block, 0, image, offset, 256);

            Lle1581TestHost host = PoweredOnDrive();
            host.Drive.MountBytes(image);
            host.WaitForIdle();
            host.Open(2, "#");
            host.SendCommand("U1 2 0 " + track + " " + sector);
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));

            byte[] read = host.ReadChannel(2, 256);

            Assert.That(read, Is.EqualTo(block));
            Assert.That(host.Drive.SelectedSide, Is.EqualTo(sector < 20 ? 0 : 1), "the side the ROM chose on its port");
            Assert.That(host.Drive.Fdc.HeadTrack, Is.EqualTo(track - 1), "the cylinder the head is on");
            host.Close(2);
        }

        [TestCase(1, 0)]
        [TestCase(1, 20)]
        [TestCase(80, 19)]
        [TestCase(80, 39)]
        public void BlockWrite_U2_PutsTheBytesAtTheD81Offset_AndNowhereElse(int track, int sector)
        {
            byte[] image = SyntheticD81.BuildEmpty("BLOCKS", "BL");
            byte[] before = (byte[])image.Clone();
            byte[] block = SyntheticD81.Pattern(256, track * 100 + sector + 7);
            int offset = ((track - 1) * 40 + sector) * 256;

            Lle1581TestHost host = PoweredOnDrive();
            host.Drive.MountBytes(image);
            host.WaitForIdle();
            host.Open(2, "#");
            host.SendCommand("B-P 2 0");
            host.WriteChannel(2, block);
            host.SendCommand("U2 2 0 " + track + " " + sector);
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
            host.Close(2);
            Assert.That(host.Drive.SettleWrites(), Is.True);

            for (int i = 0; i < image.Length; i++)
            {
                byte expected = i >= offset && i < offset + 256 ? block[i - offset] : before[i];
                if (image[i] != expected)
                {
                    Assert.Fail("Image byte at offset " + i + " is $" + image[i].ToString("X2")
                        + ", expected $" + expected.ToString("X2") + " (block written at offset " + offset + ").");
                }
            }
        }

        // ── Memory commands ──

        [Test]
        public void MemoryWrite_ThenMemoryRead_GivesTheBytesBack()
        {
            Lle1581TestHost host = PoweredOnDrive();
            host.WaitForIdle();
            byte[] data = SyntheticD81.Pattern(32, 8);

            host.SendCommand(MemoryWrite(0x0500, data));
            // The ROM runs a command from its idle loop, after the bus has gone quiet.
            host.Run(20000);
            for (int i = 0; i < data.Length; i++)
            {
                Assert.That(host.Drive.Peek((ushort)(0x0500 + i)), Is.EqualTo(data[i]), "drive RAM byte " + i);
            }
            host.SendCommand(new byte[] { (byte)'M', (byte)'-', (byte)'R', 0x00, 0x05, 32 });
            byte[] read = host.ReadChannel(15, 32);

            Assert.That(read, Is.EqualTo(data));
        }

        [Test]
        public void MemoryRead_OfTheRom_GivesTheRomBytes()
        {
            Lle1581TestHost host = PoweredOnDrive();
            host.WaitForIdle();
            byte[] rom = Lle1581TestHost.RequireRom();

            host.SendCommand(new byte[] { (byte)'M', (byte)'-', (byte)'R', 0x00, 0xC0, 16 });
            byte[] read = host.ReadChannel(15, 16);

            byte[] expected = new byte[16];
            System.Array.Copy(rom, 0xC000 - 0x8000, expected, 0, 16);
            Assert.That(read, Is.EqualTo(expected));
        }

        [Test]
        public void MemoryExecute_RunsCodeSentWithMemoryWrite()
        {
            Lle1581TestHost host = PoweredOnDrive();
            host.WaitForIdle();
            // LDA #$5A / STA $0600 / RTS
            byte[] code = new byte[] { 0xA9, 0x5A, 0x8D, 0x00, 0x06, 0x60 };
            host.SendCommand(MemoryWrite(0x0500, code));
            host.SendCommand(MemoryWrite(0x0600, new byte[] { 0x00 }));

            host.SendCommand(new byte[] { (byte)'M', (byte)'-', (byte)'E', 0x00, 0x05 });
            host.Run(20000);

            Assert.That(host.Drive.Peek(0x0600), Is.EqualTo(0x5A));
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"), "the ROM took control back and answers");
        }

        // ── Helpers ──

        /// <summary>The bytes of an M-W command.</summary>
        /// <param name="address">Drive memory address.</param>
        /// <param name="data">Up to 34 bytes.</param>
        /// <returns>The command bytes.</returns>
        internal static byte[] MemoryWrite(int address, byte[] data)
        {
            byte[] command = new byte[6 + data.Length];
            command[0] = (byte)'M';
            command[1] = (byte)'-';
            command[2] = (byte)'W';
            command[3] = (byte)(address & 0xFF);
            command[4] = (byte)(address >> 8);
            command[5] = (byte)data.Length;
            System.Array.Copy(data, 0, command, 6, data.Length);
            return command;
        }

        /// <summary>
        /// Turns the bytes of a loaded directory (a BASIC program) into text, one line per
        /// BASIC line: the line number, a space, the line's characters.
        /// </summary>
        /// <param name="program">The bytes as loaded, load address first.</param>
        /// <returns>The lines, each ended by a line feed.</returns>
        internal static string DirectoryText(byte[] program)
        {
            StringBuilder text = new StringBuilder();
            int pos = 2;
            while (pos + 4 <= program.Length)
            {
                int link = program[pos] | (program[pos + 1] << 8);
                if (link == 0)
                {
                    break;
                }
                int number = program[pos + 2] | (program[pos + 3] << 8);
                pos += 4;
                text.Append(number).Append(' ');
                while (pos < program.Length && program[pos] != 0)
                {
                    byte c = program[pos++];
                    // $12 is "reverse on" in front of the disk name; shifted space pads names.
                    if (c == 0xA0)
                    {
                        text.Append(' ');
                    }
                    else if (c >= 0x20 && c < 0x7F)
                    {
                        text.Append((char)c);
                    }
                }
                pos++;
                text.Append('\n');
            }
            return text.ToString();
        }

        private static string NewWorkFolder()
        {
            string folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "lle1581-" + Path.GetRandomFileName());
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
