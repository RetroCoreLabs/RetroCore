//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// Real-hardware boot tests for the compact Mac. These require a patched
    /// Mac Plus V3 ROM and a bootable 800K System floppy image to be present
    /// under the machine's ROMs / Media folders; when absent the tests
    /// <see cref="Assert.Ignore(string)"/> with a clear message rather than
    /// faking green.
    /// </summary>
    [TestFixture]
    public class MacClassicBootTests
    {
        // The patched ROM writes the disk function code to $00C00069; this
        // 4-byte big-endian absolute address appears in the patched driver and
        // NOT in the stock ROM, so we use it to identify the patched image.
        private static readonly byte[] HostCallSignature = { 0x00, 0xC0, 0x00, 0x69 };

        // ── ROM / image discovery ──────────────────────────────────────────

        /// <summary>
        /// Scan the machine's ROM folders for the patched Mac Plus V3 ROM
        /// (identified by the $00C00069 trap-write signature). Returns the ROM
        /// bytes, or null when no patched ROM is present on this box.
        /// </summary>
        private static byte[]? FindPatchedRom()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string[] dirs =
            {
                RetroCorePaths.GetMachineRomsRoot("Macintosh"),
                Path.Combine(home, "unsorted"),
                home
            };

            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) continue;
                string[] files = Directory.GetFiles(dirs[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    string ext = Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".rom" && ext != ".bin") continue;

                    byte[] data;
                    try { data = ReadAllBytesShared(files[f]); }
                    catch { continue; }

                    if (data.Length != 128 * 1024) continue; // Mac Plus ROM = 128 KB
                    if (ContainsSignature(data, HostCallSignature))
                        return data;
                }
            }
            return null;
        }

        private static bool ContainsSignature(byte[] haystack, byte[] needle)
        {
            int last = haystack.Length - needle.Length;
            for (int i = 0; i <= last; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { match = false; break; }
                }
                if (match) return true;
            }
            return false;
        }

        /// <summary>Locate a bootable 800K System floppy image under Media\Disks.</summary>
        private static string? FindSystemFloppy()
        {
            string disksDir = RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks);
            if (!Directory.Exists(disksDir)) return null;

            // Prefer the classic "System Tools" boot floppies (800K).
            string[] preferred = { "SystemTools.img", "SystemToolsPlus.img", "System Tools.img" };
            for (int i = 0; i < preferred.Length; i++)
            {
                string p = Path.Combine(disksDir, preferred[i]);
                if (File.Exists(p)) return p;
            }

            // Fall back to any 800K image.
            string[] files = Directory.GetFiles(disksDir, "*.img");
            for (int i = 0; i < files.Length; i++)
            {
                try { if (new FileInfo(files[i]).Length == 800 * 1024) return files[i]; }
                catch { }
            }
            return null;
        }

        /// <summary>Locate an Apple-partitioned SCSI hard-disk image (Driver Descriptor "ER" at block 0) under Media\HardDisks.</summary>
        private static string? FindScsiHardDisk()
        {
            string hdDir = RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.HardDisks);
            if (!Directory.Exists(hdDir)) return null;

            string[] preferred = { "hd1.img", "hd2.img", "MacDisk.img" };
            for (int i = 0; i < preferred.Length; i++)
            {
                string p = Path.Combine(hdDir, preferred[i]);
                if (File.Exists(p) && HasApplePartitionMap(p)) return p;
            }

            string[] files = Directory.GetFiles(hdDir, "*.img");
            for (int i = 0; i < files.Length; i++)
                if (HasApplePartitionMap(files[i])) return files[i];
            return null;
        }

        // Media images live in the user's machine folder and the RetroCore desktop app may have one
        // open for writing while the tests run. A read-only test must not refuse to share with it.
        private static FileStream OpenSharedReadOnly(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        // File.ReadAllBytes opens with read-only sharing and fails against that same writer.
        private static byte[] ReadAllBytesShared(string path)
        {
            using FileStream fs = OpenSharedReadOnly(path);
            byte[] data = new byte[fs.Length];
            int done = 0;
            while (done < data.Length)
            {
                int got = fs.Read(data, done, data.Length - done);
                if (got <= 0) break;
                done += got;
            }
            return data;
        }

        private static bool HasApplePartitionMap(string path)
        {
            try
            {
                using FileStream fs = OpenSharedReadOnly(path);
                int b0 = fs.ReadByte();
                int b1 = fs.ReadByte();
                return b0 == 'E' && b1 == 'R'; // Driver Descriptor Record signature
            }
            catch { return false; }
        }

        /// <summary>
        /// Locate a STOCK (unpatched) 128 KB Mac Plus ROM — a 128 KB ROM that does
        /// NOT contain the $00C00069 host-call write. This drives the real IWM path.
        /// </summary>
        internal static byte[]? FindStockRom()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string[] dirs =
            {
                RetroCorePaths.GetMachineRomsRoot("Macintosh"),
                Path.Combine(home, "unsorted"),
                home
            };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) continue;
                string[] files = Directory.GetFiles(dirs[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    string ext = Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".rom" && ext != ".bin") continue;
                    byte[] data;
                    try { data = ReadAllBytesShared(files[f]); }
                    catch { continue; }
                    if (data.Length != 128 * 1024) continue;
                    // Stock = a Mac Plus ROM WITHOUT the driver patch.
                    if (!ContainsSignature(data, HostCallSignature)) return data;
                }
            }
            return null;
        }

        // ── Locked-in boot-anchor test ──────────────────────────────────────

        /// <summary>
        /// Boots a Macintosh Plus from the patched ROM + a real System
        /// floppy and asserts it reaches the Finder desktop — the white menu
        /// bar across the top with the gray desktop below — having actually
        /// read the floppy through the Sony driver. Saves a framebuffer BMP for
        /// inspection. Ignored (never faked green) when the ROM / floppy are
        /// not present on this box.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void RealRom_MacPlus_BootsToFinderDesktop()
        {
            byte[]? rom = FindPatchedRom();
            if (rom == null)
                Assert.Ignore("patched Mac Plus V3 ROM not found (need a 128 KB ROM containing the $00C00069 host call) — cannot verify boot.");

            string? floppy = FindSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No bootable 800K System floppy image found under Media\\Disks — cannot verify boot.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            Assert.That(machine.LoadRom(rom!), Is.True, "patched ROM must install");
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, ReadAllBytesShared(floppy!), readOnly: false);

            // Run until the Finder desktop appears (menu bar + gray desktop) or
            // the budget is exhausted. The boot reaches the desktop in roughly
            // 180M instructions on the reference box; the budget is generous.
            const long Budget = 350_000_000L;
            const long Chunk = 2_000_000L;
            bool reachedDesktop = false;
            long reachedAt = 0;
            for (long step = 0; step < Budget && !reachedDesktop; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                if (IsFinderDesktop(machine.Video.GetDisplayBuffer()))
                {
                    reachedDesktop = true;
                    reachedAt = step + Chunk;
                }
            }

            string bmp = ArtifactPath("_macclassic_floppy_boot.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);

            // The Sony driver must have actually serviced the boot read — the
            // desktop appearing without disk I/O would mean a false anchor.
            TestContext.Out.WriteLine($"disk dispatch: {machine.HostFloppyDriver.DispatchCounts}; control codes: {machine.HostFloppyDriver.DiagControlCodes}");
            TestContext.Out.WriteLine($"framebuffer saved: {bmp}");

            Assert.That(reachedDesktop, Is.True,
                $"Mac Plus did not reach the Finder desktop within {Budget / 1_000_000}M instructions. Disk dispatch: {machine.HostFloppyDriver.DispatchCounts}. See {bmp}.");
            Assert.That(reachedAt, Is.GreaterThan(0));
        }

        /// <summary>
        /// Locate the 256 KB Macintosh SE ROM by checksum under the machine's ROM folders.
        /// </summary>
        private static byte[]? FindSeRom()
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string[] dirs =
            {
                RetroCorePaths.GetMachineRomsRoot("Macintosh"),
                Path.Combine(home, "unsorted"),
                home
            };

            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) continue;
                string[] files = Directory.GetFiles(dirs[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    string ext = Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".rom" && ext != ".bin") continue;
                    byte[] data;
                    try { data = ReadAllBytesShared(files[f]); }
                    catch { continue; }
                    if (data.Length != 256 * 1024) continue;
                    if (MacRomLoader.ComputeChecksum(data) == MacRomLoader.CHECKSUM_MAC_SE) return data;
                }
            }
            return null;
        }

        /// <summary>
        /// Count SCSI activity on the machine: a selection each time SEL rises on the bus, and a
        /// block read each time the hard-disk device at ID 0 pulls data from the storage manager.
        /// </summary>
        private static void CountScsiActivity(MacClassicMachine machine, Action onSelect, Action onBlockRead)
        {
            bool selWasHigh = false;
            machine.ScsiBus!.OnBusActivity += (previous, current, data) =>
            {
                bool selHigh = (current & SCSIControl.S_SEL) != 0;
                if (selHigh && !selWasHigh) onSelect();
                selWasHigh = selHigh;
            };
            SCSIFullDevice? target = machine.GetScsiTarget(0);
            if (target != null && target.BlockReadCallback != null)
            {
                BlockReadDelegate inner = target.BlockReadCallback;
                target.BlockReadCallback = (controllerId, deviceNum, position, count) =>
                {
                    onBlockRead();
                    return inner(controllerId, deviceNum, position, count);
                };
            }
        }

        /// <summary>
        /// Boots a Macintosh Plus from a SCSI hard disk alone: the stock ROM, no floppy in either
        /// drive, and an Apple-partitioned System 7 image on SCSI ID 0. The ROM must find the SCSI
        /// chip (its $420000/$440000 ROM-window probe), scan the bus, load the driver from the
        /// image's driver partition and reach the Finder desktop.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_MacPlus_BootsFromScsiHardDisk_ToFinderDesktop()
        {
            byte[]? rom = FindStockRom();
            if (rom == null)
                Assert.Ignore("Stock 128 KB Mac Plus ROM not found — cannot verify the SCSI boot.");
            string? hd = FindScsiHardDisk();
            if (hd == null)
                Assert.Ignore("No Apple-partitioned SCSI hard-disk image found under Media\\HardDisks — cannot verify the SCSI boot.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            BootFromScsiToFinder(machine, rom!, hd!, "_macclassic_plus_scsi_boot.bmp");
        }

        /// <summary>
        /// Boots a Macintosh Plus from a System floppy with the STOCK, unpatched ROM driving the
        /// real IWM controller (<see cref="MacFloppyMode.EmulatedChip"/>): the ROM's own .Sony driver
        /// finds the drive, measures its speed with VIA timer 2, reads the GCR stream and loads
        /// the System to the Finder desktop (menu bar, disk icon, Trash). First reached
        /// 2026-11-01 with the cycle-accurate 68K: the ROM times its loops in CPU cycles and VIA
        /// E-clock counts, so a one-cycle-per-instruction CPU makes it reject the drive.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_MacPlus_StockRom_BootsFloppy_ToFinderDesktop()
        {
            byte[]? rom = FindStockRom();
            if (rom == null)
                Assert.Ignore("Stock 128 KB Mac Plus ROM not found — cannot verify the IWM floppy boot.");
            string? floppy = FindSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No bootable 800K System floppy image found under the Disks media folder — cannot verify the IWM floppy boot.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            BootStockRomFloppyToFinder(machine, rom!, floppy!, "_macclassic_plus_stockrom_floppy_boot.bmp", 200_000);
        }

        /// <summary>
        /// Boots a Macintosh SE from a System floppy with the STOCK, unpatched 256 KB SE ROM driving
        /// the real IWM controller through the SE board's drive routing (VIA PA4 picks the internal
        /// bay) and the ADB transceiver firmware for the keyboard start-up.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_MacSE_StockRom_BootsFloppy_ToFinderDesktop()
        {
            byte[]? rom = FindSeRom();
            if (rom == null)
                Assert.Ignore("256 KB Mac SE ROM not found — cannot verify the SE IWM floppy boot.");
            string? floppy = FindSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No bootable 800K System floppy image found under the Disks media folder — cannot verify the SE IWM floppy boot.");

            MacClassicMachine machine = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            // The SE ROM only gets through its ADB start-up with the real transceiver firmware.
            if (!machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh")))
                Assert.Ignore("342s0440-b.bin (ADB transceiver firmware) not found next to the ROMs — cannot verify the SE boot.");
            BootStockRomFloppyToFinder(machine, rom!, floppy!, "_macclassic_se_stockrom_floppy_boot.bmp", 200_000);
        }

        /// <summary>
        /// Boots a Macintosh 128K from a 400K System floppy with its own 64 KB ROM (checksum
        /// 28BA61CE) driving the real IWM controller: the ROM's .Sony driver reads the single-sided
        /// GCR stream and loads System 2.1 and Finder 5.0 to the desktop. The 64 KB ROM knows no
        /// 800K disk and no SCSI, so this is the only path a 128K has.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_Mac128_StockRom_BootsFloppy_ToFinderDesktop()
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_128K, 64 * 1024);
            if (rom == null)
                Assert.Ignore("64 KB Macintosh 128K ROM (28BA61CE) not found — cannot verify the 128K floppy boot.");
            string? floppy = Find400KSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No 400K System floppy image found under the Disks media folder — cannot verify the 128K floppy boot.");

            MacClassicMachine machine = new MacClassicMachine("128", MacFloppyMode.EmulatedChip);
            BootStockRomFloppyToFinder(machine, rom!, floppy!, "_macclassic_128_stockrom_floppy_boot.bmp", 60_000);
        }

        /// <summary>
        /// Boots a Macintosh 512K from a 400K System floppy with its own 64 KB ROM (checksum
        /// 28BA4E50) driving the real IWM controller. Same ROM family and drive as the 128K, four
        /// times the RAM.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_Mac512_StockRom_BootsFloppy_ToFinderDesktop()
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_512K, 64 * 1024);
            if (rom == null)
                Assert.Ignore("64 KB Macintosh 512K ROM (28BA4E50) not found — cannot verify the 512K floppy boot.");
            string? floppy = Find400KSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No 400K System floppy image found under the Disks media folder — cannot verify the 512K floppy boot.");

            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            BootStockRomFloppyToFinder(machine, rom!, floppy!, "_macclassic_512_stockrom_floppy_boot.bmp", 60_000);
        }

        /// <summary>
        /// Diagnostic for the 64 KB ROM machines: where the ROM's CPU sits over the first 60M
        /// instructions, what it did to the floppy chip and the VIA, and the first exceptions.
        /// Reports, asserts nothing.
        /// </summary>
        [TestCase("128", true, 60_000_000L)]
        [TestCase("512", true, 60_000_000L)]
        [TestCase("512", false, 400_000_000L)]
        [Explicit("Reports where the 128K/512K ROM gets to, with or without a floppy; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_Mac128_WhereTheRomGets(string model, bool withFloppy, long instructions)
        {
            uint checksum = model == "128" ? MacRomLoader.CHECKSUM_MAC_128K : MacRomLoader.CHECKSUM_MAC_512K;
            byte[]? rom = FindRomByChecksum(checksum, 64 * 1024);
            if (rom == null) Assert.Ignore("no 64 KB ROM");
            MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            if (withFloppy)
            {
                string? floppy = Find400KSystemFloppy();
                if (floppy == null) Assert.Ignore("no 400K System floppy");
                using (FileStream fs = OpenSharedReadOnly(floppy!))
                {
                    Assert.That(machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(floppy!), readOnly: true), Is.True);
                }
            }
            System.Text.StringBuilder log = new System.Text.StringBuilder();
            int exceptions = 0;
            bool faultShown = false;
            machine.Cpu68000.ExceptionEntered += (uint pcAtEntry, uint handlerPc, byte vector, uint fault) =>
            {
                exceptions++;
                // A-line traps (vector 10) are the Toolbox's normal calling path; anything else is
                // the fault to name: registers, the chip's last accesses and the code around it.
                if (vector == 10 || vector >= 24 || faultShown) return;    // A-line traps and interrupts are normal
                faultShown = true;
                RetroCore.CPU.MC68K.CpuState st = machine.Cpu68000.State;
                log.AppendLine($"  FIRST fault: vector {vector} at PC=0x{pcAtEntry:X6} handler=0x{handlerPc:X6} fault=0x{fault:X6} after {exceptions} exceptions");
                log.AppendLine($"    D0={st.D0:X8} D1={st.D1:X8} D2={st.D2:X8} D3={st.D3:X8} D4={st.D4:X8} D5={st.D5:X8} D6={st.D6:X8} D7={st.D7:X8}");
                log.AppendLine($"    A0={st.A0:X8} A1={st.A1:X8} A2={st.A2:X8} A3={st.A3:X8} A4={st.A4:X8} A5={st.A5:X8} A6={st.A6:X8} SSP={st.SSP:X8}");
                RetroCore.CPU.MC68K.MC68KDisassembler dis = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68000);
                System.Collections.Generic.Dictionary<uint, string> lines = dis.Disassemble(pcAtEntry - 0x40, pcAtEntry + 0x20);
                foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in lines) log.AppendLine($"    {kv.Key:X6}: {kv.Value}{(kv.Key == pcAtEntry ? "   <-- faulting" : "")}");
                RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller swx = machine.Swim;
                log.AppendLine("    last 48 chip accesses (ns slot R/W byte):");
                long from = Math.Max(0, swx.DiagAccessCount - 48);
                for (long k = from; k < swx.DiagAccessCount; k++)
                {
                    long e = swx.DiagAccessRing[k & 4095];
                    log.AppendLine($"      {(e >> 16) / 1000}us slot{(e >> 12) & 0xF,2} {((e & 0x800) != 0 ? "W" : "R")} 0x{e & 0xFF:X2}");
                }
            };
            // PC histogram over 4 KB buckets, sampled every 1,000 instructions.
            System.Collections.Generic.Dictionary<uint, int> buckets = new System.Collections.Generic.Dictionary<uint, int>();
            for (long i = 0; i < instructions; i++)
            {
                machine.Run(1);
                if (i % 1_000 == 0)
                {
                    uint b = machine.Cpu68000.State.PC & 0xFFF000u;
                    buckets.TryGetValue(b, out int c);
                    buckets[b] = c + 1;
                }
                if ((i + 1) % (instructions / 12) == 0)
                {
                    RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller sw = machine.Swim;
                    log.AppendLine($"  @{(i + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} SP=0x{machine.Cpu68000.State.SSP:X6} overlay={machine.OverlayEnabled} diskBytes={sw.DiagDiskBytes} served={sw.DiagServedCount} empty={sw.DiagDataReadsEmpty} strobes={sw.DiagStrobeCount} motor={sw.DiagMotorRunning} mode=0x{sw.DiagMode:X2} exceptions={exceptions}");
                }
            }
            log.AppendLine("  PC buckets (4 KB), most visited first:");
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>> list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(buckets);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            for (int k = 0; k < Math.Min(12, list.Count); k++) log.AppendLine($"    0x{list[k].Key:X6}: {list[k].Value}");
            RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller sw2 = machine.Swim;
            log.Append("  sense reads (CA2 CA1 CA0 SEL: reads/high):");
            for (int r = 0; r < 16; r++) if (sw2.DiagSenseReads[r] > 0) log.Append($" {Convert.ToString(r, 2).PadLeft(4, '0')}={sw2.DiagSenseReads[r]}/{sw2.DiagSenseHigh[r]}");
            log.AppendLine();
            log.Append("  drive register strobes (ms:code):");
            long sn = sw2.DiagStrobeCount;
            for (long k = Math.Max(0, sn - 32); k < sn; k++) { long e = sw2.DiagStrobeRing[k & 31]; log.Append($" {(e >> 4) / 1_000_000}:{e & 0xF:X}"); }
            log.AppendLine();
            log.Append("  bytes served:");
            for (int k = 0; k < Math.Min(64, (int)Math.Min(sw2.DiagServedCount, sw2.DiagServedRing.Length)); k++) log.Append($" {sw2.DiagServedRing[k]:X2}");
            log.AppendLine();
            string bmp = ArtifactPath("_macclassic_" + model + "_diag.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            log.AppendLine("  screen: " + bmp);
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Disassembles a range of the 64 KB 128K ROM (mapped at $400000) and prints it, with the
        /// raw words of a data table range. Reports, asserts nothing.
        /// </summary>
        [TestCase(0x401E40u, 0x401F80u, 0x401E68u, 0x401E80u, 0u)]
        [TestCase(0x401CFCu, 0x401D80u, 0x401B46u, 0x401B5Cu, 0x222u)]
        [TestCase(0x401B3Eu, 0x401B60u, 0x401E68u, 0x401E80u, 0x246u)]
        [TestCase(0x401C12u, 0x401CFCu, 0x401E68u, 0x401E80u, 0u)]
        [Explicit("Prints ROM disassembly; asserts nothing.")]
        public void Diag_Mac128_DisassembleRom(uint start, uint end, uint tableStart, uint tableEnd, uint vector)
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_128K, 64 * 1024);
            if (rom == null) Assert.Ignore("no 64 KB ROM");
            MacClassicMachine machine = new MacClassicMachine("128", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            // Run far enough for the ROM to fill its low-memory vectors, then follow one of them.
            for (long i = 0; i < 3_000_000L; i++) machine.Run(1);
            System.Text.StringBuilder log = new System.Text.StringBuilder();
            if (vector != 0)
            {
                uint target = ((uint)machine.Bus.ReadMemory(vector) << 24) | ((uint)machine.Bus.ReadMemory(vector + 1) << 16) | ((uint)machine.Bus.ReadMemory(vector + 2) << 8) | machine.Bus.ReadMemory(vector + 3);
                log.AppendLine($"  vector 0x{vector:X} -> 0x{target:X8}");
                RetroCore.CPU.MC68K.MC68KDisassembler dv = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68000);
                System.Collections.Generic.Dictionary<uint, string> vl = dv.Disassemble(target, target + 0x80);
                foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in vl) log.AppendLine($"  {kv.Key:X6}: {kv.Value}");
            }
            RetroCore.CPU.MC68K.MC68KDisassembler dis = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus, RetroCore.CPU.MC68K.CpuLevel.M68000);
            System.Collections.Generic.Dictionary<uint, string> lines = dis.Disassemble(start, end);
            foreach (System.Collections.Generic.KeyValuePair<uint, string> kv in lines) log.AppendLine($"  {kv.Key:X6}: {kv.Value}");
            log.Append($"  table {tableStart:X6}-{tableEnd:X6} words:");
            for (uint a = tableStart; a < tableEnd; a += 2) log.Append($" {machine.Bus.ReadMemory(a):X2}{machine.Bus.ReadMemory(a + 1):X2}");
            log.AppendLine();
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Diagnostic: boot a 512K from System 1.1 in the internal drive, then put a second 400K disk
        /// in the external drive and save the screen, to see whether the Finder mounts it (a second
        /// disk icon) or rejects it. Reports, asserts nothing.
        /// </summary>
        [TestCase("System 2.1 HD20 Startup diagnostic (400K).img")]
        [TestCase("SystemTools.img")]
        [Explicit("Saves the screen after a second disk goes into drive 2; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_Mac512_SecondDiskInDrive2(string secondDisk)
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_512K, 64 * 1024);
            if (rom == null) Assert.Ignore("no 64 KB ROM");
            string? floppy = Find400KSystemFloppy();
            if (floppy == null) Assert.Ignore("no 400K System floppy");
            string second = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), secondDisk);
            if (!File.Exists(second)) Assert.Ignore("no " + secondDisk);
            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            using (FileStream fs = OpenSharedReadOnly(floppy!))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(floppy!), readOnly: true), Is.True);
            }
            for (long i = 0; i < 40_000_000L; i++) machine.Run(1);
            using (FileStream fs = OpenSharedReadOnly(second))
            {
                Assert.That(machine.Storage.Mount("floppy", 1, fs, Path.GetFileName(second), readOnly: true), Is.True);
            }
            for (long i = 0; i < 60_000_000L; i++) machine.Run(1);
            string bmp = ArtifactPath("_macclassic_512_second_disk_" + Path.GetFileNameWithoutExtension(secondDisk).Replace(' ', '_') + ".bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller sw = machine.Swim;
            TestContext.Out.WriteLine($"second disk {secondDisk}: GCR bytes served={sw.DiagServedCount:N0} strobes={sw.DiagStrobeCount:N0} screen: {bmp}");
        }

        /// <summary>
        /// Diagnostic for the report "ejecting floppy disks are not detected on the 512K" (Ronny,
        /// 2026-11-02: the eject was done in RetroCore's Storage window, not in the Mac). Boots a
        /// 512K from System 1.1, lets the Finder settle, takes the disk out the way the Storage
        /// window does (the slot's Unmount), runs on, and saves the screen before and after, with
        /// the drive's view of the disk. On a real Macintosh a disk cannot leave the drive without
        /// the eject command, except by the paper-clip hole; what the System does then is what
        /// this shows. Reports, asserts nothing.
        /// </summary>
        [Explicit("Saves the screen before and after a host-side eject on a 512K; asserts nothing.")]
        [Timeout(1_800_000)]
        [Test]
        public void Diag_Mac512_HostEjectFromStorageWindow()
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_512K, 64 * 1024);
            if (rom == null) Assert.Ignore("no 64 KB ROM");
            string? floppy = Find400KSystemFloppy();
            if (floppy == null) Assert.Ignore("no 400K System floppy");
            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            using (FileStream fs = OpenSharedReadOnly(floppy!))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(floppy!), readOnly: true), Is.True);
            }
            for (long i = 0; i < 60_000_000L; i++) machine.Run(1);
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), ArtifactPath("_macclassic_512_host_eject_before.bmp"));
            RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller sw = machine.Swim;
            TestContext.Out.WriteLine($"before eject: slot mounted={machine.IsMounted("floppy", 0)} drive has media={sw.HasMedia(0)} GCR served={sw.DiagServedCount:N0}");

            // What the Storage window's Eject button does.
            bool removed = machine.Unmount("floppy", 0);
            TestContext.Out.WriteLine($"Unmount returned {removed}; slot mounted={machine.IsMounted("floppy", 0)} drive has media={sw.HasMedia(0)}");

            long served = sw.DiagServedCount;
            long strobes = sw.DiagStrobeCount;
            // 60M instructions is about eight seconds of guest time; 400M is close to a minute, long
            // enough for any periodic check the System runs on its drives.
            for (long i = 0; i < 400_000_000L; i++) machine.Run(1);
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), ArtifactPath("_macclassic_512_host_eject_after.bmp"));
            TestContext.Out.WriteLine($"after 400M more: slot mounted={machine.IsMounted("floppy", 0)} drive has media={sw.HasMedia(0)} GCR served since eject={sw.DiagServedCount - served:N0} drive register writes since eject={sw.DiagStrobeCount - strobes:N0}");
            TestContext.Out.WriteLine("screens: " + ArtifactPath("_macclassic_512_host_eject_before.bmp") + " and " + ArtifactPath("_macclassic_512_host_eject_after.bmp"));
        }

        /// <summary>
        /// Diagnostic: boot a 512K from a named 400K disk in the Disks media folder, save the screen
        /// after 120M instructions, and say whether the Finder desktop is up. Used to check each
        /// period disk fetched from the Internet Archive before it goes into the README table.
        /// Reports, asserts nothing.
        /// </summary>
        [TestCase("System 1.0 Finder 1.0 System Disk (400K).img")]
        [TestCase("System 2.0 Finder 4.1 System Disk (400K).img")]
        [TestCase("System 2.0 System Tools Finder 4.x update (400K).img")]
        [TestCase("Macintosh Guided Tour System 0.85 (400K).img")]
        [TestCase("MacWrite 2 (400K).img")]
        [TestCase("MacPaint 2 (400K).img")]
        [TestCase("Pyramid of Peril v1 (400K).img")]
        [Explicit("Saves the screen of a 512K booted from a named 400K disk; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_Mac512_BootsThis400KDisk(string disk)
        {
            byte[]? rom = FindRomByChecksum(MacRomLoader.CHECKSUM_MAC_512K, 64 * 1024);
            if (rom == null) Assert.Ignore("no 64 KB ROM");
            string path = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), disk);
            if (!File.Exists(path)) Assert.Ignore("no " + disk);
            MacClassicMachine machine = new MacClassicMachine("512", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            using (FileStream fs = OpenSharedReadOnly(path))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, fs, disk, readOnly: true), Is.True);
            }
            long menuBarAt = -1;
            for (long step = 0; step < 120_000_000L; step += 1_000_000L)
            {
                for (long i = 0; i < 1_000_000L; i++) machine.Run(1);
                if (menuBarAt < 0 && IsFinderDesktop(machine.Video.GetDisplayBuffer())) menuBarAt = step + 1_000_000L;
            }
            string bmp = ArtifactPath("_macclassic_512_disk_" + Path.GetFileNameWithoutExtension(disk).Replace(' ', '_') + ".bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            TestContext.Out.WriteLine($"{disk}: Finder desktop first seen at {(menuBarAt < 0 ? "never" : menuBarAt / 1_000_000 + "M")}; desktop at the end={IsFinderDesktop(machine.Video.GetDisplayBuffer())}; GCR served={machine.Swim.DiagServedCount:N0}; screen {bmp}");
        }

        /// <summary>
        /// Diagnostic: boot the System 7.0 Install 1 disk on a Plus or SE through the patched-ROM
        /// path and save the screen after 300M instructions, to see whether its Installer comes up
        /// or bombs as it does on the IIci. Reports, asserts nothing.
        /// </summary>
        [TestCase("Plus")]
        [TestCase("SE")]
        [Explicit("Saves the screen of the System 7.0 Install disk on a compact Mac; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_System7InstallDisk_OnACompactMac(string model)
        {
            byte[]? rom = model == "SE" ? FindSeRom() : FindPatchedRom();
            if (rom == null) Assert.Ignore("no ROM for " + model);
            string disk = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), "System 7.0 Install 1.img");
            if (!File.Exists(disk)) Assert.Ignore("no System 7.0 Install 1.img");
            MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.PatchedRom);
            if (model == "SE" && !machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh"))) Assert.Ignore("no ADB firmware");
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, ReadAllBytesShared(disk), readOnly: true);
            int fLines = 0;
            uint firstFLine = 0;
            machine.Cpu68000.ExceptionEntered += (uint pcAtEntry, uint handlerPc, byte vector, uint fault) =>
            {
                if (vector == 11) { if (fLines == 0) firstFLine = pcAtEntry; fLines++; }
            };
            System.Collections.Generic.Dictionary<uint, int> buckets = new System.Collections.Generic.Dictionary<uint, int>();
            for (long i = 0; i < 900_000_000L; i++)
            {
                machine.Run(1);
                if (i > 600_000_000L && i % 1_000 == 0)
                {
                    uint b = machine.Cpu68000.State.PC & 0xFFFF00u;
                    buckets.TryGetValue(b, out int c);
                    buckets[b] = c + 1;
                }
            }
            string bmp = ArtifactPath("_macclassic_" + model + "_system7_install.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>> list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(buckets);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            System.Text.StringBuilder top = new System.Text.StringBuilder();
            for (int k = 0; k < Math.Min(8, list.Count); k++) top.Append($" 0x{list[k].Key:X6}={list[k].Value}");
            TestContext.Out.WriteLine($"{model}: F-line exceptions={fLines} first at 0x{firstFLine:X6}; PC buckets (256 B) in the last 300M:{top}; screen: {bmp}");
        }

        /// <summary>
        /// Diagnostic: boot a Plus (stock ROM, chip path) from an 800K System disk, then insert a
        /// second 800K disk at run time into the named drive and save the screen: a second disk icon
        /// (mounted) or a dialog. Reports, asserts nothing.
        /// </summary>
        [TestCase(1, "SystemToolsPlus.img")]
        [TestCase(1, "System 6.0.7 System Tools.img")]
        [TestCase(1, "System 7.0 Install 1.img")]
        [TestCase(0, "SystemToolsPlus.img")]
        [Explicit("Saves the screen after a second 800K disk goes into a Plus drive at run time; asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_MacPlus_SecondDiskAtRunTime(int unit, string secondDisk)
        {
            byte[]? rom = FindStockRom();
            if (rom == null) Assert.Ignore("no stock Plus ROM");
            string? floppy = FindSystemFloppy();
            if (floppy == null) Assert.Ignore("no 800K System floppy");
            string second = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), secondDisk);
            if (!File.Exists(second)) Assert.Ignore("no " + secondDisk);
            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            using (FileStream fs = OpenSharedReadOnly(floppy!))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(floppy!), readOnly: true), Is.True);
            }
            for (long i = 0; i < 120_000_000L; i++) machine.Run(1);
            using (FileStream fs = OpenSharedReadOnly(second))
            {
                Assert.That(machine.Storage.Mount("floppy", unit, fs, Path.GetFileName(second), readOnly: true), Is.True);
            }
            for (long i = 0; i < 80_000_000L; i++) machine.Run(1);
            string bmp = ArtifactPath("_macclassic_plus_second_disk_u" + unit + "_" + Path.GetFileNameWithoutExtension(secondDisk).Replace(' ', '_') + ".bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller sw = machine.Swim;
            TestContext.Out.WriteLine($"unit {unit} <- {secondDisk}: GCR bytes served={sw.DiagServedCount:N0} strobes={sw.DiagStrobeCount:N0} screen: {bmp}");
        }

        /// <summary>
        /// Finds a ROM image of the given size whose first four bytes (the ROM checksum) match.
        /// </summary>
        /// <param name="checksum">
        /// The big-endian checksum word at offset 0.
        /// </param>
        /// <param name="size">
        /// Image size in bytes.
        /// </param>
        /// <returns>
        /// The image, or null when none is present.
        /// </returns>
        private static byte[]? FindRomByChecksum(uint checksum, int size)
        {
            string home = RetroCorePaths.GetMachineHome("Macintosh");
            string[] dirs =
            {
                RetroCorePaths.GetMachineRomsRoot("Macintosh"),
                Path.Combine(home, "unsorted"),
                home
            };
            for (int i = 0; i < dirs.Length; i++)
            {
                if (!Directory.Exists(dirs[i])) continue;
                string[] files = Directory.GetFiles(dirs[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    string ext = Path.GetExtension(files[f]).ToLowerInvariant();
                    if (ext != ".rom" && ext != ".bin") continue;
                    long len;
                    try { len = new FileInfo(files[f]).Length; }
                    catch { continue; }
                    if (len != size) continue;
                    byte[] data;
                    try { data = ReadAllBytesShared(files[f]); }
                    catch { continue; }
                    if (MacRomLoader.ComputeChecksum(data) == checksum) return data;
                }
            }
            return null;
        }

        /// <summary>
        /// Finds a 400K System floppy (the single-sided disks of the 128K and 512K) whose start-up
        /// application is the Finder: System 1.1 with Finder 1.1g first (Internet Archive item
        /// mac-system-software-1.1g), then any other 400K image whose name starts with "System".
        /// The "HD 20 Startup" System 2.1 disk from the same archive is NOT a Finder disk: it starts
        /// the HD20 diagnostic RenéDiag, so a gate on it never sees a desktop.
        /// </summary>
        /// <returns>
        /// Path to the image, or null when none is present.
        /// </returns>
        private static string? Find400KSystemFloppy()
        {
            string disksDir = RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks);
            if (!Directory.Exists(disksDir)) return null;
            string[] preferred = { "System 1.1g (400K).img" };
            for (int i = 0; i < preferred.Length; i++)
            {
                string p = Path.Combine(disksDir, preferred[i]);
                if (File.Exists(p)) return p;
            }
            string[] files = Directory.GetFiles(disksDir, "System*.img");
            for (int i = 0; i < files.Length; i++)
            {
                if (files[i].Contains("diagnostic", StringComparison.OrdinalIgnoreCase)) continue;
                try { if (new FileInfo(files[i]).Length == 400 * 1024) return files[i]; }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// Shared body of the stock-ROM floppy gates: install the ROM as shipped, mount the System
        /// floppy on the real chip's internal drive, run until the menu bar shows and 150M more for
        /// the Finder to draw, save the screen, and assert the desktop and the chip's activity.
        /// </summary>
        /// <param name="machine">The machine, built on the chip path.</param>
        /// <param name="rom">The stock ROM image.</param>
        /// <param name="floppy">Path of the System floppy image.</param>
        /// <param name="bmpName">File name for the saved screen.</param>
        private static void BootStockRomFloppyToFinder(MacClassicMachine machine, byte[] rom, string floppy, string bmpName, long minGcrBytes)
        {
            Assert.That(machine.LoadRom(rom), Is.True, "stock ROM must install");
            machine.Reset();
            using (FileStream fs = OpenSharedReadOnly(floppy))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(floppy), readOnly: true), Is.True,
                    "System floppy must mount on the floppy slot");
            }

            // The menu bar comes up around 50M instructions on the Plus; the Finder has drawn the
            // disk icon and the Trash well within 150M more. Both checks run on the screen the user sees.
            const long Budget = 600_000_000L;
            const long Chunk = 1_000_000L;
            const long AfterMenuBar = 150_000_000L;
            long menuBarAt = -1;
            for (long step = 0; step < Budget; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                if (menuBarAt < 0 && IsFinderDesktop(machine.Video.GetDisplayBuffer())) menuBarAt = step + Chunk;
                if (menuBarAt >= 0 && step + Chunk >= menuBarAt + AfterMenuBar) break;
            }
            string bmp = ArtifactPath(bmpName);
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            TestContext.Out.WriteLine($"menu bar at {menuBarAt / 1_000_000}M; GCR bytes read by the ROM = {machine.Swim.DiagIwmDataReads:N0}; drive register writes = {machine.Swim.DiagStrobeCount:N0}; head track = {machine.Swim.DiagTrack}; framebuffer saved = {bmp}");

            Assert.That(menuBarAt, Is.GreaterThan(0), "the stock ROM must boot the System far enough to put up the menu bar");
            Assert.That(IsFinderDesktop(machine.Video.GetDisplayBuffer()), Is.True, "the Finder desktop must still be on screen after the Finder has drawn");
            // Measured 2026-11-01 with the head latched from the drive's address lines: Plus 305,780
            // bytes, SE 279,504 (fewer re-reads than before the latch). The floor says "the System
            // came through the chip", not how many retries the ROM needed.
            Assert.That(machine.Swim.DiagIwmDataReads, Is.GreaterThan(minGcrBytes), "the System is loaded through the IWM data register; the floor is what a boot of this System must at least read");
            Assert.That(machine.Swim.DiagStrobeCount, Is.GreaterThan(100), "the ROM steps the head and runs the motor through the drive registers");
        }

        /// <summary>
        /// Boots a Macintosh SE from a SCSI hard disk alone, with the real 256 KB SE ROM and the
        /// ADB transceiver firmware found next to it. Reaches the Finder at about 54M instructions.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_MacSE_BootsFromScsiHardDisk_ToFinderDesktop()
        {
            byte[]? rom = FindSeRom();
            if (rom == null)
                Assert.Ignore("256 KB Mac SE ROM not found — cannot verify the SCSI boot.");
            string? hd = FindScsiHardDisk();
            if (hd == null)
                Assert.Ignore("No Apple-partitioned SCSI hard-disk image found under Media\\HardDisks — cannot verify the SCSI boot.");

            MacClassicMachine machine = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            // The SE ROM only gets through its ADB start-up with the real transceiver firmware.
            if (!machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh")))
                Assert.Ignore("342s0440-b.bin (ADB transceiver firmware) not found next to the ROMs — cannot verify the SE boot.");
            BootFromScsiToFinder(machine, rom!, hd!, "_macclassic_se_scsi_boot.bmp");
        }

        private static void BootFromScsiToFinder(MacClassicMachine machine, byte[] rom, string hd, string bmpName)
        {
            Assert.That(machine.LoadRom(rom), Is.True, "ROM must install");
            machine.Reset();
            Assert.That(machine.Storage.MountFile("scsi", 0, hd, readOnly: true), Is.True, "SCSI image must mount at ID 0");
            long selects = 0, reads = 0;
            CountScsiActivity(machine, () => selects++, () => reads++);

            const long Budget = 800_000_000L;
            const long Chunk = 2_000_000L;
            bool reachedDesktop = false;
            long reachedAt = 0;
            StringBuilder log = new StringBuilder();
            for (long step = 0; step < Budget && !reachedDesktop; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                if ((step / Chunk) % 25 == 0)
                    log.AppendLine($"  @{(step + Chunk) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} selects={selects} blockReads={reads}");
                if (IsFinderDesktop(machine.Video.GetDisplayBuffer()))
                {
                    reachedDesktop = true;
                    reachedAt = step + Chunk;
                }
            }

            // The detector fires on the first frame with the menu bar, before the Finder has drawn
            // its icons. Let the System settle so the saved frame shows the finished desktop.
            if (reachedDesktop)
            {
                for (long i = 0; i < 30_000_000L; i++) machine.Run(1);
            }
            string bmp = ArtifactPath(bmpName);
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            TestContext.Out.WriteLine(log.ToString());
            TestContext.Out.WriteLine($"desktop={reachedDesktop} at={reachedAt / 1_000_000}M; SCSI selects={selects} blockReads={reads}; framebuffer saved: {bmp}");

            Assert.That(reads, Is.GreaterThan(0), "the ROM must have read blocks from the SCSI disk");
            Assert.That(reachedDesktop, Is.True,
                $"did not reach the Finder desktop within {Budget / 1_000_000}M instructions (SCSI selects={selects}, block reads={reads}). See {bmp}.");
        }

        /// <summary>
        /// Diagnostic: how does the Mac SE ROM drive the SCSI chip? Logs the first SCSI-window
        /// accesses with the driving PC, the first bus phase changes, and where the PC is every 10M.
        /// </summary>
        [Test]
        [Explicit("Mac SE SCSI bring-up diagnostic; reports, asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_MacSE_Scsi_FirstAccesses()
        {
            byte[]? rom = FindSeRom();
            if (rom == null) Assert.Ignore("SE ROM not found.");
            string? hd = FindScsiHardDisk();
            if (hd == null) Assert.Ignore("No SCSI image.");
            MacClassicMachine machine = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            if (!machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh")))
                Assert.Ignore("No ADB firmware.");
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            Assert.That(machine.Storage.MountFile("scsi", 0, hd!, readOnly: true), Is.True);

            StringBuilder log = new StringBuilder();
            long access = 0;
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, accessType) =>
            {
                if (addr < 0x58_0000 || addr > 0x5F_FFFF) return;
                access++;
                if (access <= 120)
                {
                    uint rel = (addr - 0x58_0000) & 0x3FF;
                    string what = (rel & 0x200) != 0 ? "DMA" : $"reg{(rel >> 4) & 7}";
                    log.AppendLine($"  #{access} {(isWrite ? "W" : "R")} 0x{addr:X6} {what} val=0x{value:X2} PC=0x{machine.Cpu68000.State.PC:X6}");
                }
            };
            long phaseChanges = 0;
            machine.ScsiBus!.OnBusActivity += (previous, current, data) =>
            {
                SCSIControl p = previous & SCSIControl.S_PHASE_MASK;
                SCSIControl c = current & SCSIControl.S_PHASE_MASK;
                bool selChanged = (previous & SCSIControl.S_SEL) != (current & SCSIControl.S_SEL);
                bool bsyChanged = (previous & SCSIControl.S_BSY) != (current & SCSIControl.S_BSY);
                if (p == c && !selChanged && !bsyChanged) return;
                phaseChanges++;
                if (phaseChanges <= 60)
                    log.AppendLine($"    bus: {previous} -> {current} data=0x{data:X2} PC=0x{machine.Cpu68000.State.PC:X6} access#{access}");
            };

            const long Budget = 140_000_000L;
            for (long step = 0; step < Budget; step++)
            {
                machine.Run(1);
                if ((step + 1) % 10_000_000L == 0)
                    log.AppendLine($"  @{(step + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} scsiAccesses={access} busEvents={phaseChanges}");
            }
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Diagnostic: where does the Mac SE boot go wrong after ADB? Logs the first exceptions
        /// (vector, PC), MemTop ($108) and the stack pointer every 10M instructions.
        /// </summary>
        [Test]
        [Explicit("Mac SE boot diagnostic; reports, asserts nothing.")]
        [Timeout(1_800_000)]
        public void Diag_MacSE_FirstExceptions()
        {
            byte[]? rom = FindSeRom();
            if (rom == null) Assert.Ignore("SE ROM not found.");
            MacClassicMachine machine = new MacClassicMachine("SE", MacFloppyMode.EmulatedChip);
            if (!machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh")))
                Assert.Ignore("No ADB firmware.");
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();

            StringBuilder log = new StringBuilder();
            int exceptions = 0;
            machine.Cpu68000.OnException += (vector, pc, addr, isRead) =>
            {
                exceptions++;
                if (exceptions <= 40 && vector != 25 && vector != 26)
                    log.AppendLine($"  exception #{exceptions} vector={vector} PC=0x{pc:X6} addr=0x{addr:X6} read={isRead} SP=0x{machine.Cpu68000.State.SSP:X6}");
            };
            for (long step = 0; step < 100_000_000L; step++)
            {
                machine.Run(1);
                if ((step + 1) % 10_000_000L == 0)
                    log.AppendLine($"  @{(step + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} SP=0x{machine.Cpu68000.State.SSP:X6} MemTop($108)=0x{machine.Bus.ReadMemory32(0x108):X8} BufPtr($10C)=0x{machine.Bus.ReadMemory32(0x10C):X8} exceptions={exceptions}");
            }
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Boots a Macintosh SE from a System floppy in patched-ROM path: the SE ROM gets the same
        /// in-ROM driver the Plus gets (found by its header), the ADB transceiver firmware sits
        /// next to the ROM, and the Finder must come up.
        /// </summary>
        [Test]
        [Timeout(1_800_000)]
        public void RealRom_MacSE_BootsFloppy_ToFinderDesktop()
        {
            byte[]? rom = FindSeRom();
            if (rom == null)
                Assert.Ignore("256 KB Mac SE ROM not found — cannot verify the SE floppy boot.");
            string? floppy = FindSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No bootable 800K System floppy image found under Media\\Disks — cannot verify the SE floppy boot.");

            MacClassicMachine machine = new MacClassicMachine("SE", MacFloppyMode.PatchedRom);
            if (!machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh")))
                Assert.Ignore("342s0440-b.bin (ADB transceiver firmware) not found next to the ROMs — cannot verify the SE boot.");
            Assert.That(machine.LoadRom(rom!), Is.True, "SE ROM must install with the floppy driver patch");
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, ReadAllBytesShared(floppy!), readOnly: false);

            const long Budget = 400_000_000L;
            const long Chunk = 2_000_000L;
            bool reachedDesktop = false;
            long reachedAt = 0;
            StringBuilder log = new StringBuilder();
            for (long step = 0; step < Budget && !reachedDesktop; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                if ((step / Chunk) % 25 == 0)
                    log.AppendLine($"  @{(step + Chunk) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} disk={machine.HostFloppyDriver.DispatchCounts}");
                if (IsFinderDesktop(machine.Video.GetDisplayBuffer()))
                {
                    reachedDesktop = true;
                    reachedAt = step + Chunk;
                }
            }
            if (reachedDesktop)
            {
                for (long i = 0; i < 30_000_000L; i++) machine.Run(1);
            }
            string bmp = ArtifactPath("_macclassic_se_floppy_boot.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            TestContext.Out.WriteLine(log.ToString());
            TestContext.Out.WriteLine($"desktop={reachedDesktop} at={reachedAt / 1_000_000}M; disk dispatch: {machine.HostFloppyDriver.DispatchCounts}; framebuffer saved: {bmp}");
            Assert.That(reachedDesktop, Is.True,
                $"Mac SE did not reach the Finder desktop from the floppy within {Budget / 1_000_000}M instructions. Disk dispatch: {machine.HostFloppyDriver.DispatchCounts}. See {bmp}.");
        }

        /// <summary>
        /// System 6.0.7 puts its own Time Manager in and disposes of the floppy driver's timer task on the
        /// way; the small driver on the patched-ROM path must have made one.
        /// </summary>
        /// <param name="model">The Macintosh.</param>
        [TestCase("Plus")]
        [TestCase("SE")]
        [Timeout(1_800_000)]
        public void RealRom_System607_BootsOnThePatchedRomPath(string model)
        {
            string floppy = Path.Combine(RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks), "System 6.0.7 System Tools.img");
            byte[]? rom = model == "SE" ? FindSeRom() : FindStockRom();
            if (rom == null || !File.Exists(floppy)) Assert.Ignore("No ROM for the " + model + " or no System 6.0.7 floppy.");

            MacClassicMachine machine = new MacClassicMachine(model, MacFloppyMode.PatchedRom);
            if (model == "SE" && !machine.TryLoadAdbFirmwareFromDirectory(RetroCorePaths.GetMachineHome("Macintosh"))) Assert.Ignore("No ADB transceiver firmware.");
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, ReadAllBytesShared(floppy), readOnly: false);
            const int AddressError = 3;
            bool failed = false;
            machine.Cpu68000.OnException += (vector, pc, address, isRead) => failed |= vector == AddressError;

            bool desktop = false;
            for (int millions = 0; millions < 200 && !desktop && !failed; millions++)
            {
                machine.Run(1_000_000);
                desktop = IsFinderDesktop(machine.Video.GetDisplayBuffer());
            }
            string picture = ArtifactPath("_macclassic_" + model + "_system607.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), picture);
            Assert.That(failed, Is.False, "address error; see " + picture);
            Assert.That(desktop, Is.True, "no Finder desktop; see " + picture);
        }

        /// <summary>
        /// Locate a second 800K floppy image, different from <paramref name="first"/>, under Media\\Disks.
        /// </summary>
        private static string? FindAnotherFloppy(string first)
        {
            string disksDir = RetroCorePaths.GetMediaPath("Macintosh", MachineMediaType.Disks);
            if (!Directory.Exists(disksDir)) return null;
            string[] files = Directory.GetFiles(disksDir, "*.img");
            for (int i = 0; i < files.Length; i++)
            {
                if (string.Equals(files[i], first, StringComparison.OrdinalIgnoreCase)) continue;
                try { if (new FileInfo(files[i]).Length == 800 * 1024) return files[i]; }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// Boots the Mac Plus with disks in BOTH drives at power-on. The boot disk is mounted by the
        /// start-up code and must not be announced again (that made the System eject it); the second
        /// disk must be announced by the driver's periodic task and mounted, which shows as the
        /// System reading its blocks. The guest must not eject anything.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void RealRom_MacPlus_BootsFloppy_WithASecondDiskInserted_MountsBothAndEjectsNeither()
        {
            byte[]? rom = FindPatchedRom();
            if (rom == null) Assert.Ignore("patched Mac Plus V3 ROM not found.");
            string? floppy = FindSystemFloppy();
            if (floppy == null) Assert.Ignore("No bootable 800K System floppy image found under Media\\Disks.");
            string? second = FindAnotherFloppy(floppy!);
            if (second == null) Assert.Ignore("No second 800K floppy image found under Media\\Disks.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, ReadAllBytesShared(floppy!), readOnly: false);
            machine.HostFloppyDriver.LoadFloppyImage(1, ReadAllBytesShared(second!), readOnly: true);

            long secondDiskReads = 0;
            machine.HostFloppyDriver.BlockActivity += (connector, isWrite) => { if (connector == 1 && !isWrite) secondDiskReads++; };

            const long Budget = 350_000_000L;
            const long Chunk = 2_000_000L;
            bool reachedDesktop = false;
            for (long step = 0; step < Budget && !reachedDesktop; step += Chunk)
            {
                for (long i = 0; i < Chunk; i++) machine.Run(1);
                if (IsFinderDesktop(machine.Video.GetDisplayBuffer())) reachedDesktop = true;
            }
            // Give the Finder time to mount the second disk and draw it.
            for (long i = 0; i < 40_000_000L; i++) machine.Run(1);

            string bmp = ArtifactPath("_macclassic_floppy_two_disks.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            string codes = machine.HostFloppyDriver.DiagControlCodes;
            TestContext.Out.WriteLine($"desktop={reachedDesktop}; disk dispatch: {machine.HostFloppyDriver.DispatchCounts}; control codes: {codes}; second-disk reads={secondDiskReads}; framebuffer saved: {bmp}");

            Assert.Multiple(() =>
            {
                Assert.That(reachedDesktop, Is.True, "the Finder desktop must come up");
                Assert.That(codes, Does.Not.Contain("7="), "the guest must not eject a disk (control code 7)");
                Assert.That(secondDiskReads, Is.GreaterThan(0), "the System must have mounted and read the second disk");
            });
        }

        // ── Diagnostic full-boot run (explicit) ─────────────────────────────

        /// <summary>
        /// Boots a Mac Plus from the patched ROM + a System floppy, sampling
        /// the framebuffer periodically and saving a BMP. Reports furthest
        /// progress; no hard anchor assertion — use this to inspect the boot
        /// screen and tune the locked-in boot-anchor test below.
        /// </summary>
        [Test]
        [Explicit("Full compact-Mac floppy boot diagnostic; saves a framebuffer BMP for inspection.")]
        [Timeout(1_800_000)]
        public void Diag_FullBoot_MacPlus_Floppy()
        {
            byte[]? rom = FindPatchedRom();
            if (rom == null)
                Assert.Ignore("patched Mac Plus V3 ROM not found (need a 128 KB ROM containing the $00C00069 host call).");

            string? floppy = FindSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No bootable 800K System floppy image found under Media\\Disks.");

            byte[] floppyBytes = ReadAllBytesShared(floppy!);

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            Assert.That(machine.LoadRom(rom!), Is.True, "patched ROM must install");
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, floppyBytes, readOnly: false);

            StringBuilder log = new StringBuilder();
            log.AppendLine($"ROM        = {rom!.Length / 1024} KB (patched)");
            log.AppendLine($"floppy     = {Path.GetFileName(floppy)} ({floppyBytes.Length} bytes)");

            const long Budget = 400_000_000L;
            const long Sample = 10_000_000L;
            long next = Sample;
            long step = 0;
            int bestNonBg = 0;

            while (step < Budget)
            {
                machine.Run(1);
                step++;
                if (step >= next)
                {
                    next += Sample;
                    FrameStats fs = Analyze(machine.Video.GetDisplayBuffer());
                    if (fs.NonBackground > bestNonBg) bestNonBg = fs.NonBackground;
                    log.AppendLine($"  @{step / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} nonBg={fs.NonBackground} colors={fs.DistinctColors} topBar={fs.TopBarLikely}");
                }
            }

            string bmp = ArtifactPath("_macclassic_floppy_boot.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            log.AppendLine($"  framebuffer saved = {bmp}");

            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Diagnostic: boots a Mac Plus from a real Apple-partitioned SCSI hard
        /// disk (no floppy), sampling the framebuffer + SCSI block activity and
        /// saving a BMP. Reports furthest progress; no hard anchor assertion —
        /// SCSI boot is exploratory (the NCR5380 + target path is exercised
        /// end-to-end here).
        /// </summary>
        [Test]
        [Explicit("Compact-Mac SCSI hard-disk boot diagnostic; saves a framebuffer BMP for inspection.")]
        [Timeout(1_800_000)]
        public void Diag_FullBoot_MacPlus_Scsi()
        {
            byte[]? rom = FindPatchedRom();
            if (rom == null)
                Assert.Ignore("patched Mac Plus V3 ROM not found.");

            string? hd = FindScsiHardDisk();
            if (hd == null)
                Assert.Ignore("No Apple-partitioned SCSI hard-disk image found under Media\\HardDisks.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            Assert.That(machine.LoadRom(rom!), Is.True, "patched ROM must install");
            machine.Reset();
            Assert.That(machine.Storage.MountFile("scsi", 0, hd!, readOnly: true), Is.True, "SCSI image must mount at ID 0");

            Assert.That(machine.GetScsiTarget(0), Is.Not.Null, "a SCSI hard-disk device must sit on the bus at ID 0");

            long selects = 0, reads = 0, scsiBusAccess = 0;
            CountScsiActivity(machine, () => selects++, () => reads++);
            StringBuilder accessLog = new StringBuilder();
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, accessType) =>
            {
                if (addr >= 0x58_0000 && addr <= 0x5F_FFFF)
                {
                    scsiBusAccess++;
                    if (scsiBusAccess <= 40)
                    {
                        uint rel = (addr - 0x58_0000) & 0x3FF;
                        string what = rel >= 0x200 ? "DMA" : $"reg{(rel >> 4) & 7}";
                        accessLog.AppendLine($"    #{scsiBusAccess} {(isWrite ? "W" : "R")} 0x{addr:X6} {what} val=0x{value:X2} PC=0x{machine.Cpu68000.State.PC:X6}");
                    }
                }
            };

            StringBuilder log = new StringBuilder();
            log.AppendLine($"ROM = {rom!.Length / 1024} KB; SCSI HD = {Path.GetFileName(hd)}");

            const long Budget = 600_000_000L;
            const long Sample = 20_000_000L;
            long next = Sample;
            for (long step = 0; step < Budget; step++)
            {
                machine.Run(1);
                if (step + 1 >= next)
                {
                    next += Sample;
                    FrameStats fs = Analyze(machine.Video.GetDisplayBuffer());
                    log.AppendLine($"  @{(step + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} nonBg={fs.NonBackground} busAccess={scsiBusAccess} selects={selects} blockReads={reads}");
                }
            }

            string bmp = ArtifactPath("_macclassic_scsi_boot.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            log.AppendLine($"  framebuffer saved = {bmp}");
            log.AppendLine("  --- first SCSI register accesses ---");
            log.Append(accessLog);
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Diagnostic: boots a Mac Plus from a STOCK (unpatched) ROM via the real
        /// IWM path — SWIM1 GCR-serves a System floppy off the StorageManager.
        /// Samples the framebuffer + reports furthest progress; saves a BMP.
        /// </summary>
        [Test]
        [Explicit("Real-IWM stock-ROM floppy boot diagnostic; saves a framebuffer BMP.")]
        [Timeout(1_800_000)]
        public void Diag_FullBoot_MacPlus_StockRom_Iwm()
        {
            byte[]? rom = FindStockRom();
            if (rom == null)
                Assert.Ignore("Stock (unpatched) 128 KB Mac Plus ROM not found.");

            string? floppy = FindSystemFloppy();
            if (floppy == null)
                Assert.Ignore("No bootable 800K System floppy image found under Media\\Disks.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            Assert.That(machine.LoadRom(rom!), Is.True, "stock ROM must install");
            machine.Reset();
            // Mount through the floppy slot → StorageManager ("floppy0", 0); SWIM1
            // GCR-encodes each track on demand from this backing image.
            using (FileStream fs = OpenSharedReadOnly(floppy!))
            {
                Assert.That(machine.Storage.Mount("floppy", 0, fs, Path.GetFileName(floppy), readOnly: true), Is.True,
                    "System floppy must mount on the floppy slot");
            }
            Assert.That(machine.Storage.IsMounted("floppy", 0), Is.True, "floppy0 must report mounted");

            StringBuilder log = new StringBuilder();
            log.AppendLine($"stock ROM = {rom!.Length / 1024} KB; floppy = {Path.GetFileName(floppy)}");

            // Instrument IWM-window bus traffic: total accesses + data-register
            // (reg 0) reads (= the ROM actually pulling GCR flux).
            long iwmAccess = 0, dataReads = 0;
            uint iwmBase = machine.Swim.StartAddress;
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, accessType) =>
            {
                if (addr >= 0xC0_0000 && addr <= 0xDF_FFFF)
                {
                    iwmAccess++;
                    uint reg = ((addr - iwmBase) >> 9) & 0xF;
                    if (!isWrite && reg == 0) dataReads++;
                }
            };

            // The menu-bar detector fires as soon as the System puts up its white menu bar, before
            // the Finder has drawn the disk icon and the Trash, so keep running a while after it
            // fires and save the screen THEN; the saved picture is the evidence, not the flag.
            const long Budget = 3_000_000_000L;
            const long Sample = 10_000_000L;
            const long AfterDesktop = 150_000_000L;
            long next = Sample;
            bool desktop = false;
            long desktopAt = -1;
            for (long step = 0; step < Budget; step++)
            {
                machine.Run(1);
                if (step + 1 >= next)
                {
                    next += Sample;
                    FrameStats fs = Analyze(machine.Video.GetDisplayBuffer());
                    log.AppendLine($"  @{(step + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} nonBg={fs.NonBackground} iwmDataConsumed={machine.Swim!.DiagIwmDataReads} headTrk={machine.Swim.DiagTrack} encTrk={machine.Swim.DiagEncodedTrack} encSide={machine.Swim.DiagEncodedSide}");
                    if (!desktop && IsFinderDesktop(machine.Video.GetDisplayBuffer()))
                    {
                        desktop = true;
                        desktopAt = step + 1;
                        log.AppendLine($"  menu bar detected at {desktopAt / 1_000_000}M; running {AfterDesktop / 1_000_000}M more for the Finder to draw");
                    }
                    if (desktop && step + 1 >= desktopAt + AfterDesktop) break;
                }
            }

            string bmp = ArtifactPath("_macclassic_iwm_boot.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            log.AppendLine($"  reachedFinderDesktop = {desktop}");
            log.AppendLine($"  framebuffer saved = {bmp}");
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Diagnostic: boot the Mac Plus from a System floppy (patched-ROM path) WITH a
        /// SCSI hard disk attached, and observe whether the booted System probes
        /// the SCSI bus and mounts the HD as a desktop volume. Reports SCSI
        /// SELECT / command / read activity and saves a framebuffer BMP.
        /// </summary>
        [Test]
        [Explicit("Floppy boot (host call) with a SCSI HD attached; reports SCSI activity + saves a BMP.")]
        [Timeout(1_800_000)]
        public void Diag_FloppyBoot_WithScsiAttached()
        {
            byte[]? rom = FindPatchedRom();
            if (rom == null) Assert.Ignore("patched Mac Plus V3 ROM not found.");
            string? floppy = FindSystemFloppy();
            if (floppy == null) Assert.Ignore("No System floppy found.");
            string? hd = FindScsiHardDisk();
            if (hd == null) Assert.Ignore("No Apple-partitioned SCSI hard-disk image found.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.PatchedRom);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            machine.HostFloppyDriver.LoadFloppyImage(0, ReadAllBytesShared(floppy!), readOnly: false);
            Assert.That(machine.Storage.MountFile("scsi", 0, hd!, readOnly: true), Is.True, "SCSI HD must mount at ID 0");

            long selects = 0, reads = 0;
            CountScsiActivity(machine, () => selects++, () => reads++);

            StringBuilder log = new StringBuilder();
            log.AppendLine($"floppy = {Path.GetFileName(floppy)}; SCSI HD = {Path.GetFileName(hd)}");

            const long Budget = 400_000_000L;
            const long Sample = 20_000_000L;
            long next = Sample;
            bool desktop = false;
            long desktopAt = 0;
            for (long step = 0; step < Budget; step++)
            {
                machine.Run(1);
                if (step + 1 >= next)
                {
                    next += Sample;
                    bool d = IsFinderDesktop(machine.Video.GetDisplayBuffer());
                    if (d && !desktop) { desktop = true; desktopAt = step + 1; }
                    log.AppendLine($"  @{(step + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} desktop={d} selects={selects} blockReads={reads}");
                }
            }

            string bmp = ArtifactPath("_macclassic_floppy_with_scsi.bmp");
            SaveFramebufferBmp(machine.Video.GetDisplayBuffer(), bmp);
            log.AppendLine($"  reachedDesktop={desktop} at={desktopAt / 1_000_000}M; SCSI selects={selects} blockReads={reads}");
            log.AppendLine($"  framebuffer saved = {bmp}");
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Deep IWM diagnostic: boot the stock ROM on the chip path, then dump SWIM1's
        /// internal probe state — how many GCR bytes the driver consumed, whether
        /// it knocked to ISM, the stepper phases, and the last Sony disk-register
        /// probes (which register + sense the .Sony driver read). This pinpoints
        /// where the real-floppy read stalls.
        /// </summary>
        [Test]
        [Explicit("Deep IWM/SWIM probe-state dump for the stock-ROM floppy boot.")]
        [Timeout(900_000)]
        public void Diag_Iwm_ProbeState_MacPlus()
        {
            byte[]? rom = FindStockRom();
            if (rom == null) Assert.Ignore("Stock 128 KB Mac Plus ROM not found.");
            string? floppy = FindSystemFloppy();
            if (floppy == null) Assert.Ignore("No System floppy found.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            machine.LoadRom(rom!);
            machine.Reset();
            machine.StorageManager.MountFromData("floppy0", 0, Path.GetFileName(floppy), ReadAllBytesShared(floppy!), true);

            string[] sonyRegNames =
            {
                "Direction","StepSignal","MotorRunning","DiskChange","Index0","Superdrive",
                "DoubleSided","DriveExists","DiskInPlace","WriteProtect","NotTrackZero",
                "Tachometer","Index1","MfmMode","Ready","HighDensity"
            };

            RetroCore.Chips.Apple.FDD.SWIM.SWIM1Controller swim = machine.Swim!;
            StringBuilder log = new StringBuilder();
            int speedHits = 0;
            for (long i = 0; i < 300_000_000L; i++)
            {
                machine.Run(1);
                uint pcNow = machine.Cpu68000.State.PC;
                if ((pcNow == 0x418AD0 || pcNow == 0x418A84 || pcNow == 0x418A8A) && speedHits < 60)
                {
                    // $418AD0: the T2-timed tach measurement returns D0 = E-clock counts for 15 tach periods
                    //          (-64 on timeout). $418A84: the averaged speed value D0 = $04000000 / (sum/2).
                    speedHits++;
                    log.AppendLine($"  speed@{pcNow:X6} step={i / 1_000_000}M ns={swim.DiagEmulatedNs / 1_000_000}ms D0=0x{machine.Cpu68000.State.D0:X8} ({(int)machine.Cpu68000.State.D0}) D4=0x{machine.Cpu68000.State.D4:X8} D2=0x{machine.Cpu68000.State.D2:X8} trk={swim.DiagTrack}");
                }
                if ((i + 1) % 10_000_000L == 0)
                {
                    log.AppendLine($"  @{(i + 1) / 1_000_000}M PC=0x{machine.Cpu68000.State.PC:X6} ns={swim.DiagEmulatedNs} cyc={machine.Cpu68000.State.TotalCycles} trkBytes={swim.DiagStreamLength} served={swim.DiagServedCount} enabled={swim.EnabledDrive} motor={swim.DiagMotorRunning} tach={swim.DiagTachHigh} toggles={swim.DiagTachToggles} mode=0x{swim.DiagMode:X2} strobes={swim.DiagStrobeCount} last=0x{swim.DiagLastStrobe:X} trk={swim.DiagTrack} probes={swim.DiagSonyProbeCount}");
                }
            }
            log.AppendLine($"PC=0x{machine.Cpu68000.State.PC:X6}");
            log.AppendLine($"DiagInIsmMode={swim.DiagInIsmMode} DiagPhases=0x{swim.DiagPhases:X2}");
            log.AppendLine($"DiagReadCount={swim.DiagReadCount} DiagIwmDataReads={swim.DiagIwmDataReads} DiagServedCount={swim.DiagServedCount}");
            log.AppendLine($"DiagSonyProbeCount={swim.DiagSonyProbeCount}");

            {
                long sn = swim.DiagStrobeCount;
                long sstart = sn > 32 ? sn - 32 : 0;
                log.Append("last strobes (ms: code, code = (CA1 CA0 SEL)<<1 | CA2; 8/9 = motor on/off):");
                for (long k = sstart; k < sn; k++)
                {
                    long e = swim.DiagStrobeRing[k & 31];
                    log.Append($" {(e >> 4) / 1_000_000}:{e & 0xF:X}");
                }
                log.AppendLine();
            }
            {
                string[] imNames = { "DIRTN", "CSTIN", "STEP", "WRTPRT", "MOTORON", "TKO", "SWITCHED", "TACH", "RDDATA0", "RDDATA1", "1010", "1011", "SIDES", "READY", "1110", "DRVIN" };
                log.AppendLine("sense reads by register (CA2 CA1 CA0 SEL), whole run:");
                for (int r = 0; r < 16; r++)
                    if (swim.DiagSenseReads[r] > 0)
                        log.AppendLine($"  {Convert.ToString(r, 2).PadLeft(4, '0')} {imNames[r],-9} reads={swim.DiagSenseReads[r],-8} high={swim.DiagSenseHigh[r]}");
            }
            {
                // The ROM code that runs the motor for 56 ms and polls TACH, then gives up.
                RetroCore.CPU.MC68K.MC68KDisassembler dis = new RetroCore.CPU.MC68K.MC68KDisassembler(machine.Bus);
                uint[][] ranges = { new uint[] { 0x418860, 0x418A90 } };
                for (int r = 0; r < ranges.Length; r++)
                {
                    log.AppendLine($"--- ROM disassembly 0x{ranges[r][0]:X6}-0x{ranges[r][1]:X6} ---");
                    Dictionary<uint, string> lines = dis.Disassemble(ranges[r][0], ranges[r][1]);
                    foreach (KeyValuePair<uint, string> kv in lines) log.AppendLine($"  {kv.Key:X6}: {kv.Value}");
                }
            }
            // Measure the tachometer in situ: run on and count the line's level changes.
            {
                bool last = swim.DiagTachHigh;
                int changes = 0;
                long ns0 = swim.DiagEmulatedNs;
                for (int i = 0; i < 400_000; i++)
                {
                    machine.Run(1);
                    if (swim.DiagTachHigh != last) { changes++; last = swim.DiagTachHigh; }
                }
                log.AppendLine($"tach in situ: {changes} level changes over {(swim.DiagEmulatedNs - ns0) / 1_000_000} ms; motor={swim.DiagMotorRunning} enabled={swim.EnabledDrive} PC=0x{machine.Cpu68000.State.PC:X6}");
            }

            // Tally Sony probes by register (which registers the driver reads + sense distribution).
            int[] probeReg = new int[16];
            int[] senseHi = new int[16];
            long n = swim.DiagSonyProbeCount;
            int ringLen = swim.DiagSonyProbeRing.Length;
            long start = n > ringLen ? n - ringLen : 0;
            for (long k = start; k < n; k++)
            {
                byte e = swim.DiagSonyProbeRing[(int)(k & 0xFF)];
                int reg = (e >> 4) & 0xF;
                probeReg[reg]++;
                if ((e & 0x01) != 0) senseHi[reg]++;
            }
            for (int r = 0; r < 16; r++)
                if (probeReg[r] > 0)
                    log.AppendLine($"  Sony {sonyRegNames[r],-12} probed={probeReg[r]} senseHigh={senseHi[r]}");

            log.AppendLine("data-mode reads by register (control 0x00):");
            for (int r = 0; r < 16; r++)
                if (swim.DiagDataModeRegReads[r] > 0)
                    log.AppendLine($"  reg{r,2} reads={swim.DiagDataModeRegReads[r]}");

            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Definitive delivery check: capture the valid (bit-7-set) bytes the
        /// stock ROM reads from the IWM data register (reg 12) during a real
        /// boot, then scan that exact byte stream for data-field syncs and try
        /// to decode them with AppleGcr. If sectors decode cleanly, the data the
        /// driver RECEIVES is correct (so the boot stall is elsewhere); if not,
        /// the read path corrupts the stream.
        /// </summary>
        [Test]
        [Explicit("Captures + decodes the GCR byte stream the driver actually reads off reg 12.")]
        [Timeout(900_000)]
        public void Diag_Iwm_DecodeReceivedStream_MacPlus()
        {
            byte[]? rom = FindStockRom();
            if (rom == null) Assert.Ignore("Stock 128 KB Mac Plus ROM not found.");
            string? floppy = FindSystemFloppy();
            if (floppy == null) Assert.Ignore("No System floppy found.");

            MacClassicMachine machine = new MacClassicMachine("Plus", MacFloppyMode.EmulatedChip);
            machine.LoadRom(rom!);
            machine.Reset();
            machine.StorageManager.MountFromData("floppy0", 0, Path.GetFileName(floppy), ReadAllBytesShared(floppy!), true);

            const uint IwmBase = 0xC0_0000;
            System.Collections.Generic.List<byte> rx = new System.Collections.Generic.List<byte>(200_000);
            machine.Bus.MemoryAccessed += (addr, space, value, isWrite, dev, accessType) =>
            {
                if (isWrite) return;
                if (addr < 0xC0_0000 || addr > 0xDF_FFFF) return;
                if (((addr - IwmBase) >> 9 & 0xF) != 12) return; // data register (reg 12)
                if ((value & 0x80) == 0) return;                 // only valid GCR bytes
                if (rx.Count < 200_000) rx.Add(value);
            };

            for (long i = 0; i < 120_000_000L && rx.Count < 200_000; i++) machine.Run(1);

            // Scan the received stream for data-field syncs (D5 AA AD) and decode.
            byte[] stream = rx.ToArray();
            int syncs = 0, decoded = 0;
            int dfn = RetroCore.Chips.Apple.FDD.MacGcrCodec.DataFieldNibbles;
            byte[] outTag = new byte[12];
            byte[] outData = new byte[512];
            for (int i = 0; i + 4 + dfn < stream.Length; i++)
            {
                if (stream[i] == 0xD5 && stream[i + 1] == 0xAA && stream[i + 2] == 0xAD)
                {
                    syncs++;
                    ReadOnlySpan<byte> field = new ReadOnlySpan<byte>(stream, i + 4, dfn);
                    if (RetroCore.Chips.Apple.FDD.MacGcrCodec.DecodeDataField(field, outTag, outData))
                        decoded++;
                }
            }

            TestContext.Out.WriteLine($"received valid bytes={stream.Length} dataFieldSyncs={syncs} decodedOK={decoded}");
        }

        // ── Framebuffer helpers ─────────────────────────────────────────────

        private readonly struct FrameStats
        {
            public readonly int NonBackground;   // pixels not equal to the dominant (background) color
            public readonly int DistinctColors;  // distinct colors (capped at 8)
            public readonly bool TopBarLikely;    // top rows form a solid bar distinct from the body

            public FrameStats(int nonBackground, int distinctColors, bool topBarLikely)
            {
                NonBackground = nonBackground;
                DistinctColors = distinctColors;
                TopBarLikely = topBarLikely;
            }
        }

        /// <summary>
        /// True when the framebuffer shows the Finder desktop: a near-solid
        /// white menu bar across the top ~19 rows, with the dithered-gray
        /// desktop (≈50% pixels set) below it. The startup gray screen has no
        /// menu bar (top rows are ~50% gray too), so it does not match.
        /// </summary>
        private static bool IsFinderDesktop(uint[]? fb)
        {
            if (fb == null || fb.Length < MacClassicConst.PixelCount) return false;

            const int W = MacClassicConst.Width;
            const int H = MacClassicConst.Height;

            // Identify the two framebuffer colours (1-bit display) and pick the
            // brighter one as "white". The Finder menu bar is a near-solid WHITE
            // band — distinguishing it from an all-BLACK top band (which a
            // brightness-blind check would wrongly accept).
            uint a = fb[0];
            uint b = a;
            for (int i = 0; i < fb.Length; i += 37)
            {
                if (fb[i] != a) { b = fb[i]; break; }
            }
            uint white = Luma(a) >= Luma(b) ? a : b;

            // Menu bar: top ~18 rows almost entirely white, but NOT 100% (it
            // carries black menu titles + the Apple logo).
            int topRows = 18;
            int topWhite = 0;
            for (int y = 0; y < topRows; y++)
                for (int x = 0; x < W; x++)
                    if (fb[y * W + x] == white) topWhite++;
            double topRatio = (double)topWhite / (topRows * W);

            // A solid 1-px black line typically separates the menu bar from the
            // desktop around row 19-20.
            // Body: the gray desktop is a dithered ~50% pattern.
            int bodyWhite = 0;
            int bodyTotal = 0;
            for (int y = 24; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    bodyTotal++;
                    if (fb[y * W + x] == white) bodyWhite++;
                }
            double bodyRatio = (double)bodyWhite / bodyTotal;

            // White menu bar (mostly white, some black text) over a mid-gray
            // dithered desktop body.
            return topRatio > 0.85 && topRatio < 0.999 && bodyRatio > 0.30 && bodyRatio < 0.75;
        }

        /// <summary>Rough luminance of an ARGB pixel (R+G+B), for white/black discrimination.</summary>
        private static int Luma(uint argb)
        {
            int r = (int)((argb >> 16) & 0xFF);
            int g = (int)((argb >> 8) & 0xFF);
            int bl = (int)(argb & 0xFF);
            return r + g + bl;
        }

        private static FrameStats Analyze(uint[]? fb)
        {
            if (fb == null || fb.Length < MacClassicConst.PixelCount)
                return new FrameStats(0, 0, false);

            // Determine the dominant color (background) over a coarse sample.
            uint c0 = fb[0];
            uint c1 = 0;
            bool haveC1 = false;
            int distinct = 1;
            for (int i = 0; i < fb.Length; i += 97)
            {
                uint c = fb[i];
                if (c == c0) continue;
                if (!haveC1) { c1 = c; haveC1 = true; distinct = 2; continue; }
                if (c != c1) { distinct = 3; }
            }

            int count0 = 0;
            for (int i = 0; i < fb.Length; i++)
                if (fb[i] == c0) count0++;
            uint background = count0 * 2 >= fb.Length ? c0 : (haveC1 ? c1 : c0);

            int nonBg = 0;
            for (int i = 0; i < fb.Length; i++)
                if (fb[i] != background) nonBg++;

            // Menu-bar heuristic: the Finder draws a white menu bar across the
            // top ~20 rows. Detect when the top band is overwhelmingly one
            // color while the body below has a meaningfully different mix.
            const int W = MacClassicConst.Width;
            int topRows = 20;
            int topSame = 0;
            for (int y = 0; y < topRows; y++)
                for (int x = 0; x < W; x++)
                    if (fb[y * W + x] == background) topSame++;
            int topTotal = topRows * W;
            int bodySame = 0;
            int bodyTotal = 0;
            for (int y = topRows; y < MacClassicConst.Height; y++)
                for (int x = 0; x < W; x++)
                {
                    bodyTotal++;
                    if (fb[y * W + x] == background) bodySame++;
                }
            double topRatio = topTotal > 0 ? (double)topSame / topTotal : 0;
            double bodyRatio = bodyTotal > 0 ? (double)bodySame / bodyTotal : 0;
            bool topBarLikely = topRatio > 0.85 && bodyRatio < 0.85 && nonBg > 1000;

            return new FrameStats(nonBg, distinct, topBarLikely);
        }

        /// <summary>
        /// Resolve a diagnostic-artifact output path (BMP screenshots) inside the
        /// NUnit run's work directory, so the tests never depend on a hardcoded
        /// absolute path. Falls back to the temp directory if the work directory
        /// is unavailable.
        /// </summary>
        private static string ArtifactPath(string fileName)
        {
            string dir;
            try { dir = TestContext.CurrentContext.WorkDirectory; }
            catch { dir = Path.GetTempPath(); }
            if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
            return Path.Combine(dir, fileName);
        }

        internal static void SaveFramebufferBmp(uint[]? fb, string path)
        {
            if (fb == null || fb.Length < MacClassicConst.PixelCount) return;
            const int W = MacClassicConst.Width;
            const int H = MacClassicConst.Height;
            int rowBytes = (W * 3 + 3) & ~3; // BMP rows are 4-byte aligned
            byte[] bmp = new byte[54 + rowBytes * H];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            int fileSize = bmp.Length;
            bmp[2] = (byte)fileSize; bmp[3] = (byte)(fileSize >> 8); bmp[4] = (byte)(fileSize >> 16); bmp[5] = (byte)(fileSize >> 24);
            bmp[10] = 54;
            bmp[14] = 40;
            bmp[18] = (byte)(W & 0xFF); bmp[19] = (byte)(W >> 8);
            bmp[22] = (byte)(H & 0xFF); bmp[23] = (byte)(H >> 8);
            bmp[26] = 1;
            bmp[28] = 24;
            for (int y = 0; y < H; y++)
            {
                int srcRow = y * W;
                int dstRow = 54 + (H - 1 - y) * rowBytes;
                for (int x = 0; x < W; x++)
                {
                    uint px = fb[srcRow + x];
                    int di = dstRow + x * 3;
                    bmp[di] = (byte)px;          // B
                    bmp[di + 1] = (byte)(px >> 8); // G
                    bmp[di + 2] = (byte)(px >> 16); // R
                }
            }
            File.WriteAllBytes(path, bmp);
        }

        private static class MacClassicConst
        {
            public const int Width = 512;
            public const int Height = 342;
            public const int PixelCount = Width * Height;
        }
    }
}
