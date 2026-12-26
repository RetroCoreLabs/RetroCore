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
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.ATA;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Boots real NitrOS-9 disk images on the CoCo 3 and checks that each one reaches a
    /// working shell: the NitrOS-9 banner from the startup script, then a "dir" command
    /// that lists the boot disk.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The images are not part of the repository. The test looks in two places: the folder
    /// named by the <c>RETROCORE_NITROS9_IMAGES</c> environment variable (the NitrOS-9
    /// snapshot images) and the Coco machine's own HardDisks media folder (where the
    /// NitrOS-9 "Ease of Use" Glenside IDE image lives). With neither present the test is
    /// skipped with the reason.
    /// </para>
    /// <para>
    /// How an image boots is read from the image itself, not guessed from its name. Track 34
    /// of the disk holds the kernel that the Disk BASIC or HDB-DOS "DOS" command loads, and
    /// the "Boot" module in that track ends with the base address of the hardware it reads
    /// the rest of the system from ($FF40 = the WD1773 floppy controller, $FF50 = the
    /// Glenside IDE). The one exception is the CPU: an HD6309 build is recognised by the
    /// "6309" in its file name, because the kernel track looks the same either way.
    /// </para>
    /// <para>
    /// An image built for hardware that this machine does not have (CoCo SDC, DriveWire, an
    /// HD6309 CPU) is skipped with that reason, because a real CoCo 3 with an MC6809, a
    /// floppy controller and a Glenside IDE cartridge cannot boot it either.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("Coco3")]
    [Category("NitrOS9Boot")]
    public class Coco3NitrOs9BootTests
    {
        /// <summary>Environment variable naming the folder that holds the NitrOS-9 snapshot images.</summary>
        public const string ImageFolderVariable = "RETROCORE_NITROS9_IMAGES";

        // Instruction budgets for each step. The machine runs unthrottled, so these are
        // limits on emulated work, not on wall-clock time.
        private const int RomStartBudget = 10_000_000;
        private const int KernelBootBudget = 300_000_000;
        private const int ShellBudget = 150_000_000;
        private const int PollStep = 1_000_000;

        /// <summary>
        /// One test case per image file found. When no image folder is reachable a single
        /// placeholder case is returned so the run reports the skip and its reason.
        /// </summary>
        /// <returns>The test cases, one per candidate image.</returns>
        public static IEnumerable<TestCaseData> Images()
        {
            List<string> files = new List<string>();

            string? folder = Environment.GetEnvironmentVariable(ImageFolderVariable);
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                string[] all = Directory.GetFiles(folder);
                Array.Sort(all, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < all.Length; i++)
                {
                    string name = Path.GetFileName(all[i]);
                    // CoCo 3 images only; the CoCo3FPGA builds target different hardware.
                    if (name.IndexOf("coco3", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (name.IndexOf("coco3fpga", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (!HasExtension(name, ".dsk") && !HasExtension(name, ".vhd") && !HasExtension(name, ".img")) continue;
                    files.Add(all[i]);
                }
            }

            string hardDisks = RetroCorePaths.GetMediaPath("Coco", MachineMediaType.HardDisks);
            if (Directory.Exists(hardDisks))
            {
                string[] all = Directory.GetFiles(hardDisks);
                Array.Sort(all, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < all.Length; i++)
                {
                    string name = Path.GetFileName(all[i]);
                    if (HasExtension(name, ".vhd") || HasExtension(name, ".img"))
                        files.Add(all[i]);
                }
            }

            if (files.Count == 0)
            {
                yield return new TestCaseData(string.Empty).SetArgDisplayNames("no images");
                yield break;
            }

            for (int i = 0; i < files.Count; i++)
                yield return new TestCaseData(files[i]).SetArgDisplayNames(Path.GetFileName(files[i]));
        }

        /// <summary>
        /// Boots one image read-only and checks that NitrOS-9 comes up and its shell can list
        /// the boot disk.
        /// </summary>
        /// <param name="imagePath">Full path of the image, or empty when no image folder was found.</param>
        [TestCaseSource(nameof(Images))]
        public void Image_BootsNitrOs9ToAWorkingShell(string imagePath)
        {
            if (imagePath.Length == 0)
                Assert.Ignore($"No NitrOS-9 images: set {ImageFolderVariable} to the image folder, or put an IDE image in the Coco HardDisks media folder.");

            string name = Path.GetFileName(imagePath);
            byte[] image = ReadShared(imagePath);

            // An IDE image (.vhd / .img) carries one 256-byte OS-9 sector in the first half
            // of every 512-byte IDE sector; a floppy .dsk carries them back to back.
            bool ideLayout = HasExtension(name, ".vhd") || HasExtension(name, ".img");
            Os9BootDisk disk = Os9BootDisk.Read(image, ideLayout ? 512 : 256);
            TestContext.Out.WriteLine($"{name}: {disk.Describe()}");

            if (!disk.HasKernelTrack)
                Assert.Ignore($"{name} is not a boot disk: track 34 holds no kernel (DD.BT={disk.BootFileLsn}). A real CoCo 3 cannot boot it either.");
            if (name.IndexOf("6309", StringComparison.OrdinalIgnoreCase) >= 0)
                Assert.Ignore($"{name} is built for the HD6309 CPU. This machine runs an MC6809, like a stock CoCo 3, and has no HD6309 core (Coco TODO.md, Phase 7).");
            // The 6809 NitrOS-9 Level 3 floppies carry an HD6309 module in OS9Boot: "NitrOS9", the Level 3 set-up
            // module (level3/modules/nitro.asm, language Obj6309, uses TFM, SUBR, ADDR, PSHSW, SUBW, CMPW). The MC6809
            // kernel on those disks never calls it, because the call in level1/modules/kernel/fsrqmem.asm (F$Boot,
            // "cmpd #$4E69") is assembled for the HD6309 only. Without it L3.SCF ($0660) stays 0, and the Level 3
            // Clock (level2/modules/clock.asm, the "ifgt Level-2" parts) maps blocks into $2000-$5FFF around every tick
            // on a memory map that was never set up, so the system crashes after the banner. XRoar 1.9 stops the same way
            // on all four of these disks (see BUGS.md). A real CoCo 3 with an MC6809 cannot boot them.
            if (disk.Hd6309ModuleName.Length > 0)
                Assert.Ignore($"{name} holds HD6309 object code in OS9Boot (module {disk.Hd6309ModuleName}, language Obj6309), which an MC6809 cannot run; on the NitrOS-9 Level 3 floppies this is the Level 3 set-up module, and without it the system crashes after the banner (BUGS.md). This machine runs an MC6809 and has no HD6309 core (Coco TODO.md, Phase 7).");
            if (disk.BootModuleAddress == 0x0000)
                Assert.Ignore($"{name} boots over DriveWire (its boot module carries no hardware address, as boot_dw does), so OS9Boot comes from a DriveWire server, not from this floppy. Coco3BeckerBootTests boots the Becker builds from a DriveWire server.");
            if (disk.OS9BootHas("llcocosdc"))
                Assert.Ignore($"{name} boots from a CoCo SDC card (boot module at ${disk.BootModuleAddress:X4}, OS9Boot holds llcocosdc). The CoCo SDC is not modelled on this machine.");

            bool bootsFromIde;
            if (disk.BootModuleAddress == 0xFF50)
                bootsFromIde = true;
            else if (disk.BootModuleAddress == 0xFF40)
                bootsFromIde = false;
            else
            {
                Assert.Fail($"{name}: the boot module talks to hardware at ${disk.BootModuleAddress:X4}, which this test does not know. Read the image before deciding what it needs.");
                return;
            }

            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (the CoCo 3 system ROM) is not in the Coco ROMs folder.");

            string romsDir = RetroCorePaths.GetMachineRomsRoot("Coco");
            string dosRom = Path.Combine(romsDir, bootsFromIde ? "hdblba.rom" : "disk11.rom");
            if (!File.Exists(dosRom))
                Assert.Ignore($"{Path.GetFileName(dosRom)} is not in {romsDir}; {name} needs it to boot.");

            // Run as fast as the host allows: the budgets below count instructions.
            machine.Cpu6809.TurboMode = true;
            machine.ConfigureFromArgs(new[] { "--rom:disk=" + dosRom });

            IdeCommandLog ideLog = new IdeCommandLog();
            if (bootsFromIde)
            {
                Assert.That(machine.MountIdeDisk(0, name, image, writeProtected: true), Is.True, "the IDE image should mount");
                machine.Ide.Bus.OnBusActivity += ideLog.OnActivity;
            }
            else
            {
                Assert.That(machine.MountDisk(0, name, image, writeProtected: true), Is.True, "the floppy image should mount");
            }

            // 1. Disk BASIC / HDB-DOS reaches its OK prompt.
            bool atOk = RunUntil(machine, RomStartBudget, "OK");
            Report(machine, "after the ROM start", ideLog);
            Assert.That(atOk, Is.True, $"{name}: the {Path.GetFileName(dosRom)} ROM never showed OK.\n{ReadScreen(machine)}");

            // 2. DOS loads the kernel track; the kernel loads OS9Boot, starts the shell, and the
            //    shell runs the startup file from the boot disk, which prints the NitrOS-9
            //    banner and then asks for the time (setime). Reaching that prompt proves the
            //    whole boot chain read the disk correctly. ("NITROS9 BOOT" alone is only the
            //    kernel's first message, before OS9Boot is read.)
            TypeSlowly(machine, "DOS\r");
            bool timePrompt = RunUntil(machine, KernelBootBudget, "TIME ?");
            Report(machine, "after DOS", ideLog);
            Assert.That(timePrompt, Is.True, $"{name}: NitrOS-9 did not reach the startup file's time prompt after DOS.\n{ReadScreen(machine)}");
            Assert.That(ReadScreen(machine).IndexOf("NITROS", StringComparison.OrdinalIgnoreCase), Is.GreaterThanOrEqualTo(0),
                $"{name}: the startup banner is missing.\n{ReadScreen(machine)}");

            // 3. Answer the time prompt with an empty line, then ask the shell to list the
            //    boot disk. "Directory of" proves the shell runs commands and reads the disk.
            TypeSlowly(machine, "\r");
            machine.Run(maxInstructions: 30_000_000);
            Report(machine, "after answering the time prompt", ideLog);
            TypeSlowly(machine, "DIR\r");
            bool listed = RunUntil(machine, ShellBudget, "DIRECTORY OF");
            Report(machine, "after dir", ideLog);
            Assert.That(listed, Is.True, $"{name}: NitrOS-9 booted but the shell did not list the disk.\n{ReadScreen(machine)}");
        }

        /// <summary>
        /// The skip for HD6309 code in OS9Boot is decided by the module's language nibble alone: a module with
        /// M$Type $C7 (Systm + Obj6309, as the Level 3 "NitrOS9" module has) is found, and one with $C1 (Systm + Objct) is not.
        /// </summary>
        /// <param name="typeByte">
        /// The M$Type byte of the one module in the OS9Boot file.
        /// </param>
        /// <param name="expected">
        /// The module name expected in Hd6309ModuleName (empty for none).
        /// </param>
        [TestCase((byte)0xC7, "NitrOS9")]
        [TestCase((byte)0xC1, "")]
        public void Os9BootDisk_FindsHd6309ModuleInOs9Boot(byte typeByte, string expected)
        {
            // LSN 0: DD.BT (bytes 21-23) = 1, DD.BSZ (bytes 24-25) = module size. LSN 1: one module.
            byte[] image = new byte[3 * 256];
            byte[] name = Encoding.ASCII.GetBytes("NitrOS9");
            int size = 9 + name.Length + 3;
            image[23] = 1;
            image[25] = (byte)size;

            int m = 256;
            image[m + 0] = 0x87;
            image[m + 1] = 0xCD;
            image[m + 2] = 0;
            image[m + 3] = (byte)size;
            image[m + 4] = 0;
            image[m + 5] = 9;        // name right after the header
            image[m + 6] = typeByte;
            image[m + 7] = 0x81;
            int parity = 0;
            for (int k = 0; k < 8; k++)
                parity ^= image[m + k];
            image[m + 8] = (byte)(parity ^ 0xFF);   // the nine header bytes XOR to $FF
            for (int k = 0; k < name.Length; k++)
                image[m + 9 + k] = name[k];
            image[m + 9 + name.Length - 1] |= 0x80;

            Os9BootDisk disk = Os9BootDisk.Read(image, 256);
            Assert.That(disk.OS9BootHas("NitrOS9"), Is.True, "the module should be listed");
            Assert.That(disk.Hd6309ModuleName, Is.EqualTo(expected));
        }

        // ── Running and watching the screen ─────────────────────────────────

        /// <summary>
        /// Runs the machine in steps until the screen contains <paramref name="text"/>
        /// (compared without case) or the instruction budget is used up.
        /// </summary>
        internal static bool RunUntil(Coco3Machine machine, int budget, string text)
        {
            int used = 0;
            while (used < budget)
            {
                machine.Run(maxInstructions: PollStep);
                used += PollStep;
                if (ReadScreen(machine).IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Types <paramref name="text"/> (capital letters and carriage return only) the way a
        /// person does: each key goes down, stays down for about 200 ms of machine time,
        /// comes up, and the next key follows about 300 ms later.
        /// </summary>
        /// <remarks>
        /// The keyboard queue (<c>QueueText</c>) is not used here. Typed through it under
        /// NitrOS-9, keys were lost while this test was written: "dir" arrived as "dr", and
        /// the answer to the time prompt was dropped when it was queued right after the
        /// prompt appeared. Why is not known; it is a separate, open keyboard-queue problem
        /// and not what this test checks.
        /// </remarks>
        internal static void TypeSlowly(Coco3Machine machine, string text)
        {
            IInputMachine input = machine;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                HostKey key;
                if (c == '\r') key = HostKey.Return;
                else if (c >= 'A' && c <= 'Z') key = (HostKey)((int)HostKey.A + (c - 'A'));
                else throw new ArgumentException($"TypeSlowly only types A-Z and carriage return, not '{c}'.", nameof(text));

                input.KeyDown(key);
                RunCycles(machine, KeyHoldCycles);
                input.KeyUp(key);
                RunCycles(machine, KeyGapCycles);
            }
        }

        // About 200 ms and 300 ms at the 894,886 Hz clock the CoCo 3 model counts its 60 Hz
        // frames from (CocoModelConfig).
        private const long KeyHoldCycles = 179_000;
        private const long KeyGapCycles = 268_000;

        // Runs until the CPU has used at least `cycles` clock cycles. The keyboard is read
        // on the 60 Hz tick, which is counted in cycles, so key timing must be too. Measured
        // while writing this test: idle NitrOS-9 waiting at $FD5F advanced about one cycle
        // per step, so instruction counts do not measure time there.
        private static void RunCycles(Coco3Machine machine, long cycles)
        {
            long end = machine.Cpu6809.TotalCycles + cycles;
            while (machine.Cpu6809.TotalCycles < end)
                machine.Run(maxInstructions: 5_000);
        }

        private static void Report(Coco3Machine machine, string label, IdeCommandLog ideLog)
        {
            TestContext.Out.WriteLine($"--- {label}: PC=${machine.Cpu6809.Registers.PC:X4} instructions={machine.Cpu6809.TotalInstructionsExecuted} cycles={machine.Cpu6809.TotalCycles} ---");
            if (ideLog.CommandCount > 0)
                TestContext.Out.WriteLine(ideLog.Describe());
            TestContext.Out.WriteLine(ReadScreen(machine));
        }

        /// <summary>
        /// Decodes the screen the GIME is showing right now: the 32 x 16 legacy text page
        /// in CoCo-compatible mode, or the native text screen (32/40/64/80 columns, with
        /// or without attribute bytes) that NitrOS-9 windows use.
        /// </summary>
        internal static string ReadScreen(Coco3Machine machine)
        {
            StringBuilder sb = new StringBuilder(2048);

            if (machine.Gime.LegacyVideo)
            {
                // Legacy VDG text: codes 0-31 are @ and A-Z, 32-63 are the ASCII symbols;
                // bit 6 selects inverse video, which does not change the character.
                for (int row = 0; row < 16; row++)
                {
                    for (int col = 0; col < 32; col++)
                    {
                        int c = machine.Gime.ReadCpu((ushort)(0x0400 + row * 32 + col)) & 0x3F;
                        sb.Append(c < 32 ? (char)(64 + c) : (char)c);
                    }
                    sb.Append('\n');
                }
                return sb.ToString();
            }

            byte mode = machine.Gime.VideoModeRegister;
            byte res = machine.Gime.VideoResolutionRegister;
            if ((mode & 0x80) != 0)
                return $"(GIME graphics mode, $FF98=${mode:X2} $FF99=${res:X2})";

            int columns;
            switch ((res >> 2) & 0x07)
            {
                case 0: columns = 32; break;
                case 1: columns = 40; break;
                case 4: columns = 64; break;
                case 5: columns = 80; break;
                default: columns = 40; break;
            }
            bool attributes = (res & 0x01) != 0;
            int stride = attributes ? 2 : 1;

            // Lines per character row ($FF98 b2:0) and lines per field ($FF99 b6:5).
            int[] linesPerRow = { 1, 1, 2, 8, 9, 10, 11, 225 };
            int[] linesPerField = { 192, 200, 225, 225 };
            int rows = linesPerField[(res >> 5) & 0x03] / linesPerRow[mode & 0x07];
            if (rows > 28) rows = 28;
            if (rows < 1) rows = 1;

            int baseAddr = machine.Gime.VideoBaseAddress;
            for (int row = 0; row < rows; row++)
            {
                for (int col = 0; col < columns; col++)
                {
                    int c = machine.Gime.ReadPhysical((uint)(baseAddr + (row * columns + col) * stride)) & 0x7F;
                    sb.Append(c >= 0x20 && c < 0x7F ? (char)c : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static bool HasExtension(string name, string extension)
            => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

        // FileShare.ReadWrite so the test also runs while an emulator has the image open.
        internal static byte[] ReadShared(string path)
        {
            using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] bytes = new byte[fs.Length];
            int read = 0;
            while (read < bytes.Length)
            {
                int n = fs.Read(bytes, read, bytes.Length - read);
                if (n <= 0) break;
                read += n;
            }
            return bytes;
        }

        /// <summary>
        /// Records the ATA commands the guest issues through the Glenside window, with the
        /// task-file values that were in place when each command was written.
        /// </summary>
        private sealed class IdeCommandLog
        {
            private const int Kept = 12;

            private readonly byte[] _taskFile = new byte[8];
            private readonly string[] _recent = new string[Kept];
            private readonly int[] _perCommand = new int[256];
            private int _next;
            private long _dataReads;
            private long _errorStatusReads;

            public int CommandCount { get; private set; }

            public void OnActivity(AtaRegister register, ushort value, bool isWrite)
            {
                int index = (int)register;
                if (!isWrite)
                {
                    if (register == AtaRegister.Data) _dataReads++;
                    else if (register == AtaRegister.Status && (value & 0x01) != 0) _errorStatusReads++;
                    return;
                }
                if (index >= 1 && index <= 6)
                {
                    _taskFile[index] = (byte)value;
                    return;
                }
                if (register != AtaRegister.Command) return;

                CommandCount++;
                _perCommand[value & 0xFF]++;
                byte head = _taskFile[6];
                string address = (head & 0x40) != 0
                    ? $"LBA {((head & 0x0F) << 24) | (_taskFile[5] << 16) | (_taskFile[4] << 8) | _taskFile[3]}"
                    : $"CHS {(_taskFile[5] << 8) | _taskFile[4]}/{head & 0x0F}/{_taskFile[3]}";
                _recent[_next] = $"cmd ${value:X2} dev/head ${head:X2} count {_taskFile[2]} {address}";
                _next = (_next + 1) % Kept;
            }

            public string Describe()
            {
                StringBuilder sb = new StringBuilder();
                sb.Append($"IDE: {CommandCount} commands, {_dataReads} data-word reads, {_errorStatusReads} status reads with ERR set. By command:");
                for (int c = 0; c < 256; c++)
                    if (_perCommand[c] > 0) sb.Append($" ${c:X2}x{_perCommand[c]}");
                sb.Append("\nIDE: last commands, oldest first:");
                for (int i = 0; i < Kept; i++)
                {
                    string? line = _recent[(_next + i) % Kept];
                    if (line != null) sb.Append("\n  ").Append(line);
                }
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// Reads what an OS-9 disk image needs in order to boot: the identification sector
    /// (LSN 0), the kernel track the "DOS" command loads (track 34), the hardware address
    /// in the kernel track's "Boot" module, and the module names in the OS9Boot file.
    /// </summary>
    /// <remarks>
    /// The layout follows the RBF disk format (NitrOS-9 <c>defs/rbf.d</c>) and the L2
    /// kernel track (<c>boot_1773.asm</c> / <c>boot_ide.asm</c>): REL, Boot and Krn
    /// back to back, with the Boot module ending in <c>fdb Address</c>, <c>fcb drive</c>
    /// and the 3-byte module CRC.
    /// </remarks>
    internal sealed class Os9BootDisk
    {
        private const int SectorBytes = 256;
        private const int KernelTrack = 34;

        // M$Lang value for HD6309 object code (NitrOS-9 defs/os9.d: Obj6309 EQU 7).
        private const int Obj6309 = 7;

        private readonly List<string> _os9Boot = new List<string>();
        private readonly List<string> _kernelModules = new List<string>();

        /// <summary>DD.TOT — total OS-9 sectors on the volume.</summary>
        public int TotalSectors { get; private set; }

        /// <summary>DD.BT — first sector of the OS9Boot file (0 = no boot file).</summary>
        public int BootFileLsn { get; private set; }

        /// <summary>DD.BSZ — size of the OS9Boot file in bytes.</summary>
        public int BootFileSize { get; private set; }

        /// <summary>DD.NAM — the volume name.</summary>
        public string VolumeName { get; private set; } = string.Empty;

        /// <summary>True when track 34 starts with "OS", the mark the DOS command checks for.</summary>
        public bool HasKernelTrack { get; private set; }

        /// <summary>The hardware address stored at the end of the kernel track's Boot module, or -1 when there is none.</summary>
        public int BootModuleAddress { get; private set; } = -1;

        /// <summary>
        /// The name of the first OS9Boot module whose language is HD6309 object code (Obj6309, 7, in the low nibble of
        /// M$Type, NitrOS-9 defs/os9.d), or empty when there is none.
        /// </summary>
        public string Hd6309ModuleName { get; private set; } = string.Empty;

        /// <summary>
        /// Reads an image.
        /// </summary>
        /// <param name="image">The whole image.</param>
        /// <param name="bytesPerSector">Bytes one OS-9 sector takes in the file: 256 for a floppy image, 512 for an IDE image.</param>
        /// <returns>What was found.</returns>
        public static Os9BootDisk Read(byte[] image, int bytesPerSector)
        {
            Os9BootDisk disk = new Os9BootDisk();
            if (image.Length < SectorBytes) return disk;

            disk.TotalSectors = (image[0] << 16) | (image[1] << 8) | image[2];
            int sectorsPerTrack = (image[17] << 8) | image[18];
            int format = image[16];
            disk.BootFileLsn = (image[21] << 16) | (image[22] << 8) | image[23];
            disk.BootFileSize = (image[24] << 8) | image[25];
            disk.VolumeName = ReadName(image, 31);

            if (disk.BootFileLsn != 0 && disk.BootFileSize != 0)
            {
                byte[] bootFile = Gather(image, bytesPerSector, disk.BootFileLsn, (disk.BootFileSize + SectorBytes - 1) / SectorBytes);
                List<byte> types = new List<byte>();
                ListModules(bootFile, disk.BootFileSize, disk._os9Boot, null, types);
                for (int i = 0; i < types.Count; i++)
                {
                    if ((types[i] & 0x0F) == Obj6309)
                    {
                        disk.Hd6309ModuleName = disk._os9Boot[i];
                        break;
                    }
                }
            }

            // Track 34, side 0. DD.FMT bit 0 set means double-sided: tracks hold both sides.
            if (sectorsPerTrack == 0) sectorsPerTrack = 18;
            int sides = (format & 0x01) != 0 ? 2 : 1;
            int trackLsn = KernelTrack * sectorsPerTrack * sides;
            byte[] track = Gather(image, bytesPerSector, trackLsn, 18);
            disk.HasKernelTrack = track[0] == (byte)'O' && track[1] == (byte)'S';
            if (disk.HasKernelTrack)
                disk.BootModuleAddress = ListModules(track, track.Length, disk._kernelModules, "Boot", null);

            return disk;
        }

        /// <summary>Whether a module with this name is in the OS9Boot file.</summary>
        /// <param name="moduleName">Module name, compared without case.</param>
        /// <returns><c>true</c> when the module is present.</returns>
        public bool OS9BootHas(string moduleName)
        {
            for (int i = 0; i < _os9Boot.Count; i++)
                if (string.Equals(_os9Boot[i], moduleName, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        /// <summary>A one-paragraph summary for the test log.</summary>
        /// <returns>The summary.</returns>
        public string Describe()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append($"volume '{VolumeName}', DD.TOT={TotalSectors}, DD.BT={BootFileLsn}, DD.BSZ={BootFileSize}");
            sb.Append(HasKernelTrack ? $", kernel track:" : ", no kernel track");
            for (int i = 0; i < _kernelModules.Count; i++) sb.Append(' ').Append(_kernelModules[i]);
            if (BootModuleAddress >= 0) sb.Append($", Boot module address ${BootModuleAddress:X4}");
            sb.Append(", OS9Boot:");
            for (int i = 0; i < _os9Boot.Count; i++) sb.Append(' ').Append(_os9Boot[i]);
            return sb.ToString();
        }

        // Copies `count` OS-9 sectors starting at `lsn` into one buffer.
        private static byte[] Gather(byte[] image, int bytesPerSector, int lsn, int count)
        {
            byte[] data = new byte[count * SectorBytes];
            for (int s = 0; s < count; s++)
            {
                long from = (long)(lsn + s) * bytesPerSector;
                if (from + SectorBytes > image.Length) break;
                Array.Copy(image, from, data, s * SectorBytes, SectorBytes);
            }
            return data;
        }

        // Walks OS-9 modules ($87CD sync, 9-byte header whose bytes XOR to $FF) and adds
        // their names to `names`, and their M$Type bytes (type and language) to `types`
        // when it is given. Returns the address word of the module called `wanted`
        // (the 2 bytes before its drive byte and CRC), or -1.
        private static int ListModules(byte[] data, int length, List<string> names, string? wanted, List<byte>? types)
        {
            int found = -1;
            int i = 0;
            if (length > data.Length) length = data.Length;
            while (i + 9 <= length)
            {
                if (data[i] == 0x87 && data[i + 1] == 0xCD)
                {
                    int size = (data[i + 2] << 8) | data[i + 3];
                    int nameOffset = (data[i + 4] << 8) | data[i + 5];
                    int parity = 0;
                    for (int k = 0; k < 9; k++) parity ^= data[i + k];
                    if (parity == 0xFF && size >= 9 && nameOffset < size && i + nameOffset < length)
                    {
                        string name = ReadName(data, i + nameOffset);
                        names.Add(name);
                        types?.Add(data[i + 6]);
                        if (wanted != null && name == wanted && i + size <= length && size >= 6)
                        {
                            int end = i + size;   // one past the CRC
                            found = (data[end - 6] << 8) | data[end - 5];
                        }
                        i += size;
                        continue;
                    }
                }
                i++;
            }
            return found;
        }

        // An OS-9 name: 7-bit characters, the last one with bit 7 set.
        private static string ReadName(byte[] data, int start)
        {
            StringBuilder sb = new StringBuilder(16);
            for (int i = start; i < data.Length && sb.Length < 32; i++)
            {
                byte c = data[i];
                if (c == 0) break;
                sb.Append((char)(c & 0x7F));
                if ((c & 0x80) != 0) break;
            }
            return sb.ToString();
        }
    }
}
