//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Buses.ATA;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// QNX 4.25 and the NE2000 (exploration).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class PcAtNe2000QnxTests
    {
        /// <summary>
        /// Gets the folder the frames of a run go to (in the temp folder).
        /// </summary>
        public static string OutputFolder => Path.Combine(Path.GetTempPath(), "retrocore-qnx4-ne2000");

        /// <summary>
        /// Exploration: the QNX 4.25 boot floppy with the CD in the drive.
        /// </summary>
        [Test]
        [Explicit("exploration")]
        public void Explore_Qnx425Boot()
        {
            string media = RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine));
            string floppy = Path.Combine(media, "Disks", "qnx-4.25-boot.img");
            string cd = Path.Combine(media, "CD", "qnx-4.25.iso");
            string folder = OutputFolder;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            Directory.CreateDirectory(folder);
            string disk = Path.Combine(folder, "qnx.img");
            using (FileStream fs = new FileStream(disk, FileMode.CreateNew))
            {
                fs.SetLength(130L * 1024 * 1024);
            }
            PcAt486Cs4031Machine machine = AmiCs4031Setup.PreparedBoard("1.44", Path.Combine(media, "HardDisks", "unittest-os2-warp3-ami486.img"), true);
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            GuestDesktopDriver keys = new GuestDesktopDriver(machine, folder);
            StringBuilder log = new StringBuilder();
            try
            {
                Assert.That(machine.MountHardDiskFile(0, disk), Is.True);
                Assert.That(machine.MountFile("cdrom", 0, cd, true), Is.True);
                Assert.That(machine.MountFloppy(0, File.ReadAllBytes(floppy), "qnx-4.25-boot.img"), Is.True);
                machine.Reset();
                machine.Run(700_000_000);
                keys.Key(HostKey.F2);
                machine.Run(400_000_000);
                keys.Shot("hardware");
                keys.Key(HostKey.F2);
                machine.Run(200_000_000);
                keys.Shot("map");
                keys.Key(HostKey.F2);
                machine.Run(200_000_000);
                keys.Shot("map");
                keys.Key(HostKey.F2);
                machine.Run(200_000_000);
                keys.Shot("map");
                keys.Key(HostKey.F2);
                machine.Run(200_000_000);
                keys.Key(HostKey.F4);
                machine.Run(200_000_000);
                keys.Shot("targets");
                keys.Key(HostKey.F2);
                machine.Run(150_000_000);
                keys.Shot("create-partition");
                keys.Key(HostKey.Return);
                machine.Run(200_000_000);
                keys.Shot("warning");
                keys.Key(HostKey.Return);
                machine.Run(300_000_000);
                for (int i = 0; i < 5; i++)
                {
                    keys.Shot("step" + i);
                    keys.Key(HostKey.F2);
                    machine.Run(200_000_000);
                }
                keys.Shot("licences");
                string[] licences =
                {
                    "qnx.00000666-0odt-8kpf-k006-06f2-c0d7",
                    "tcprt.00000666-0oct-9kpd-k406-06c2-80d7",
                };
                for (int i = 0; i < licences.Length; i++)
                {
                    keys.Type(licences[i]);
                    machine.Run(30_000_000);
                    keys.Shot("licence" + i);
                    keys.Key(HostKey.F5);
                    machine.Run(100_000_000);
                }
                keys.Shot("licences-added");
                keys.Key(HostKey.F3);
                machine.Run(200_000_000);
                keys.Shot("products");
                keys.Key(HostKey.Down);
                machine.Run(20_000_000);
                keys.Key(HostKey.Down);
                machine.Run(20_000_000);
                keys.Key(HostKey.Space);
                machine.Run(20_000_000);
                keys.Shot("ticked");
                AtapiCapture capture = new AtapiCapture();
                machine.SecondaryIdeChannel.OnBusActivity += capture.OnActivity;
                keys.Key(HostKey.F2);
                for (int i = 0; i < 60 && !capture.SawLba(52909 + 20); i++)
                {
                    machine.Run(100_000_000);
                    if (capture.SawLba(52909) && capture.ReadsSince(52909) > 0 && i % 5 == 0)
                    {
                        keys.Shot("after-patch-read-" + i);
                    }
                }
                machine.Run(300_000_000);
                keys.Shot("end");
                // Second pass: close the error box and start again.
                keys.Key(HostKey.Return);
                machine.Run(200_000_000);
                keys.Shot("continue");
                keys.Key(HostKey.F2);
                for (int i = 0; i < 40; i++)
                {
                    machine.Run(250_000_000);
                    if (i % 4 == 0)
                    {
                        keys.Shot("retry-" + i);
                    }
                }
                log.AppendLine("patch last sector read: " + capture.SawLba(52909 + 1714));
                log.Append(capture.Compare(cd, 52900, 52940));
            }
            finally
            {
                File.WriteAllText(Path.Combine(folder, "log.txt"), log.ToString());
                OsTestReport.Current?.Log(Path.Combine(folder, "log.txt"), "log.txt, written by the test");
                machine.UnmountHardDisk(0);
                machine.Dispose();
            }
        }

        // Collects every ATAPI packet the guest sends on the CD channel and the data words it
        // reads after each one, so what the guest received can be compared with the ISO.
        private sealed class AtapiCapture
        {
            private readonly List<byte> _packet = new List<byte>();
            private readonly List<(uint Lba, int Count, byte Op, List<byte> Data)> _reads = new List<(uint, int, byte, List<byte>)>();
            private bool _inPacket;
            private List<byte>? _current;

            public void OnActivity(AtaRegister register, ushort value, bool isWrite)
            {
                if (register == AtaRegister.Command && isWrite)
                {
                    _inPacket = value == 0xA0;
                    _packet.Clear();
                    _current = null;
                    return;
                }
                if (register != AtaRegister.Data)
                {
                    return;
                }
                if (isWrite && _inPacket)
                {
                    _packet.Add((byte)value);
                    _packet.Add((byte)(value >> 8));
                    if (_packet.Count == 12)
                    {
                        _inPacket = false;
                        byte op = _packet[0];
                        uint lba = (uint)(_packet[2] << 24 | _packet[3] << 16 | _packet[4] << 8 | _packet[5]);
                        int count = op == 0x28 ? (_packet[7] << 8 | _packet[8]) : op == 0xA8 ? (_packet[6] << 24 | _packet[7] << 16 | _packet[8] << 8 | _packet[9]) : 0;
                        _current = new List<byte>();
                        _reads.Add((lba, count, op, _current));
                    }
                    return;
                }
                if (!isWrite && _current != null)
                {
                    _current.Add((byte)value);
                    _current.Add((byte)(value >> 8));
                }
            }

            public bool SawLba(uint lba)
            {
                for (int i = 0; i < _reads.Count; i++)
                {
                    if ((_reads[i].Op == 0x28 || _reads[i].Op == 0xA8) && _reads[i].Lba <= lba && lba < _reads[i].Lba + (uint)_reads[i].Count)
                    {
                        return true;
                    }
                }
                return false;
            }

            public int ReadsSince(uint lba)
            {
                int n = 0;
                for (int i = 0; i < _reads.Count; i++)
                {
                    if (_reads[i].Lba >= lba)
                    {
                        n++;
                    }
                }
                return n;
            }

            public string Compare(string iso, uint from, uint to)
            {
                StringBuilder b = new StringBuilder();
                using FileStream f = new FileStream(iso, FileMode.Open, FileAccess.Read);
                int first = -1;
                for (int i = 0; i < _reads.Count; i++)
                {
                    if (_reads[i].Lba >= from && _reads[i].Lba < to && first < 0)
                    {
                        first = i;
                    }
                }
                int start = first < 0 ? Math.Max(0, _reads.Count - 40) : Math.Max(0, first - 5);
                for (int i = start; i < _reads.Count; i++)
                {
                    (uint lba, int count, byte op, List<byte> data) = _reads[i];
                    b.Append($"#{i} op={op:X2} lba={lba} count={count} bytes={data.Count}");
                    if ((op == 0x28 || op == 0xA8) && data.Count > 0)
                    {
                        byte[] want = new byte[data.Count];
                        f.Seek((long)lba * 2048, SeekOrigin.Begin);
                        int got = f.Read(want, 0, want.Length);
                        int diff = -1;
                        for (int k = 0; k < got && k < data.Count; k++)
                        {
                            if (want[k] != data[k])
                            {
                                diff = k;
                                break;
                            }
                        }
                        b.Append(diff < 0 ? " SAME as ISO" : $" DIFFERS at byte {diff} (sector +{diff / 2048}, offset {diff % 2048}): got {data[diff]:X2} want {want[diff]:X2}");
                    }
                    b.Append('\n');
                }
                return b.ToString();
            }
        }
    }
}
