//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The proof of <see cref="DriveCommandTable"/>: the same rows on the real drive programs
    /// (1541, 1571 and 1581 ROM), and disks made by the built-in drive's code compared with, or
    /// used by, those ROMs. Slow, so not in the everyday run; the README gives the command.
    /// </summary>
    [TestFixture]
    [Category(SlowCategory)]
    public sealed class DriveRomCommandTests
    {
        /// <summary>The category <c>everyday.runsettings</c> leaves out.</summary>
        public const string SlowCategory = "SlowDriveRom";

        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "driverom_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>The rows on the 1541 ROM.</summary>
        /// <param name="row">Disk letters and steps.</param>
        /// <param name="answers">The answers.</param>
        /// <param name="disk">The disk afterwards.</param>
        [TestCaseSource(typeof(DriveCommandTable), nameof(DriveCommandTable.Rows1541))]
        public void Rom1541(string row, string answers, string? disk) => CheckGcr("1541", row, answers, disk);

        /// <summary>The rows on the 1571 ROM.</summary>
        /// <param name="row">Disk letters and steps.</param>
        /// <param name="answers">The answers.</param>
        /// <param name="disk">The disk afterwards.</param>
        [TestCaseSource(typeof(DriveCommandTable), nameof(DriveCommandTable.Rows1541))]
        public void Rom1571(string row, string answers, string? disk) => CheckGcr("1571", row, answers, disk);

        /// <summary>The rows on the 1581 ROM.</summary>
        /// <param name="row">Disk letters and steps.</param>
        /// <param name="answers">The answers.</param>
        /// <param name="disk">The disk afterwards.</param>
        [TestCaseSource(typeof(DriveCommandTable), nameof(DriveCommandTable.Rows1581))]
        public void Rom1581(string row, string answers, string? disk)
        {
            byte[] bytes = D81PhysicalDisk.NewFormattedImage("TEST DISK", "T1");
            string steps = Prepare(row, new D81DiskImage(bytes), bytes, out string letters);
            Lle1581TestHost host = new Lle1581TestHost();
            if (letters != "ND")
            {
                host.Drive.MountBytes(bytes, letters == "WP");
            }
            host.WaitForIdle();
            host.ReadStatus();

            Assert.That(DriveCommandTable.Play(new Host1581(host), steps), Is.EqualTo(answers), "the status lines");
            Assert.That(host.Drive.SettleWrites(), Is.True);
            if (disk != null)
            {
                Assert.That(DriveCommandTable.Describe(new D81DiskImage(bytes)), Is.EqualTo(disk), "the disk afterwards");
            }
        }

        /// <summary>
        /// The BAM and the first directory sector of a disk formatted by the ROM are, byte for
        /// byte, the ones the built-in drive makes.
        /// </summary>
        /// <param name="twoSides">False: the 1541. True: the 1571 in its two-sided mode.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Format_TheRomAndTheBuiltInDriveMakeTheSameEmptyDisk(bool twoSides)
        {
            byte[] start = twoSides ? BlankCbmDisk.Build70() : BlankCbmDisk.Build35();
            byte[] ours = (byte[])start.Clone();
            Assert.That(new CbmDiskImage(ours).Format("NEW NAME", "Y1"), Is.True);

            string path = Path.Combine(_folder, twoSides ? "new.d71" : "new.d64");
            LleDriveTestRig rig = new LleDriveTestRig(twoSides ? "1571" : "1541", path, start, false);
            rig.Host.Status();
            if (twoSides)
            {
                rig.Host.Command("U0>M1");
                Assert.That(rig.Host.Status(), Is.EqualTo("00, OK,00,00"));
            }
            rig.Host.Command("N:NEW NAME,Y1");
            Assert.That(rig.Host.Status(), Is.EqualTo("00, OK,00,00"));
            rig.EjectAndReopen();
            byte[] rom = File.ReadAllBytes(path);

            AssertSameSector(ours, rom, 18, 0);
            AssertSameSector(ours, rom, 18, 1);
            if (twoSides)
            {
                AssertSameSector(ours, rom, 53, 0);
            }
        }

        /// <summary>
        /// A disk the built-in drive's code filled with more files than one directory sector
        /// holds: the ROM's validate finds nothing to change in its BAM and the ROM loads the
        /// last file.
        /// </summary>
        [Test]
        public void ADiskWithTwentyFiles_IsInOrderForTheRom()
        {
            byte[] bytes = BlankCbmDisk.Build35();
            CbmDiskImage disk = new CbmDiskImage(bytes);
            for (int i = 0; i < 20; i++)
            {
                Assert.That(disk.WriteFile("FILE" + i, LleDriveTestRig.Pattern(100 + i * 60, i)), Is.True);
            }
            string path = Path.Combine(_folder, "twenty.d64");
            LleDriveTestRig rig = new LleDriveTestRig("1541", path, bytes, false);
            rig.Host.Status();
            rig.Host.Command("V");
            Assert.That(rig.Host.Status(), Is.EqualTo("00, OK,00,00"));
            Assert.That(rig.Host.Load("FILE19"), Is.EqualTo(LleDriveTestRig.Pattern(100 + 19 * 60, 19)));
            rig.EjectAndReopen();
            AssertSameSector(bytes, File.ReadAllBytes(path), 18, 0);
        }

        private static void AssertSameSector(byte[] ours, byte[] rom, int track, int sector)
        {
            int offset = BlankCbmDisk.Offset(track, sector);
            Assert.That(ours.AsSpan(offset, 256).ToArray(), Is.EqualTo(rom.AsSpan(offset, 256).ToArray()), "track " + track + " sector " + sector);
        }

        private static string Prepare(string row, CbmSectorDiskImage image, byte[] bytes, out string letters)
        {
            letters = row.Substring(0, 2);
            DriveCommandTable.Fill(image, bytes, letters == "LK");
            return letters is "WP" or "LK" or "ND" ? row.Substring(3) : row;
        }

        private void CheckGcr(string model, string row, string answers, string? disk)
        {
            byte[] bytes = BlankCbmDisk.Build35();
            string steps = Prepare(row, new CbmDiskImage(bytes), bytes, out string letters);
            LleDriveTestRig rig = new LleDriveTestRig(model, Path.Combine(_folder, "disk.d64"), bytes, letters == "WP");
            rig.Host.Status();
            if (letters == "ND")
            {
                rig.Drive.MountDisk(null);
                rig.Host.Run(3_000_000);    // the write-protect light sees the disk go
            }

            Assert.That(DriveCommandTable.Play(new HostGcr(rig.Host), steps), Is.EqualTo(answers), "the status lines");
            if (disk != null)
            {
                Assert.That(DriveCommandTable.Describe(rig.EjectAndReopen()), Is.EqualTo(disk), "the disk afterwards");
            }
        }

        private sealed class HostGcr : IDriveCommandHost
        {
            private readonly LleIecTestHost _host;

            public HostGcr(LleIecTestHost host)
            {
                _host = host;
            }

            public void Open(int channel, string text) => _host.Open(channel, text);

            public void Write(int channel, byte[] data) => _host.Write(channel, data);

            public byte[] Read(int channel) => _host.Read(channel);

            public void Close(int channel) => _host.Close(channel);

            public string Status() => _host.Status();
        }

        private sealed class Host1581 : IDriveCommandHost
        {
            private readonly Lle1581TestHost _host;

            public Host1581(Lle1581TestHost host)
            {
                _host = host;
            }

            public void Open(int channel, string text) => _host.Open(channel, text);

            public void Write(int channel, byte[] data)
            {
                if (channel == 15)
                {
                    _host.SendCommand(data);
                }
                else
                {
                    _host.WriteChannel(channel, data);
                }
            }

            public byte[] Read(int channel) => _host.ReadChannel(channel);

            public void Close(int channel) => _host.Close(channel);

            public string Status() => _host.ReadStatus();
        }
    }
}
