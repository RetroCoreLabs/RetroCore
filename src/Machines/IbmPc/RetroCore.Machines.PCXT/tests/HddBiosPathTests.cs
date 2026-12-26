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
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Tests that exercise BOTH hard-disk-BIOS strategies of the PC/XT (IBM
    /// PC/XT) machine:
    /// <para>
    /// - <c>--hdd-bios=hle</c> (the default): a C# INT 13h servicer reached through a
    ///   synthetic option ROM + a CPU software-INT trap. Its boot test lives in
    ///   <see cref="HardDiskBootTests"/>; here we add deterministic wiring tests.
    /// - <c>--hdd-bios=rom</c>: a REAL XT-IDE boot option ROM drives the actual
    ///   <see cref="XtIdeAdapter"/> at port 0x300 with register-level PIO. The ROM is
    ///   authored entirely in this fixture (a tiny MIT/clean-room image — NOT the GPL
    ///   XTIDE Universal BIOS), written to a temp file, and supplied via
    ///   <c>--rom:xtide=&lt;temp&gt;</c>, so the rom path boots end-to-end with no
    ///   external/GPL ROM.
    /// </para>
    /// </summary>
    [TestFixture]
    public class HddBiosPathTests
    {
        // The marker the synthetic MBR boot code writes straight into MDA VRAM.
        private const string Marker = "HDBOOTOK";

        // MDA text page base — the MBR writes there directly (no INT 10h needed).

        // The XT-IDE command-block base port (PC/XT HDD convention).
        private const int XtIdeBase = 0x300;

        // Scratchpad for the temp ROM image + boot-screen dumps (session-isolated).
        private const string Scratchpad =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";

        // ── Wiring tests (deterministic, no boot, CI-safe) ──────────────────

        /// <summary>
        /// HLE is the default: the INT 13h software trap is installed and the
        /// synthetic HLE option ROM (signature 0x55,0xAA) is mapped at 0xD0000.
        /// </summary>
        [Test]
        public void Hle_mode_installs_int13_trap()
        {
            PcXtMachine machine = new PcXtMachine();

            Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Hle), "default HDD bios mode should be HLE");
            Assert.That(machine.Intel8086.OnSoftwareInterrupt, Is.Not.Null, "HLE must wire the INT 13h software trap");
            // The synthetic HLE option ROM sits at 0xD0000 with the option-ROM signature.
            Assert.That(machine.Bus.ReadMemory(0xD0000u), Is.EqualTo(0x55), "HLE option ROM signature byte 0 (0x55) missing");
            Assert.That(machine.Bus.ReadMemory(0xD0001u), Is.EqualTo(0xAA), "HLE option ROM signature byte 1 (0xAA) missing");
        }

        /// <summary>
        /// Switching to rom-mode clears the INT 13h software trap (the option ROM
        /// owns fixed disks) and installs the XT-IDE image — NOT the HLE one. The
        /// real discriminator between the two ROMs is that the trap is null in
        /// rom-mode; we also assert the installed first byte is the XT-IDE image's.
        /// </summary>
        [Test]
        public void Rom_mode_disables_int13_trap()
        {
            byte[] rom = BuildXtIdeTestOptionRom();
            string romPath = WriteTempRom(rom, "rom-mode-disables-trap");
            try
            {
                PcXtMachine machine = new PcXtMachine();
                machine.ConfigureFromArgs(new[] { "--hdd-bios=rom", "--rom:xtide=" + romPath });

                Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Rom), "mode should be Rom after --hdd-bios=rom");
                // THE discriminator: rom-mode must NOT route INT 13h through the C# servicer.
                Assert.That(machine.Intel8086.OnSoftwareInterrupt, Is.Null, "rom-mode must NOT wire the C# INT 13h trap");
                // The XT-IDE image is installed at 0xD0000 (both ROMs start 0x55,0xAA).
                Assert.That(machine.Bus.ReadMemory(0xD0000u), Is.EqualTo(rom[0]), "XT-IDE ROM byte 0 not installed at 0xD0000");
                Assert.That(machine.Bus.ReadMemory(0xD0001u), Is.EqualTo(rom[1]), "XT-IDE ROM byte 1 not installed at 0xD0000");
                // A distinguishing byte: our XT-IDE image's first init opcode (offset 3) is
                // 0xFA (cli); the HLE image's offset-3 opcode is 0x1E (push ds). Asserting it
                // proves the xtide image — not the HLE image — is what got mapped.
                Assert.That(machine.Bus.ReadMemory(0xD0003u), Is.EqualTo(rom[3]), "offset-3 init opcode should match the XT-IDE image (cli=0xFA), not the HLE image (push ds=0x1E)");
                Assert.That(machine.Bus.ReadMemory(0xD0003u), Is.EqualTo(0xFA), "XT-IDE ROM init must begin with cli (0xFA)");
            }
            finally
            {
                TryDelete(romPath);
            }
        }

        /// <summary>
        /// hle → rom → hle round-trips the wiring: the INT 13h trap is re-enabled
        /// after returning to HLE.
        /// </summary>
        [Test]
        public void Switching_modes_round_trips()
        {
            byte[] rom = BuildXtIdeTestOptionRom();
            string romPath = WriteTempRom(rom, "round-trip");
            try
            {
                PcXtMachine machine = new PcXtMachine();

                // Default = HLE → trap present.
                Assert.That(machine.Intel8086.OnSoftwareInterrupt, Is.Not.Null, "default HLE should wire the trap");

                // → rom: trap cleared.
                machine.ConfigureFromArgs(new[] { "--hdd-bios=rom", "--rom:xtide=" + romPath });
                Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Rom));
                Assert.That(machine.Intel8086.OnSoftwareInterrupt, Is.Null, "rom-mode should clear the trap");

                // → hle: trap re-enabled.
                machine.ConfigureFromArgs(new[] { "--hdd-bios=hle" });
                Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Hle));
                Assert.That(machine.Intel8086.OnSoftwareInterrupt, Is.Not.Null, "returning to HLE should re-wire the trap");
            }
            finally
            {
                TryDelete(romPath);
            }
        }

        // ── Boot tests (need a real GLaBIOS ROM; Ignore on CI without one) ───

        /// <summary>
        /// Full rom-path boot: GLaBIOS's POST option-ROM scan FAR-CALLs the XT-IDE
        /// image's init (which revectors INT 19h to the in-ROM boot routine), then
        /// the bootstrap's INT 19h reads the MBR over the REAL XtIdeAdapter PIO path
        /// (port 0x300/0x308 + the ATA task file), verifies 0xAA55, and jumps to
        /// 0000:7C00 — where the MBR writes the marker into MDA VRAM. This proves the
        /// register-level XT-IDE path boots through our adapter + AtaHardDisk +
        /// StorageManager with no GPL/external ROM.
        /// </summary>
        [Test]
        public void Boots_from_hard_disk_via_rom()
        {
            byte[] rom = BuildXtIdeTestOptionRom();
            string romPath = WriteTempRom(rom, "boot-rom");
            try
            {
                PcXtMachine machine = new PcXtMachine();
                // GLaBIOS and the MDA card: the BIOS and screen this test was written for (the
                // defaults are IBM 05/09/86 and CGA since 2026-11-20). With IBM's BIOS this test ROM does
                // not boot the disk, not traced yet (Nuget/BUGS.md, "PC/XT test XT-IDE ROM on IBM's BIOS").
                machine.ConfigureFromArgs(new[] { "--hdd-bios=rom", "--rom:xtide=" + romPath, "--video=mda", "--bios=glabios" });

                // Require a real BIOS ROM (CI without one skips).
                if (!IsBiosResolved(machine))
                    Assert.Ignore("No BIOS ROM resolved in the PCXT ROMs folder — rom-mode HDD boot test skipped.");

                Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Rom), "mode should be Rom");

                // Build a 10 MB disk with a bootable MBR that writes the marker to MDA
                // VRAM and halts. No floppy is mounted, so INT 19h must boot the HDD via
                // the XT-IDE ROM.
                byte[] image = new byte[10 * 1024 * 1024];
                byte[] mbr = BuildBootMbr(Marker);
                Array.Copy(mbr, 0, image, 0, mbr.Length);
                Assert.That(machine.MountHardDisk(0, image, "boot.img"), Is.True, "failed to mount the bootable HDD image");

                machine.Reset();

                // Run ~40M instructions in chunks; stop early once the marker appears.
                long total = 0;
                for (int c = 0; c < 160; c++)
                {
                    total += machine.Run(250_000);
                    if (ReadMdaText(machine).Contains(Marker)) break;
                    if (machine.RunState == MachineRunState.Halted) break;
                }

                string screen = ReadMdaText(machine);
                DumpScreen("hdd-boot-rom.txt", total, screen);
                TestContext.Progress.WriteLine($"ROM-path HDD boot screen (total={total}):\n{screen}");

                Assert.That(screen, Does.Contain(Marker),
                    "rom-path HDD MBR boot code did not run — the marker never reached MDA VRAM. See hdd-boot-rom.txt.");
            }
            finally
            {
                TryDelete(romPath);
            }
        }

        /// <summary>
        /// Proves the FLOPPY-FIRST (A:→C:) boot order: with BOTH a bootable DOS
        /// floppy in A: AND a bootable HDBOOTOK hard disk mounted in C:, INT 19h
        /// must boot the FLOPPY, not the hard disk. Runs the default (hle) path.
        /// The screen must show the DOS date prompt ("Current date") and must NOT
        /// show the hard-disk marker ("HDBOOTOK").
        /// <para>
        /// This is the regression that guards the FDISK→FORMAT install workflow:
        /// after FDISK partitions the HD, a reboot must return to the floppy to run
        /// FORMAT, not IPL the half-built HD and hang at "Missing operating system".
        /// </para>
        /// </summary>
        [Test]
        public void Floppy_preferred_over_hard_disk_at_boot()
        {
            // Locate the PC-DOS 3.30 boot floppy (legacy FDC test data or MyDocuments).
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"),
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            }
            if (img == null)
                Assert.Ignore("pcdos330.img not found — floppy-preference boot test skipped.");

            PcXtMachine machine = new PcXtMachine();
            // The MDA card: the test reads the screen at B0000h (the defaults have the CGA card since 2026-11-20).
            machine.ConfigureFromArgs(new[] { "--video=mda" });

            // Require a real BIOS ROM (CI without one skips).
            if (!IsBiosResolved(machine))
                Assert.Ignore("No BIOS ROM resolved in the PCXT ROMs folder — floppy-preference boot test skipped.");

            // Default mode is HLE.
            Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Hle), "default HDD bios mode should be HLE");

            // Mount the DOS floppy in A: ...
            Assert.That(machine.LoadFloppyDisk(0, img!), Is.True, "failed to mount the DOS floppy in drive A:");

            // ... AND a bootable HDBOOTOK hard disk in C:. The floppy must win.
            byte[] hddImage = new byte[10 * 1024 * 1024];
            byte[] mbr = BuildBootMbr(Marker);
            Array.Copy(mbr, 0, hddImage, 0, mbr.Length);
            Assert.That(machine.MountHardDisk(0, hddImage, "boot.img"), Is.True, "failed to mount the bootable HDD image");

            machine.Reset();

            // Run up to 80M instructions in chunks; stop early once DOS reaches its prompt.
            // Up to 80M instructions (about 17 s at 4.77 MHz). Since 2026-11-08 the floppy
            // controller runs at real speed (head load, rotation, step times), and DOS reaches its
            // date prompt after about 42.5M instructions (8.9 s), measured; before, with every
            // floppy command done at once, 40M was enough.
            long total = 0;
            for (int c = 0; c < 320; c++)
            {
                total += machine.Run(250_000);
                if (ReadMdaText(machine).Contains("Current date")) break;
                if (machine.RunState == MachineRunState.Halted) break;
            }

            string screen = ReadMdaText(machine);
            DumpScreen("floppy-preferred.txt", total, screen);
            TestContext.Progress.WriteLine($"Floppy-preference boot screen (total={total}):\n{screen}");

            // The floppy DOS must have booted (date prompt) and the HD marker must be ABSENT.
            Assert.That(screen, Does.Contain("Current date"),
                "DOS did not reach its date prompt — the floppy was NOT preferred over the hard disk. See floppy-preferred.txt.");
            Assert.That(screen, Does.Not.Contain(Marker),
                "the hard-disk marker appeared — INT 19h booted the HD instead of the floppy (floppy-first order regressed). See floppy-preferred.txt.");
        }

        // ── The MIT XT-IDE boot option ROM (real 8086 machine code) ─────────

        // Offset in the option ROM where the INT 19h boot routine starts. The init
        // routine (at offset 3) hooks IVT[0x19] → CS:BootOffset.
        private const int BootOffset = 0x40;

        // Low-RAM scratch (0000:0510) where the init routine parks the ORIGINAL
        // INT 19h far-vector (offset word, then segment word) so the boot routine
        // can fall back to it (floppy boot) on any failure. 0000:0500-0x05FF is the
        // standard BIOS/DOS print-screen+scratch area, free at boot time.
        private const int SavedVectorOffset = 0x0510;

        /// <summary>
        /// Build the MIT/clean-room XT-IDE boot option ROM. It is a REAL 8086 option
        /// ROM image (signature + size + init code + checksum):
        /// <para>
        /// - Header: [0]=0x55, [1]=0xAA, [2]=size in 512-byte blocks; init code at
        ///   offset 3; the final byte fixes the 8-bit checksum to 0.
        /// - Init (FAR-CALLed by GLaBIOS POST): sets BDA 40:75h=1, saves the old
        ///   INT 19h vector to 0000:0510, revectors INT 19h to CS:BootOffset, RETF.
        /// - Boot routine (INT 19h): PIO-reads the MBR (LBA0 / CHS 0,0,1) from drive 0
        ///   over the XtIdeAdapter into 0000:7C00, verifies 0xAA55, JMP 0000:7C00.
        ///   On any failure it FAR-jumps to the saved original INT 19h (floppy fallback).
        /// </para>
        /// </summary>
        /// <returns>The complete option-ROM image (a multiple of 512 bytes, checksum-corrected).</returns>
        private static byte[] BuildXtIdeTestOptionRom()
        {
            // One 512-byte block is plenty for the init + boot routine.
            byte[] rom = new byte[512];
            rom[0] = 0x55;            // option-ROM signature byte 0
            rom[1] = 0xAA;            // option-ROM signature byte 1
            rom[2] = 0x01;            // size = 1 x 512-byte block

            BuildInit(rom, 3);                 // init routine at offset 3
            BuildBootRoutine(rom, BootOffset); // INT 19h boot routine at offset 0x40

            // Fix the 8-bit checksum: the sum of all 512 bytes (mod 256) must be 0.
            int sum = 0;
            for (int b = 0; b < rom.Length - 1; b++) sum += rom[b];
            rom[rom.Length - 1] = (byte)((0x100 - (sum & 0xFF)) & 0xFF);
            return rom;
        }

        // Emit the POST init routine at the given offset. GLaBIOS FAR-CALLs offset 3
        // during its option-ROM scan; we must RETF when done.
        //
        //   cli                         ; no interrupts while we touch the IVT
        //   push ds / push es / push ax
        //   ; BDA 40:75h = 1 (one fixed disk)
        //   mov ax, 0x0040 ; mov ds, ax ; mov byte [0x0075], 1
        //   ; save old INT 19h (0000:0064..0067) into 0000:0510..0513 via ES=0/DS=0
        //   xor ax, ax ; mov ds, ax ; mov es, ax
        //   mov ax, [0x0064] ; mov [SavedVectorOffset+0], ax     ; old offset
        //   mov ax, [0x0066] ; mov [SavedVectorOffset+2], ax     ; old segment
        //   ; revector INT 19h -> CS:BootOffset
        //   mov word [0x0064], BootOffset
        //   mov ax, cs ; mov [0x0066], ax
        //   pop ax / pop es / pop ds / sti / retf
        private static void BuildInit(byte[] rom, int start)
        {
            int i = start;
            rom[i++] = 0xFA;                                                   // cli
            rom[i++] = 0x1E;                                                   // push ds
            rom[i++] = 0x06;                                                   // push es
            rom[i++] = 0x50;                                                   // push ax

            // BDA 40:75h = 1.
            rom[i++] = 0xB8; rom[i++] = 0x40; rom[i++] = 0x00;                 // mov ax, 0x0040
            rom[i++] = 0x8E; rom[i++] = 0xD8;                                  // mov ds, ax
            rom[i++] = 0xC6; rom[i++] = 0x06; rom[i++] = 0x75; rom[i++] = 0x00; rom[i++] = 0x01; // mov byte [0x0075], 1

            // DS=0, ES=0 (the IVT + the scratch both live in segment 0).
            rom[i++] = 0x31; rom[i++] = 0xC0;                                  // xor ax, ax
            rom[i++] = 0x8E; rom[i++] = 0xD8;                                  // mov ds, ax
            rom[i++] = 0x8E; rom[i++] = 0xC0;                                  // mov es, ax

            // Save the old INT 19h offset word: AX = [0x0064]; [SavedVectorOffset] = AX.
            rom[i++] = 0xA1; rom[i++] = 0x64; rom[i++] = 0x00;                 // mov ax, [0x0064]
            rom[i++] = 0xA3; rom[i++] = (byte)(SavedVectorOffset & 0xFF); rom[i++] = (byte)(SavedVectorOffset >> 8); // mov [0x0510], ax
            // Save the old INT 19h segment word: AX = [0x0066]; [SavedVectorOffset+2] = AX.
            rom[i++] = 0xA1; rom[i++] = 0x66; rom[i++] = 0x00;                 // mov ax, [0x0066]
            rom[i++] = 0xA3; rom[i++] = (byte)((SavedVectorOffset + 2) & 0xFF); rom[i++] = (byte)((SavedVectorOffset + 2) >> 8); // mov [0x0512], ax

            // Revector INT 19h -> CS:BootOffset.
            rom[i++] = 0xC7; rom[i++] = 0x06; rom[i++] = 0x64; rom[i++] = 0x00; rom[i++] = (byte)BootOffset; rom[i++] = 0x00; // mov word [0x0064], BootOffset
            rom[i++] = 0x8C; rom[i++] = 0xC8;                                  // mov ax, cs
            rom[i++] = 0xA3; rom[i++] = 0x66; rom[i++] = 0x00;                 // mov [0x0066], ax

            rom[i++] = 0x58;                                                   // pop ax
            rom[i++] = 0x07;                                                   // pop es
            rom[i++] = 0x1F;                                                   // pop ds
            rom[i++] = 0xFB;                                                   // sti
            rom[i++] = 0xCB;                                                   // retf
        }

        // Emit the INT 19h boot routine at the given offset. REAL PC/XT A:→C:
        // order: it FIRST tries to boot the floppy (drive 0) via the BIOS
        // INT 13h AH=02h read, and only if that fails PIO-reads the MBR
        // (LBA 0 == CHS cyl0/head0/sector1) from drive 0 over the XtIdeAdapter
        // into 0000:7C00. Either path verifies the 0xAA55 boot signature and
        // JMP 0000:7C00. On total failure it FAR-jumps to the saved original
        // INT 19h vector (the BIOS bootstrap → "Disk Boot Fail").
        //
        // WHY floppy-first: a freshly FDISK-partitioned but not-yet-FORMATted
        // hard disk would otherwise IPL its half-built MBR and hang at "Missing
        // operating system", never returning to the floppy to run FORMAT. The
        // A:→C: order keeps the FDISK→FORMAT install workflow intact.
        //
        // XT-IDE port layout (base 0x300): offset 0 (0x300) = data-low (read fetches a
        // 16-bit word, returns low + latches high); offset 8 (0x308) = data-high latch
        // (read returns the latched high byte); offsets 1-7 = ATA task file
        // (2=SectorCount, 3=SectorNumber/LBALow, 4=CylLow, 5=CylHigh, 6=Drive/Head,
        // 7=Status[r]/Command[w]).
        private static void BuildBootRoutine(byte[] rom, int start)
        {
            int i = start;

            // sti ; cld.
            rom[i++] = 0xFB;                                  // sti
            rom[i++] = 0xFC;                                  // cld

            // ── Step 1: try the FLOPPY (drive 0) via the BIOS INT 13h ─────────
            // Read sector 1 of cyl0/head0 from drive 0 into ES:BX=0000:7C00.
            // INT 13h AH=02h, AL=1, CH=0, CL=1, DH=0, DL=0. In HLE mode the C#
            // INT 13h trap returns false for DL<0x80, so this reaches the real
            // GLaBIOS floppy handler. CF=1 (drive not ready) when A: is empty.
            rom[i++] = 0x31; rom[i++] = 0xC0;                 // xor ax, ax
            rom[i++] = 0x8E; rom[i++] = 0xC0;                 // mov es, ax            ; ES = 0
            rom[i++] = 0xBB; rom[i++] = 0x00; rom[i++] = 0x7C; // mov bx, 0x7C00       ; ES:BX = 0000:7C00
            rom[i++] = 0xB8; rom[i++] = 0x01; rom[i++] = 0x02; // mov ax, 0x0201       ; AH=02h read, AL=1 sector
            rom[i++] = 0xB9; rom[i++] = 0x01; rom[i++] = 0x00; // mov cx, 0x0001       ; CH=0 cyl, CL=1 sector
            rom[i++] = 0xBA; rom[i++] = 0x00; rom[i++] = 0x00; // mov dx, 0x0000       ; DH=0 head, DL=0 floppy A:
            rom[i++] = 0xCD; rom[i++] = 0x13;                 // int 13h              ; BIOS floppy read
            rom[i++] = 0x72; int fdJc = i; rom[i++] = 0x00;   // jc tryHd             ; read failed → try the HD
            // Floppy read OK — verify the 0xAA55 boot signature at 0000:7DFE.
            rom[i++] = 0x81; rom[i++] = 0x3E; rom[i++] = 0xFE; rom[i++] = 0x7D; rom[i++] = 0x55; rom[i++] = 0xAA; // cmp word [0x7DFE], 0xAA55
            rom[i++] = 0x75; int fdJne = i; rom[i++] = 0x00;  // jne tryHd            ; not bootable → try the HD
            // Boot the floppy! JMP 0000:7C00 (far).
            rom[i++] = 0xEA; rom[i++] = 0x00; rom[i++] = 0x7C; rom[i++] = 0x00; rom[i++] = 0x00; // jmp 0000:7C00

            // ── Step 2: try the HARD DISK (drive 0) via the XtIdeAdapter PIO ──
            // tryHd: ES=0, DI=0x7C00 (MBR destination 0000:7C00).
            int tryHdLabel = i;
            PatchRel8(rom, fdJc, tryHdLabel);
            PatchRel8(rom, fdJne, tryHdLabel);
            rom[i++] = 0x31; rom[i++] = 0xC0;                 // xor ax, ax
            rom[i++] = 0x8E; rom[i++] = 0xC0;                 // mov es, ax            ; ES = 0
            rom[i++] = 0xBF; rom[i++] = 0x00; rom[i++] = 0x7C; // mov di, 0x7C00       ; DI = 0x7C00

            // Program the ATA task file for a 1-sector READ of CHS (0,0,1) on drive 0.
            //   mov dx, 0x306 ; mov al, 0xA0 ; out dx, al   ; Drive/Head: DEV0, CHS, head0
            rom[i++] = 0xBA; rom[i++] = 0x06; rom[i++] = 0x03; // mov dx, 0x306
            rom[i++] = 0xB0; rom[i++] = 0xA0;                 // mov al, 0xA0
            rom[i++] = 0xEE;                                  // out dx, al
            //   mov dx, 0x302 ; mov al, 1 ; out dx, al       ; SectorCount = 1
            rom[i++] = 0xBA; rom[i++] = 0x02; rom[i++] = 0x03; // mov dx, 0x302
            rom[i++] = 0xB0; rom[i++] = 0x01;                 // mov al, 1
            rom[i++] = 0xEE;                                  // out dx, al
            //   mov dx, 0x303 ; mov al, 1 ; out dx, al       ; SectorNumber = 1 (CHS sector is 1-based)
            rom[i++] = 0xBA; rom[i++] = 0x03; rom[i++] = 0x03; // mov dx, 0x303
            rom[i++] = 0xB0; rom[i++] = 0x01;                 // mov al, 1
            rom[i++] = 0xEE;                                  // out dx, al
            //   mov dx, 0x304 ; mov al, 0 ; out dx, al       ; CylLow = 0
            rom[i++] = 0xBA; rom[i++] = 0x04; rom[i++] = 0x03; // mov dx, 0x304
            rom[i++] = 0xB0; rom[i++] = 0x00;                 // mov al, 0
            rom[i++] = 0xEE;                                  // out dx, al
            //   mov dx, 0x305 ; mov al, 0 ; out dx, al       ; CylHigh = 0
            rom[i++] = 0xBA; rom[i++] = 0x05; rom[i++] = 0x03; // mov dx, 0x305
            rom[i++] = 0xB0; rom[i++] = 0x00;                 // mov al, 0
            rom[i++] = 0xEE;                                  // out dx, al
            //   mov dx, 0x307 ; mov al, 0x20 ; out dx, al    ; Command = READ SECTORS (0x20)
            rom[i++] = 0xBA; rom[i++] = 0x07; rom[i++] = 0x03; // mov dx, 0x307
            rom[i++] = 0xB0; rom[i++] = 0x20;                 // mov al, 0x20
            rom[i++] = 0xEE;                                  // out dx, al

            // Poll Status (0x307) until BSY(0x80)=0 AND DRQ(0x08)=1.
            //   DX still = 0x307.
            // poll:
            int pollLabel = i;
            rom[i++] = 0xEC;                                  // in al, dx            ; AL = Status
            rom[i++] = 0xA8; rom[i++] = 0x80;                 // test al, 0x80        ; BSY?
            rom[i++] = 0x75; int jnzBsy = i; rom[i++] = 0x00; // jnz poll             ; busy → keep polling
            rom[i++] = 0xA8; rom[i++] = 0x08;                 // test al, 0x08        ; DRQ?
            rom[i++] = 0x74; int jzDrq = i; rom[i++] = 0x00;  // jz poll              ; no data yet → keep polling
            PatchRel8(rom, jnzBsy, pollLabel);
            PatchRel8(rom, jzDrq, pollLabel);

            // Transfer 256 words (512 bytes) into ES:DI:
            //   mov cx, 256
            rom[i++] = 0xB9; rom[i++] = 0x00; rom[i++] = 0x01; // mov cx, 0x0100      ; 256 words
            // copy:
            int copyLabel = i;
            //   mov dx, 0x300 ; in al, dx ; stosb              ; data-low byte (latches high)
            rom[i++] = 0xBA; rom[i++] = 0x00; rom[i++] = 0x03; // mov dx, 0x300
            rom[i++] = 0xEC;                                  // in al, dx            ; AL = data low
            rom[i++] = 0xAA;                                  // stosb                ; ES:[DI++] = AL
            //   mov dx, 0x308 ; in al, dx ; stosb              ; latched data-high byte
            rom[i++] = 0xBA; rom[i++] = 0x08; rom[i++] = 0x03; // mov dx, 0x308
            rom[i++] = 0xEC;                                  // in al, dx            ; AL = data high (latch)
            rom[i++] = 0xAA;                                  // stosb                ; ES:[DI++] = AL
            //   loop copy
            rom[i++] = 0xE2; int loopRel = i; rom[i++] = 0x00; // loop copy
            PatchRel8(rom, loopRel, copyLabel);

            // Verify the 0xAA55 boot signature at 0000:7DFE.
            //   cmp word [0x7DFE], 0xAA55 ; jne fail
            rom[i++] = 0x81; rom[i++] = 0x3E; rom[i++] = 0xFE; rom[i++] = 0x7D; rom[i++] = 0x55; rom[i++] = 0xAA; // cmp word [0x7DFE], 0xAA55
            rom[i++] = 0x75; int jneFail = i; rom[i++] = 0x00; // jne fail

            // Boot! JMP 0000:7C00 (far).
            rom[i++] = 0xEA; rom[i++] = 0x00; rom[i++] = 0x7C; rom[i++] = 0x00; rom[i++] = 0x00; // jmp 0000:7C00

            // fail: FAR-jump to the saved original INT 19h vector (floppy fallback).
            //   jmp far [0000:SavedVectorOffset]  (segment 0, the scratch we wrote in init)
            int failLabel = i;
            PatchRel8(rom, jneFail, failLabel);
            // We need DS=0 for the indirect far-jump operand fetch. Set it explicitly.
            rom[i++] = 0x31; rom[i++] = 0xC0;                 // xor ax, ax
            rom[i++] = 0x8E; rom[i++] = 0xD8;                 // mov ds, ax           ; DS = 0
            //   jmp far [SavedVectorOffset]  -> opcode FF /5, mod=00 r/m=110 (disp16 absolute)
            rom[i++] = 0xFF; rom[i++] = 0x2E; rom[i++] = (byte)(SavedVectorOffset & 0xFF); rom[i++] = (byte)(SavedVectorOffset >> 8); // jmp far [0x0510]
        }

        // Patch an already-emitted rel8 jump (the byte at operandPos holds the rel8)
        // so it branches to absoluteTarget. rel8 = target - (operandPos + 1).
        private static void PatchRel8(byte[] rom, int operandPos, int absoluteTarget)
        {
            int rel = absoluteTarget - (operandPos + 1);
            rom[operandPos] = (byte)rel;
        }

        // ── Shared helpers (mirroring HardDiskBootTests) ────────────────────

        // Build a 512-byte MBR whose boot code writes the marker straight into MDA
        // VRAM (0xB000:0000) and halts — needs no BIOS INT 10h.
        private static byte[] BuildBootMbr(string marker)
        {
            byte[] mbr = new byte[512];
            int i = 0;
            mbr[i++] = 0xFA;                                   // cli
            mbr[i++] = 0xB8; mbr[i++] = 0x00; mbr[i++] = 0xB0; // mov ax, 0xB000
            mbr[i++] = 0x8E; mbr[i++] = 0xC0;                  // mov es, ax
            mbr[i++] = 0x31; mbr[i++] = 0xFF;                  // xor di, di
            for (int c = 0; c < marker.Length; c++)
            {
                mbr[i++] = 0xB0; mbr[i++] = (byte)marker[c];   // mov al, char
                mbr[i++] = 0xAA;                               // stosb
                mbr[i++] = 0xB0; mbr[i++] = 0x07;              // mov al, 0x07 (attribute)
                mbr[i++] = 0xAA;                               // stosb
            }
            mbr[i++] = 0xEB; mbr[i++] = 0xFE;                  // jmp $

            mbr[0x1FE] = 0x55;
            mbr[0x1FF] = 0xAA;
            return mbr;
        }

        // Read the 80x25 text page of the screen (the display card fitted) as printable text.
        private static string ReadMdaText(PcXtMachine machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    uint addr = machine.Video.VideoRamBase + (uint)((row * 80 + col) * 2);
                    byte ch = machine.Bus.ReadMemory(addr);
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : (ch == 0 ? ' ' : '.'));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        // True when the BIOS slot resolved to a real ROM (CI without one → false).
        private static bool IsBiosResolved(PcXtMachine machine)
        {
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if ((report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden)
                    && !string.Equals(report[i].Slot, "xtide", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        // Write the ROM image to a temp file under the scratchpad; return its path.
        private static string WriteTempRom(byte[] rom, string tag)
        {
            try { Directory.CreateDirectory(Scratchpad); } catch (IOException) { }
            string path = Path.Combine(Scratchpad, "xtide-test-" + tag + ".bin");
            File.WriteAllBytes(path, rom);
            return path;
        }

        // Dump a boot screen + the instruction count to a scratchpad text file.
        private static void DumpScreen(string fileName, long total, string screen)
        {
            try
            {
                Directory.CreateDirectory(Scratchpad);
                File.WriteAllText(Path.Combine(Scratchpad, fileName), $"total={total}\n{screen}");
            }
            catch (IOException) { }
        }

        // Best-effort delete of a temp ROM file (ignore I/O failures).
        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
    }
}
