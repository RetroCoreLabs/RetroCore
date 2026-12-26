//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroIO.Storage.Ckd;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Dasd.Tests
{
    /// <summary>
    /// Reads the volume label of the real TK5 system residence volume (a 3390, compressed image)
    /// through the channel. Works on a COPY; the original is never opened.
    /// </summary>
    [TestFixture]
    public sealed class Tk5VolumeTests
    {
        [Test]
        [Explicit("Needs the TK5 download on this machine; copies a 3390 volume (large file).")]
        public void Read_VOL1_of_tk5res_through_the_channel()
        {
            string source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "OneDrive", "Documents", "RetroCore", "Machines", "S370", "Downloads", "prince-webdesign.nl", "mvs-tk5", "dasd", "tk5res.390");
            Assert.That(File.Exists(source), Is.True, "TK5 volume not found: " + source);

            string folder = Path.Combine(Path.GetTempPath(), "retrocore-dasd-tk5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string copy = Path.Combine(folder, "tk5res.390");
                File.Copy(source, copy);
                using CkdImage image = CkdImage.Open(copy, true);
                Assert.That(image.DeviceType, Is.EqualTo((ushort)0x3390));

                byte[] mem = new byte[64 * 1024];
                SystemBusType bus = new MachineBuilder().Memory().Ram(0, (uint)mem.Length - 1, mem, "main storage").Build();
                var cpu = new S370Cpu(bus, S370Model.System370, (uint)mem.Length);
                var channels = new S370ChannelSubsystem(bus, cpu);
                channels.InstallChannel(3);
                long now = 0;
                var disk = new S370Dasd(S370DasdProfile.Ibm3390(), () => now);
                channels.Attach(0x390, disk);
                disk.Mount(image);

                // Memorex 3890-2 page 3-4: the mount raises attention, device end and unit exception.
                Assert.That(channels.TryTakeInterruption(0xFFFFFFFFu, out _, out ulong mount), Is.True);
                Assert.That((mount >> 24) & 0xFF, Is.EqualTo(0x85ul));

                // Seek 0/0, Search ID Equal CCHHR 0000 0000 03, TIC *-8, Read Key and Data.
                byte[] prog =
                {
                    0x07, 0x00, 0x05, 0x00, 0x40, 0x00, 0x00, 0x06,
                    0x31, 0x00, 0x05, 0x10, 0x40, 0x00, 0x00, 0x05,
                    0x08, 0x00, 0x01, 0x08, 0x00, 0x00, 0x00, 0x00,
                    0x0E, 0x00, 0x06, 0x00, 0x20, 0x00, 0x00, 0x54,
                };
                Array.Copy(prog, 0, mem, 0x100, prog.Length);
                Array.Copy(new byte[] { 0, 0, 0, 0, 0, 0 }, 0, mem, 0x500, 6);
                Array.Copy(new byte[] { 0, 0, 0, 0, 3 }, 0, mem, 0x510, 5);
                mem[72] = 0; mem[73] = 0; mem[74] = 0x01; mem[75] = 0x00;
                Assert.That(channels.StartIo(0x390, false), Is.EqualTo(0));
                ulong csw = 0;
                bool done = false;
                for (int i = 0; i < 100_000 && !done; i++)
                {
                    now += 10_000;
                    channels.Clock(new SchedulerTick(now, 0));
                    done = channels.TryTakeInterruption(0xFFFFFFFFu, out _, out csw);
                }

                Assert.That(done, Is.True);
                Assert.That((csw >> 24) & 0xFF, Is.EqualTo(0x0Cul));
                Assert.That(new byte[] { mem[0x600], mem[0x601], mem[0x602], mem[0x603] }, Is.EqualTo(new byte[] { 0xE5, 0xD6, 0xD3, 0xF1 }), "key VOL1 in EBCDIC");
                Assert.That(new byte[] { mem[0x604], mem[0x605], mem[0x606], mem[0x607] }, Is.EqualTo(new byte[] { 0xE5, 0xD6, 0xD3, 0xF1 }), "data starts VOL1");
                TestContext.Out.WriteLine("volume serial (EBCDIC): " + BitConverter.ToString(mem, 0x608, 6));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>
        /// Opens a copy of each volume file in the folder of run parameter <c>CkdVolumes</c>
        /// writable and reads and parses every track.
        /// </summary>
        [Test]
        [Explicit("Needs a folder of volume files in the run parameter CkdVolumes; copies them.")]
        public void Every_track_of_the_volumes_in_a_folder_opens_and_parses()
        {
            string? source = TestContext.Parameters["CkdVolumes"];
            Assert.That(source, Is.Not.Null, "run parameter CkdVolumes");
            string[] files = Directory.GetFiles(source!);
            Assert.That(files, Is.Not.Empty);
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-dasd-vol-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            int bad = 0;
            try
            {
                for (int f = 0; f < files.Length; f++)
                {
                    string copy = Path.Combine(folder, Path.GetFileName(files[f]));
                    File.Copy(files[f], copy);
                    int tracks = 0;
                    int records = 0;
                    int wrong = 0;
                    string first = string.Empty;
                    try
                    {
                        using CkdImage image = CkdImage.Open(copy, true);
                        for (int c = 0; c < image.Cylinders; c++)
                        {
                            for (int h = 0; h < image.Heads; h++)
                            {
                                tracks++;
                                try
                                {
                                    byte[] track = image.ReadTrack(c, h);
                                    int r = 0;
                                    while (CkdTrack.TryGetRecordAt(track, r, out _)) r++;
                                    Assert.That(r, Is.GreaterThan(0), "record 0 is there");
                                    records += r;
                                }
                                catch (Exception e)
                                {
                                    wrong++;
                                    if (first.Length == 0) first = "track " + c + "/" + h + ": " + e.Message;
                                }
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        wrong++;
                        first = "open: " + e.Message;
                    }

                    bad += wrong;
                    TestContext.Out.WriteLine(Path.GetFileName(copy) + ": " + tracks + " tracks, " + records + " records, " + wrong + " wrong " + first);
                    File.Delete(copy);
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            Assert.That(bad, Is.Zero);
        }
    }
}
