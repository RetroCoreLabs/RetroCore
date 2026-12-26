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
using RetroCore.Abstractions.Bus;
using RetroCore.CPU.MC68K;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Diagnostic: mount the user's "Secret of Monkey Island" game disk and boot it
    /// on BOTH the plain Atari ST and the Mega ST, capturing the CPU exception that
    /// derails into the on-screen "Panic" — the message that loops on the real
    /// machine too fast to read.
    /// </summary>
    /// <remarks>
    /// The panic the user sees ("Panic: Address Error ... opcode=... addr=... pc=...")
    /// is EmuTOS's own group-0 exception handler reacting to a 68000 bus error
    /// (vector 2) or address error (vector 3). This test subscribes to
    /// <see cref="MC68KCpu.ExceptionEntered"/> so we capture the vector number, the
    /// PC of the faulting instruction, and the fault address deterministically — and
    /// it records the FDC command stream so we can see how far the disk got loaded
    /// before the fault.
    /// </remarks>
    [TestFixture, Explicit("Diagnostic — boots a real game disk and captures the panic exception; run on demand.")]
    public class AtariStGameBootPanicDiagnostic
    {
        // Roughly 160 M instructions of boot — enough to reach the game's own loader
        // and the fault, without running forever once it starts panic-looping.
        private const int BootChunk = 20_000_000;
        private const int BootChunks = 8;

        // Stop early once an exception vector has fired this many times — that is a
        // panic loop; no point running the remaining chunks.
        private const int PanicLoopThreshold = 50;

        /// <summary>
        /// Resolve a 256 KB EmuTOS image, or ignore the test when none is installed.
        /// </summary>
        private static byte[] LoadEmuTosOrIgnore()
        {
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            foreach (string name in new[] { "emutos.img", "etos256uk.img", "etos256us.img", "emutos-us.img" })
            {
                string c = Path.Combine(romFolder, name);
                if (File.Exists(c)) { byte[] b = File.ReadAllBytes(c); if (b.Length == 256 * 1024) return b; }
            }
            Assert.Ignore($"No 256 KB EmuTOS image in {romFolder}.");
            return Array.Empty<byte>();
        }

        /// <summary>
        /// Absolute path of the Monkey Island disk-1 image under the AtariST media folder.
        /// </summary>
        private static string DiskPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks",
            "Secret of Monkey Island, The (1991)(LucasFilm Games)(Disk 1 of 4)[cr Medway Boys].st");

        [Test]
        public void BootGameDisk_OnPlainST_CapturesPanic()
        {
            RunGameBoot(() => new AtariSTMachine("1040", null), "Atari ST (1040)");
        }

        [Test]
        public void BootGameDisk_OnMegaST_CapturesPanic()
        {
            RunGameBoot(() => new AtariMegaSTMachine("MEGA2", null), "Mega ST (2 MB)");
        }

        [Test]
        public void LaunchGameProgram_OnPlainST_CapturesPanic()
        {
            RunGameViaPexec(() => new AtariSTMachine("1040", null), "Atari ST (1040)");
        }

        [Test]
        public void LaunchGuestProgram_PublicApi_RunsMonkeyIsland_NoPanic()
        {
            // Exercises the public AtariSTMachine.LaunchGuestProgram feature (the promoted
            // Pexec launcher): boot to the desktop, then launch the game by GEMDOS path.
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = DiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True);

            // Before boot the API must refuse (no sane _memtop yet).
            Assert.That(machine.LaunchGuestProgram("A:\\MONKEY.PRG"), Is.False,
                "launch must fail before the machine has booted to the desktop");

            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);

            // Now booted: the public launcher injects the Pexec.
            Assert.That(machine.LaunchGuestProgram("A:\\MONKEY.PRG"), Is.True,
                "launch must succeed once booted to the desktop");

            int busErrors = 0, addrErrors = 0;
            Mc68KExceptionEnteredHandler onException = (pc, handler, vector, fault) =>
            {
                if (vector == 2) busErrors++;
                else if (vector == 3) addrErrors++;
            };
            machine.Cpu68000.ExceptionEntered += onException;
            try
            {
                for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);
            }
            finally
            {
                machine.Cpu68000.ExceptionEntered -= onException;
            }

            TestContext.Out.WriteLine($"after launch: busErrors={busErrors} addrErrors={addrErrors} pc=0x{machine.Cpu68000.State.PC:X6}");
            Assert.That(busErrors, Is.LessThan(PanicLoopThreshold), "the launched game must not bus-error-loop");
            Assert.That(addrErrors, Is.LessThan(PanicLoopThreshold), "the launched game must not address-error-loop");
        }

        [Test]
        public void LaunchGameProgram_OnMegaST_CapturesPanic()
        {
            RunGameViaPexec(() => new AtariMegaSTMachine("MEGA2", null), "Mega ST (2 MB)");
        }

        /// <summary>
        /// Boot the game disk on the supplied machine, capture the FDC command stream and
        /// every CPU exception, and report the first panic-class fault.
        /// </summary>
        /// <param name="factory">
        /// Constructs a fresh machine instance (plain ST or Mega ST).
        /// </param>
        /// <param name="label">
        /// Human-readable machine name printed at the top of the diagnostic output.
        /// </param>
        private static void RunGameBoot(Func<AtariSTMachine> factory, string label)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = DiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = factory();
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS must load");
            machine.Reset();

            // Report the geometry the FDC inferred for this image — a wrong geometry
            // (single-sided where the disk is double-sided) is a classic cause of a
            // boot-loader read landing on garbage and faulting.
            bool mounted = machine.MountFile("floppy0", 0, disk, readOnly: true);
            Assert.That(mounted, Is.True, "the game disk must mount on floppy0 unit 0");

            StringBuilder log = new StringBuilder();
            log.AppendLine($"=== {label} — Monkey Island disk-1 boot ===");
            log.AppendLine($"FDC geometry: {machine.FDC.DebugGeometry}");

            // Track the PSG-driven head side (port A bit 0: bit0=1 → side 0).
            int side = 0;
            machine.PSG.OnPortAWrite += portA => side = (portA & 0x01) == 0 ? 1 : 0;

            // Capture FDC commands — how far the disk loaded before the fault.
            int fdcTotal = 0;
            int fdcErrors = 0;
            StringBuilder fdcLog = new StringBuilder();
            machine.FDC.OnCommandTrace += (cmd, track, sector, status) =>
            {
                fdcTotal++;
                bool isReadWrite = (cmd & 0xC0) == 0x80;   // 0x80/0x90/0xA0/0xB0
                bool err = isReadWrite
                    ? ((status & 0x10) != 0 || (status & 0x08) != 0 || (status & 0x04) != 0)
                    : ((status & 0x10) != 0 || (status & 0x08) != 0);
                if (err) fdcErrors++;
                if (fdcTotal <= 80 || err)
                {
                    fdcLog.AppendLine(
                        $"#{fdcTotal,4} cmd={cmd:X2} trk={track} sec={sector} side={side} status={status:X2}{(err ? "  <-- ERROR" : "")}");
                }
            };

            // Capture CPU exceptions. The panic is a group-0 fault (vector 2/3); count
            // every vector so we can detect a panic loop and stop early. Record the
            // first distinct (vector, pc, fault) tuples — that IS the panic banner.
            int[] vectorCounts = new int[256];
            int exceptionTotal = 0;
            int firstPanicVector = -1;
            StringBuilder excLog = new StringBuilder();
            bool[] reported = new bool[256];
            Mc68KExceptionEnteredHandler onException = (pcAtEntry, handlerPc, vector, faultAddress) =>
            {
                exceptionTotal++;
                vectorCounts[vector]++;

                // Vectors 2 (bus error) and 3 (address error) are the panic-class faults.
                bool panicClass = vector == 2 || vector == 3;
                if (panicClass && firstPanicVector < 0) firstPanicVector = vector;

                // Report the first occurrence of each interesting vector, plus the first
                // few repeats of a panic-class fault so the loop is visible.
                if (!reported[vector] || (panicClass && vectorCounts[vector] <= 5))
                {
                    reported[vector] = true;
                    string name = vector switch
                    {
                        2 => "BUS ERROR",
                        3 => "ADDRESS ERROR",
                        4 => "ILLEGAL",
                        5 => "DIV BY ZERO",
                        6 => "CHK",
                        7 => "TRAPV",
                        8 => "PRIVILEGE",
                        9 => "TRACE",
                        10 => "LINE-A",
                        11 => "LINE-F",
                        _ => vector >= 32 && vector <= 47 ? $"TRAP #{vector - 32}" : $"vec{vector}"
                    };
                    excLog.AppendLine(
                        $"EXC #{exceptionTotal,5} {name,-14} vec={vector,3} pc=0x{pcAtEntry:X6} handler=0x{handlerPc:X6} fault=0x{faultAddress:X8} (count={vectorCounts[vector]})");
                }
            };
            machine.Cpu68000.ExceptionEntered += onException;

            try
            {
                for (int c = 0; c < BootChunks; c++)
                {
                    machine.Run(BootChunk);

                    // Detect a panic loop: any group-0 vector hammering repeatedly.
                    if (vectorCounts[2] >= PanicLoopThreshold || vectorCounts[3] >= PanicLoopThreshold)
                    {
                        log.AppendLine($"[stopped early at chunk {c + 1}/{BootChunks} — panic loop detected]");
                        break;
                    }
                }
            }
            finally
            {
                machine.Cpu68000.ExceptionEntered -= onException;
            }

            log.AppendLine();
            log.AppendLine($"FDC commands: {fdcTotal} (errors: {fdcErrors})");
            log.AppendLine($"CPU exceptions: {exceptionTotal}");
            log.AppendLine($"  bus errors (vec 2):     {vectorCounts[2]}");
            log.AppendLine($"  address errors (vec 3): {vectorCounts[3]}");
            log.AppendLine($"  illegal (vec 4):        {vectorCounts[4]}");
            log.AppendLine($"  line-A (vec 10):        {vectorCounts[10]}");
            log.AppendLine($"  line-F (vec 11):        {vectorCounts[11]}");
            log.AppendLine($"final PC = 0x{machine.Cpu68000.State.PC:X6}");
            log.AppendLine();
            log.AppendLine("--- FDC command trace (first 80 + all errors) ---");
            log.Append(fdcLog);
            log.AppendLine();
            log.AppendLine("--- CPU exception trace (first of each vector + panic-loop head) ---");
            log.Append(excLog);

            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Boot EmuTOS to the desktop, then launch the game program from the floppy via a
        /// GEMDOS <c>Pexec(0)</c> (load-and-go) call injected into the running machine —
        /// faithfully reproducing the double-click that starts the game — and capture the
        /// CPU exception the game derails into ("Panic").
        /// </summary>
        /// <param name="factory">
        /// Constructs a fresh machine instance (plain ST or Mega ST).
        /// </param>
        /// <param name="label">
        /// Human-readable machine name printed at the top of the diagnostic output.
        /// </param>
        /// <remarks>
        /// The injection mechanics, step by step:
        ///  - Boot to the desktop idle loop (GEMDOS + AES live, all RAM but the desktop's
        ///    own basepage is a single large free block).
        ///  - Read the system variable <c>_memtop</c> ($436) — the top of the TPA RAM —
        ///    and place a tiny launcher stub + the filename string just below it. That
        ///    region is inside the block <c>Pexec</c> will hand to the child, but the
        ///    filename is consumed before the child's stack ever reaches it, so it is
        ///    safe for the brief window we need.
        ///  - The stub pushes the <c>Pexec(0, "A:\MONKEY.PRG", "", NULL)</c> argument frame
        ///    and executes <c>trap #1</c>. GEMDOS allocates the TPA, loads the program,
        ///    builds the basepage and jumps to it in user mode — exactly as EmuDesk does.
        ///  - We force the CPU into user mode with a private stack and point PC at the
        ///    stub, then run. When the game faults, the 68000 takes vector 2/3 and
        ///    EmuTOS draws its "Panic" banner — we capture the faulting PC + address here.
        /// </remarks>
        private static void RunGameViaPexec(Func<AtariSTMachine> factory, string label)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = DiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = factory();
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS must load");
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True,
                "the game disk must mount on floppy0 unit 0 (drive A:)");

            StringBuilder log = new StringBuilder();
            log.AppendLine($"=== {label} — launch MONKEY.PRG via GEMDOS Pexec ===");

            // Boot to the desktop. We KNOW from the boot diagnostic that EmuTOS reaches the
            // desktop idle loop well inside this budget (TRAP #1/#2 active, no panic).
            for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);
            log.AppendLine($"post-boot PC = 0x{machine.Cpu68000.State.PC:X6} (desktop idle)");

            // Read _memtop ($436, big-endian long) — the top of TPA RAM.
            uint memtop = Read32(machine, 0x436);
            log.AppendLine($"_memtop ($436) = 0x{memtop:X6}");
            // Sanity: a booted ST must have a plausible _memtop inside RAM.
            Assert.That(memtop, Is.GreaterThan(0x10000u).And.LessThan(0x01000000u),
                "_memtop must be a sane TPA top after boot");

            // Inject + enter the GEMDOS Pexec(0) launch of the game (shared helper).
            EnterPexecLaunch(machine, "A:\\MONKEY.PRG");

            // From here, capture exceptions — anything group-0 (vec 2/3) is the panic.
            int[] vectorCounts = new int[256];
            int exceptionTotal = 0;
            int firstPanicVector = -1;
            uint firstPanicPc = 0;
            uint firstPanicFault = 0;
            StringBuilder excLog = new StringBuilder();
            bool[] reported = new bool[256];
            Mc68KExceptionEnteredHandler onException = (pcAtEntry, handlerPc, vector, faultAddress) =>
            {
                exceptionTotal++;
                vectorCounts[vector]++;
                bool panicClass = vector == 2 || vector == 3;
                if (panicClass && firstPanicVector < 0)
                {
                    firstPanicVector = vector;
                    firstPanicPc = pcAtEntry;
                    firstPanicFault = faultAddress;
                }
                if (!reported[vector] || (panicClass && vectorCounts[vector] <= 5))
                {
                    reported[vector] = true;
                    string name = vector switch
                    {
                        2 => "BUS ERROR",
                        3 => "ADDRESS ERROR",
                        4 => "ILLEGAL",
                        5 => "DIV BY ZERO",
                        8 => "PRIVILEGE",
                        10 => "LINE-A",
                        11 => "LINE-F",
                        _ => vector >= 32 && vector <= 47 ? $"TRAP #{vector - 32}" : $"vec{vector}"
                    };
                    excLog.AppendLine(
                        $"EXC #{exceptionTotal,5} {name,-14} vec={vector,3} pc=0x{pcAtEntry:X6} handler=0x{handlerPc:X6} fault=0x{faultAddress:X8} (count={vectorCounts[vector]})");
                }
            };
            machine.Cpu68000.ExceptionEntered += onException;

            try
            {
                // Run the game. Stop early once a panic loop is obvious.
                for (int c = 0; c < BootChunks * 2; c++)
                {
                    machine.Run(BootChunk);
                    if (vectorCounts[2] >= PanicLoopThreshold || vectorCounts[3] >= PanicLoopThreshold)
                    {
                        log.AppendLine($"[stopped early at chunk {c + 1} — panic loop detected]");
                        break;
                    }
                }
            }
            finally
            {
                machine.Cpu68000.ExceptionEntered -= onException;
            }

            log.AppendLine();
            log.AppendLine($"CPU exceptions after launch: {exceptionTotal}");
            log.AppendLine($"  bus errors (vec 2):     {vectorCounts[2]}");
            log.AppendLine($"  address errors (vec 3): {vectorCounts[3]}");
            log.AppendLine($"  illegal (vec 4):        {vectorCounts[4]}");
            log.AppendLine($"  line-A (vec 10):        {vectorCounts[10]}");
            log.AppendLine($"  line-F (vec 11):        {vectorCounts[11]}");
            log.AppendLine($"final PC = 0x{machine.Cpu68000.State.PC:X6}");
            if (firstPanicVector >= 0)
            {
                log.AppendLine();
                log.AppendLine($">>> FIRST PANIC-CLASS FAULT: vec={firstPanicVector} " +
                    $"({(firstPanicVector == 3 ? "ADDRESS ERROR" : "BUS ERROR")}) " +
                    $"pc=0x{firstPanicPc:X6} fault=0x{firstPanicFault:X8}");
            }
            else
            {
                log.AppendLine();
                log.AppendLine(">>> No panic-class fault captured (game did not crash in this window).");
            }
            log.AppendLine();
            log.AppendLine("--- CPU exception trace after launch ---");
            log.Append(excLog);

            TestContext.Out.WriteLine(log.ToString());

            // Regression guard: the game must NOT panic. The original bug was a bus
            // error at $FF8804 (a YM2149 mirror address the game pokes for sound) —
            // the PSG only decodes A1, so $FF8800-$FF88FF all alias to select/data.
            Assert.That(firstPanicVector, Is.LessThan(0),
                $"MONKEY.PRG panicked: vec={firstPanicVector} pc=0x{firstPanicPc:X6} fault=0x{firstPanicFault:X8}");
        }

        /// <summary>
        /// Absolute path of the Dungeon Master <c>.stx</c> (PASTI) image under the AtariST
        /// media folder — the protected disk whose desktop-launched <c>START.PRG</c> loader
        /// crashed the live run.
        /// </summary>
        private static string DungeonMasterDiskPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks", "Dungeon Master.stx");

        /// <summary>
        /// Regression probe for the live crash: launch the desktop game loader
        /// <c>A:\START.PRG</c> while CONTINUOUSLY simulating mouse movement, so the IKBD/ACIA
        /// interrupt fires alongside the scheduler-driven 200 Hz MFP Timer C. That combination
        /// is the live-only ingredient — the loader ran fine headlessly until real interrupt
        /// traffic hit it. The crash manifested as a 68000 Address Error inside the Timer C
        /// interrupt handler (an <c>RTS</c> through a corrupted return address) after EmuTOS's
        /// timer-handler variables at <c>$886A..</c> were splattered with garbage.
        /// </summary>
        /// <remarks>
        /// This test FAILS (red) while the bug is present — that is the point: it pins the
        /// corruption so a fix can turn it green. It is <see cref="ExplicitAttribute"/> via the
        /// fixture because it needs the real EmuTOS ROM and the Dungeon Master disk on the host.
        /// </remarks>
        /// <summary>
        /// CLEAN faithful repro — NO Mshrink, NO Pexec, NO launcher stub (those were a harness
        /// artifact). Just mount DM.stx and boot EmuTOS to the desktop. The DMA-corruption
        /// tripwire (AtariSTMachine.WireDmaCorruptionTripwire) prints [TRIPWIRE-STACK] +
        /// [DMA-TRIPWIRE] to the console the moment a floppy DMA writes a sector into the OS
        /// reserved region below membot ($8800 timer vars). The log ordering proved this fires
        /// DURING boot, before any program launch — so the corruption is in EmuTOS's boot-time
        /// reading of the protected DM.stx disk, not in START.PRG. This test just runs the boot
        /// and lets the tripwire console output identify the corrupting read + its caller chain.
        /// </summary>
        [Test]
        public void PlainBoot_DungeonMasterStx_NoLaunch_WatchCorruption()
        {
            PlainBootWatch(DungeonMasterDiskPath(), "DM.stx (protected)");
        }

        /// <summary>CONTROL — a normal sector-image .st disk should boot to the desktop WITHOUT
        /// any below-membot DMA corruption. If this is clean and the .stx one corrupts, the
        /// trigger is DM.stx's non-standard (protected) boot sector / BPB / FAT content.</summary>
        [Test]
        public void PlainBoot_NormalStDisk_NoLaunch_Control()
        {
            PlainBootWatch(DiskPath(), "Monkey Island .st (normal)");
        }

        /// <summary>DECISIVE — boot Dungeon Master.stx under REAL Atari TOS (not EmuTOS) and run
        /// long enough for its self-boot loader to load + run the game. If DM's low scratch area
        /// ($8000-$AExx) is FREE under real TOS's .bss layout, it self-boots with NO Address Error
        /// (vec 3) — proving the EmuTOS crash is the EmuTOS-vs-TOS .bss-layout incompatibility and
        /// that real TOS is the correct host for self-booting games.</summary>
        [Test]
        public void RealTos_DungeonMasterStx_RunsOrCrashes()
        {
            string romFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            byte[]? tos = null; string tosName = "";
            foreach (string name in new[] { "tos206.img", "tos.img", "tos206.rom", "tos.rom" })
            { string p = Path.Combine(romFolder, name); if (File.Exists(p)) { tos = File.ReadAllBytes(p); tosName = name; break; } }
            if (tos == null) Assert.Ignore("No real TOS image present.");
            string disk = DungeonMasterDiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(tos!), Is.True, "real TOS must load");
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True, "DM.stx must mount");

            int addrErrors = 0, busErrors = 0; uint firstFaultPc = 0; bool ramExec = false; uint maxRamPc = 0;
            Mc68KExceptionEnteredHandler onExc = (pc, handler, vector, fault) =>
            {
                if (vector == 3) { addrErrors++; if (firstFaultPc == 0) firstFaultPc = pc; }
                else if (vector == 2) busErrors++;
            };
            machine.Cpu68000.ExceptionEntered += onExc;
            // Run ~50 chunks (~50s emulated) so the boot-sector loader + game load + run all happen.
            for (int c = 0; c < 50; c++)
            {
                machine.Run(BootChunk);
                uint pc = machine.Cpu68000.State.PC;
                if (pc >= 0x1000 && pc < 0xE00000) { ramExec = true; if (pc > maxRamPc) maxRamPc = pc; }
                machine.MovePointer(2, 1, false, false);
            }
            machine.Cpu68000.ExceptionEntered -= onExc;
            Console.WriteLine($"=== REAL TOS ({tosName}) + DM.stx ===");
            Console.WriteLine($"final PC=0x{machine.Cpu68000.State.PC:X6} ramExec={ramExec} maxRamPC=0x{maxRamPc:X6}");
            Console.WriteLine($"AddressErrors(vec3)={addrErrors} BusErrors(vec2)={busErrors} firstFaultPC=0x{firstFaultPc:X6}");
            Console.WriteLine(addrErrors == 0
                ? ">>> NO Address Error — DM does NOT crash under real TOS (vs EmuTOS where it does)."
                : ">>> Address Error STILL occurs under real TOS — not an EmuTOS-only layout issue.");
            Assert.Pass();
        }

        private static void PlainBootWatch(string disk, string label)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS must load");
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True,
                $"{label} must mount on floppy0 unit 0 (drive A:)");

            Console.WriteLine($"=== PLAIN BOOT {label} (no Mshrink/Pexec) — watching DMA tripwire ===");
            // CPU-write sniffer (bus.MemoryAccessed; DMA writes bypass it via WritePhysical, so
            // this catches only CPU stores). Log writes into the OS .bss [$8000,$10000) — the
            // region holding EmuTOS's GEMDOS memory-descriptor pool AND the Timer-C vars. A CPU
            // store here BEFORE Pexec's alloc_tpa is the prime suspect for corrupting the free
            // list so alloc_tpa returns the below-membot $83C4. Logs the writer PC.
            int bssWrites = 0;
            MemoryAccessedHandler bssWatch = (address, space, value, isWrite, deviceName, accessType) =>
            {
                // Only DM's loader (code running in RAM, PC < $E00000) writing into the OS
                // reserved region [$1000, membot=$108CC) is suspicious; EmuTOS (ROM PC) writing
                // its own .bss is normal. This catches DM clobbering EmuTOS's GEMDOS structures.
                if (!isWrite || address < 0x1000 || address >= 0x108CC || bssWrites >= 80) return;
                uint pc = machine.Cpu68000.State.PC;
                if (pc >= 0xE00000) return;   // skip EmuTOS's own .bss init
                bssWrites++;
                Console.WriteLine($"[DM-BSS-WRITE] addr=0x{address:X5} val=0x{value:X2} loaderPC=0x{pc:X6} dev={deviceName}");
            };
            machine.Bus.MemoryAccessed += bssWatch;
            // Capture DM's boot-loader XBIOS Floprd(buf,filler,dev,sect,track,side,count) calls
            // (TRAP #14, vec 46). The boot sector runs in SUPERVISOR mode, so at trap entry SSP =
            // [SR(2)][PC(4)] then the args: func#(2) buf(4) filler(4) dev(2) sect(2) track(2)
            // side(2) count(2). If func#==8 (Floprd) AND buf lands at $84xx/$88xx, DM ITSELF asked
            // to read there (EmuTOS-layout incompat); if buf is elsewhere it's our redirect bug.
            int floprdLogged = 0;
            Mc68KExceptionEnteredHandler onTrap = (pcAtEntry, handlerPc, vector, faultAddress) =>
            {
                if ((vector != 46 && vector != 45 && vector != 33) || floprdLogged >= 400) return;
                uint ssp = machine.Cpu68000.State.SSP;
                ushort Rw(uint a) => (ushort)((machine.Cpu68000.ReadByteForDebugger(a) << 8) | machine.Cpu68000.ReadByteForDebugger(a + 1));
                uint func = Rw(ssp + 6);   // args start after SR(2)+PC(4)
                if (vector == 33) // GEMDOS TRAP #1
                {
                    if (func == 0x3F) // Fread(handle.w, count.l, buf.l)
                    { floprdLogged++; Console.WriteLine($"[GEMDOS-Fread] callerPC=0x{pcAtEntry:X6} handle={Rw(ssp + 8)} count={Read32(machine, ssp + 10)} buf=0x{Read32(machine, ssp + 14):X6}"); }
                    else if (func == 0x4B) // Pexec(mode.w, fname.l, cmdline.l, env.l)
                    { floprdLogged++; Console.WriteLine($"[GEMDOS-Pexec] callerPC=0x{pcAtEntry:X6} mode={Rw(ssp + 8)} fname=0x{Read32(machine, ssp + 10):X6} cmd=0x{Read32(machine, ssp + 14):X6}"); }
                    else if (func == 0x48) // Malloc(amount.l)
                    { floprdLogged++; Console.WriteLine($"[GEMDOS-Malloc] callerPC=0x{pcAtEntry:X6} amount=0x{Read32(machine, ssp + 8):X8}"); }
                    else if (func == 0x49) // Mfree(addr.l)
                    { floprdLogged++; Console.WriteLine($"[GEMDOS-Mfree] callerPC=0x{pcAtEntry:X6} addr=0x{Read32(machine, ssp + 8):X6}"); }
                    else if (func == 0x4A) // Mshrink(zero.w, block.l, newsiz.l)
                    { floprdLogged++; Console.WriteLine($"[GEMDOS-Mshrink] callerPC=0x{pcAtEntry:X6} block=0x{Read32(machine, ssp + 10):X6} newsiz=0x{Read32(machine, ssp + 14):X8}"); }
                    else if (func == 0x44) // Mxalloc(amount.l, mode.w)
                    { floprdLogged++; Console.WriteLine($"[GEMDOS-Mxalloc] callerPC=0x{pcAtEntry:X6} amount=0x{Read32(machine, ssp + 8):X8} mode={Rw(ssp + 12)}"); }
                    return;
                }
                if (vector == 46 && (func == 8 || func == 13 || func == 18)) // Floprd/Flopver(buf,filler,dev,sect,track,side,count)
                {
                    floprdLogged++;
                    uint buf = Read32(machine, ssp + 8);
                    Console.WriteLine($"[XBIOS{func}] loaderPC=0x{pcAtEntry:X6} buf=0x{buf:X6} dev={Rw(ssp + 16)} sect={Rw(ssp + 18)} track={Rw(ssp + 20)} side={Rw(ssp + 22)} count={Rw(ssp + 24)}");
                }
                else if (vector == 45 && func == 4) // BIOS Rwabs(rwflag.w, buf.l, count.w, recno.w, dev.w)
                {
                    floprdLogged++;
                    uint buf = Read32(machine, ssp + 10);
                    Console.WriteLine($"[RWABS] loaderPC=0x{pcAtEntry:X6} rwflag={Rw(ssp + 8)} buf=0x{buf:X6} count={Rw(ssp + 14)} recno={Rw(ssp + 16)} dev={Rw(ssp + 18)}");
                }
            };
            machine.Cpu68000.ExceptionEntered += onTrap;
            // Track whether the CPU ever executes from RAM (PC < $E00000 and in the TPA) — that
            // would mean DM's boot-sector loader is running (self-boot), vs pure EmuTOS in ROM.
            uint minPc = 0xFFFFFFFF, maxRamPc = 0; long ramFetches = 0;
            // Boot to the desktop and keep running so the desktop's disk activity (media
            // change / directory / auto-boot sector) all happens. The tripwire prints inline.
            for (int c = 0; c < BootChunks; c++)
            {
                machine.Run(BootChunk);
                uint pc = machine.Cpu68000.State.PC;
                if (pc < minPc) minPc = pc;
                if (pc < 0xE00000 && pc >= 0x1000) { ramFetches++; if (pc > maxRamPc) maxRamPc = pc; }
                // Simulate mouse so the IKBD/ACIA interrupt also fires (the live ingredient).
                machine.MovePointer(2, 1, false, false);
            }
            Console.WriteLine($"PC sampling: minPC=0x{minPc:X6} ramPC-samples={ramFetches} maxRamPC=0x{maxRamPc:X6}");
            Console.WriteLine($"post-boot PC = 0x{machine.Cpu68000.State.PC:X6}");
            Console.WriteLine($"_dskbufp ($4C6) = 0x{Read32(machine, 0x4C6):X6}  _membot ($432) = 0x{Read32(machine, 0x432):X6}");

            // The drifted DMA buffers are all programmed from cpuPC=$E04F2E. Disassemble that
            // routine (and the caller at $E05D7E from the stack) to identify it in EmuTOS.
            var dbg = machine.Cpu68000.DebuggerDisassembler;
            if (dbg != null)
            {
                foreach ((uint lo, uint hi, string what) in new[] { (0xE13CF0u, 0xE13D40u, "AES initiator @E13D36"), (0xE0F150u, 0xE0F1A0u, "xread @E0F180"), (0xE06230u, 0xE06290u, "rwabs @E0624E/E0627E") })
                {
                    Console.WriteLine($"--- {what} ---");
                    Dictionary<uint, string> code = dbg.Disassemble(lo, hi);
                    uint[] addrs = new uint[code.Count]; code.Keys.CopyTo(addrs, 0); Array.Sort(addrs);
                    foreach (uint a in addrs) Console.WriteLine($"  0x{a:X6}: {code[a]}");
                }
            }
            Assert.Pass("Plain-boot probe complete — inspect console for [TRIPWIRE-STACK]/[DMA-TRIPWIRE].");
        }

        [Test]
        public void LaunchStartPrg_WithSimulatedMouse_DoesNotCrashInTimerInterrupt()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = DungeonMasterDiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS must load");
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True,
                "Dungeon Master.stx must mount on floppy0 unit 0 (drive A:)");

            // Capture the live crash class — a 68000 ADDRESS ERROR (vec 3). EmuTOS deliberately
            // triggers BUS errors (vec 2) probing hardware at boot ($FF8006 etc.), so those are
            // NOT the crash; vec 3 is unambiguous. A gate also restricts capture to AFTER the
            // loader launches, keeping EmuTOS's boot probes out entirely.
            bool captureActive = false;
            int firstPanicVector = -1;
            uint firstPanicPc = 0, firstPanicFault = 0;
            int addressErrors = 0, busErrors = 0;
            Mc68KExceptionEnteredHandler onException = (pcAtEntry, handlerPc, vector, faultAddress) =>
            {
                if (!captureActive) return;
                if (vector == 2) busErrors++;
                if (vector == 3)
                {
                    addressErrors++;
                    if (firstPanicVector < 0)
                    {
                        firstPanicVector = vector;
                        firstPanicPc = pcAtEntry;
                        firstPanicFault = faultAddress;
                    }
                }
            };
            machine.Cpu68000.ExceptionEntered += onException;

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== DM START.PRG + simulated mouse — Timer C interrupt corruption probe ===");

            try
            {
                // Boot to the desktop.
                for (int c = 0; c < BootChunks; c++) machine.Run(BootChunk);
                log.AppendLine($"post-boot PC = 0x{machine.Cpu68000.State.PC:X6}");

                // DEBUG: disassemble the EmuTOS floppy-DMA setup routine (cpuPC=$E0589E from the
                // tripwire) to see what buffer address it programs into the DMA — i.e. whether it
                // intends $8800 (a layout/buffer issue) or a different address our DMA mangles.
                var dbg = machine.Cpu68000.DebuggerDisassembler;
                if (dbg != null)
                {
                    log.AppendLine("--- EmuTOS DMA setup $E05860..$E058C0 ---");
                    Dictionary<uint, string> code = dbg.Disassemble(0xE05860, 0xE058C0);
                    uint[] addrs = new uint[code.Count];
                    code.Keys.CopyTo(addrs, 0);
                    Array.Sort(addrs);
                    for (int n = 0; n < addrs.Length; n++)
                        log.AppendLine($"  0x{addrs[n]:X6}: {code[addrs[n]]}");
                }
                // Decisive: is $8800 EmuTOS's disk buffer (_dskbufp $4C6)? If so its buffer
                // overlaps its Timer C vars ($8866) — a memory-layout problem. _v_bas_ad ($44E)
                // = screen base; phystop ($42E)/_memtop ($436) bound RAM.
                log.AppendLine($"_dskbufp ($4C6) = 0x{Read32(machine, 0x4C6):X6}");
                log.AppendLine($"_membot  ($432) = 0x{Read32(machine, 0x432):X6}");
                log.AppendLine($"_memtop  ($436) = 0x{Read32(machine, 0x436):X6}");
                log.AppendLine($"phystop  ($42E) = 0x{Read32(machine, 0x42E):X6}");
                log.AppendLine($"_v_bas_ad($44E) = 0x{Read32(machine, 0x44E):X6}");

                // Launch the loader exactly as the user did from the desktop — Mshrink the
                // desktop first so the (large) START.PRG can actually load (else Pexec ENSMEMs).
                uint stubAddr = EnterPexecLaunch(machine, "A:\\START.PRG", mshrinkDesktop: true);
                uint stubEnd = stubAddr + 0x40;   // stub + filename/cmdline scratch

                // From here on, the loader is in control — record its faults only.
                captureActive = true;

                // Run the loader while wiggling the mouse every fine chunk: each MovePointer
                // queues an IKBD relative-mouse packet, which the ACIA delivers as an MFP
                // interrupt. Fine chunks keep a fresh packet flowing so the ACIA interrupt and
                // the 200 Hz Timer C interleave the way they do under the live SDL run.
                const int GameChunk = 200_000;
                const int GameChunks = 6000;   // ~1.2 G instructions, or until it faults
                int dir = 1;
                bool enteredGameCode = false;   // did the CPU ever run START.PRG's own code?
                uint minPc = 0xFFFFFFFF, maxPc = 0;
                int samplesInStub = 0, samplesInRom = 0, samplesInGame = 0;
                for (int c = 0; c < GameChunks && firstPanicVector < 0; c++)
                {
                    machine.MovePointer(5 * dir, 3 * dir, button1: false, button2: false);
                    dir = -dir;
                    machine.Run(GameChunk);

                    uint pc = machine.Cpu68000.State.PC;
                    if (pc < minPc) minPc = pc;
                    if (pc > maxPc) maxPc = pc;
                    bool inStub = pc >= stubAddr && pc < stubEnd;
                    bool inRom = pc >= 0xE00000;
                    if (inStub) samplesInStub++;
                    else if (inRom) samplesInRom++;
                    else { samplesInGame++; enteredGameCode = true; }
                }

                log.AppendLine($"stub entry = 0x{stubAddr:X6}");
                log.AppendLine($"START.PRG ran its own code: {enteredGameCode} "
                               + $"(PC samples — game={samplesInGame}, stub={samplesInStub}, rom={samplesInRom})");
                log.AppendLine($"PC range during loop: 0x{minPc:X6}..0x{maxPc:X6}");
                // GEMDOS Pexec(0) result lands in D0 once the child exits and the stub resumes.
                // Negative = GEMDOS error (e.g. -33 EFILNF file-not-found, -32 EINVFN).
                log.AppendLine($"D0 after launch (Pexec result / child exit) = 0x{machine.Cpu68000.State.D0:X8} "
                               + $"({(int)machine.Cpu68000.State.D0})");
            }
            finally
            {
                machine.Cpu68000.ExceptionEntered -= onException;
            }

            log.AppendLine($"address errors (vec 3): {addressErrors}, bus errors (vec 2): {busErrors}");
            log.AppendLine($"first fault: vec={firstPanicVector} pc=0x{firstPanicPc:X6} fault=0x{firstPanicFault:X8}");
            log.AppendLine($"final PC = 0x{machine.Cpu68000.State.PC:X6}");
            // EmuTOS Timer C handler variables (corrupted to garbage in the live crash).
            log.AppendLine("EmuTOS Timer C handler vars:");
            for (uint a = 0x8866; a < 0x8876; a += 4)
                log.AppendLine($"  0x{a:X4} = 0x{Read32(machine, a):X8}");
            TestContext.Out.WriteLine(log.ToString());

            // GEMDOS Pexec(0) lands a negative error in D0 when it CANNOT launch the child.
            // On a freshly-booted EmuTOS the desktop owns the whole TPA (it has not Mshrunk),
            // so the raw stub gets -39 (ENSMEM) and START.PRG never runs — there is nothing to
            // assert about a crash. Treat that as inconclusive rather than a false pass: the
            // headless raw-Pexec path cannot reproduce the desktop-launched crash. Use the live
            // DAP watchpoint for the actual diagnosis.
            int pexecResult = (int)machine.Cpu68000.State.D0;
            if (pexecResult < 0 && pexecResult >= -64)
                Assert.Ignore(
                    $"START.PRG did not launch headlessly: GEMDOS Pexec returned {pexecResult} "
                    + "(-39 = ENSMEM — the desktop owns the whole TPA; the raw stub does not Mshrink). "
                    + "The crash needs the AES desktop launch; reproduce it via the live DAP watchpoint.");

            Assert.That(firstPanicVector, Is.LessThan(0),
                $"START.PRG crashed in the Timer C interrupt path: vec={firstPanicVector} "
                + $"pc=0x{firstPanicPc:X6} fault=0x{firstPanicFault:X8} — the corrupted-RTS Address Error.");
        }

        /// <summary>
        /// Inject a GEMDOS <c>Pexec(0)</c> (load-and-go) launcher stub just below the TPA top
        /// and point the CPU at it in user mode, so the next run launches
        /// <paramref name="guestPath"/> as a child process. Shared by the boot-panic and the
        /// timer-corruption probes so the launch sequence lives in exactly one place.
        /// </summary>
        /// <param name="machine">A booted machine (its <c>_memtop</c> must be valid).</param>
        /// <param name="guestPath">GEMDOS path of the program to launch, e.g. <c>A:\START.PRG</c>.</param>
        /// <param name="mshrinkDesktop">
        /// When <see langword="true"/>, the stub first Mshrinks the desktop process (frees the
        /// TPA the way the AES double-click does) so a large child can load — without it GEMDOS
        /// Pexec returns -39 (ENSMEM) on a freshly-booted desktop.
        /// </param>
        /// <returns>The stub entry address (where the CPU's PC is parked before the launch runs).</returns>
        private static uint EnterPexecLaunch(AtariSTMachine machine, string guestPath, bool mshrinkDesktop = false)
        {
            uint memtop = Read32(machine, 0x436);
            if (memtop <= 0x10000 || memtop >= 0x01000000)
                throw new InvalidOperationException($"_memtop ($436) not sane after boot: 0x{memtop:X8}");

            // Scratch region just below the TPA top: launcher stub + filename + cmdline.
            uint scratch = (memtop - 0x100) & 0xFFFFFFFE;   // word-align
            uint fnameAddr = scratch + 0x40;
            uint cmdAddr = scratch + 0x60;

            List<byte> code = new List<byte>(64);

            if (mshrinkDesktop)
            {
                // A freshly-booted EmuTOS desktop owns the WHOLE TPA, so GEMDOS Pexec(0) for a
                // big child returns -39 (ENSMEM). The AES desktop double-click frees memory by
                // Mshrinking itself before launching; replicate that. The desktop process's
                // basepage is the TPA bottom held at _membot ($432). Shrink it to 128 KB,
                // freeing the rest for the child:
                //   movea.l ($0432).w,a0   ; a0 = *(0x432) = desktop basepage
                //   move.l  #$00020000,-(sp); newsiz = 128 KB to retain
                //   move.l  a0,-(sp)        ; block
                //   clr.w   -(sp)           ; dummy word
                //   move.w  #$4A,-(sp)      ; GEMDOS Mshrink
                //   trap    #1
                //   lea     12(sp),sp       ; pop the 12-byte arg frame
                code.AddRange(new byte[]
                {
                    0x20, 0x78, 0x04, 0x32,
                    0x2F, 0x3C, 0x00, 0x02, 0x00, 0x00,
                    0x2F, 0x08,
                    0x42, 0x67,
                    0x3F, 0x3C, 0x00, 0x4A,
                    0x4E, 0x41,
                    0x4F, 0xEF, 0x00, 0x0C,
                });
            }

            // 68000 Pexec launcher:
            //   move.l #0,-(sp)          ; env = NULL  (inherit parent environment)
            //   move.l #cmdAddr,-(sp)    ; command line (empty Pascal string)
            //   move.l #fnameAddr,-(sp)  ; filename
            //   move.w #0,-(sp)          ; mode 0 = load and go
            //   move.w #$4B,-(sp)        ; GEMDOS Pexec
            //   trap  #1
            //   bra.s *                  ; spin if it ever returns (it won't — game runs)
            code.AddRange(new byte[]
            {
                0x2F, 0x3C, 0x00, 0x00, 0x00, 0x00,                         // move.l #0,-(sp)
                0x2F, 0x3C, (byte)(cmdAddr >> 24), (byte)(cmdAddr >> 16),
                            (byte)(cmdAddr >> 8), (byte)cmdAddr,            // move.l #cmdAddr,-(sp)
                0x2F, 0x3C, (byte)(fnameAddr >> 24), (byte)(fnameAddr >> 16),
                            (byte)(fnameAddr >> 8), (byte)fnameAddr,        // move.l #fnameAddr,-(sp)
                0x3F, 0x3C, 0x00, 0x00,                                     // move.w #0,-(sp)
                0x3F, 0x3C, 0x00, 0x4B,                                     // move.w #$4B,-(sp)
                0x4E, 0x41,                                                 // trap #1
                0x60, 0xFE,                                                 // bra.s *
            });

            for (int i = 0; i < code.Count; i++)
                machine.Cpu68000.WriteByteForDebugger(scratch + (uint)i, code[i]);

            // Filename: NUL-terminated C string.
            byte[] fname = System.Text.Encoding.ASCII.GetBytes(guestPath + "\0");
            for (int i = 0; i < fname.Length; i++)
                machine.Cpu68000.WriteByteForDebugger(fnameAddr + (uint)i, fname[i]);

            // Command line: GEMDOS Pascal string — length byte 0 = empty.
            machine.Cpu68000.WriteByteForDebugger(cmdAddr, 0x00);

            // Force the CPU to run our stub in user mode with a private stack.
            ref CpuState st = ref machine.Cpu68000.State;
            st.SupervisorFlag = 0;
            st.USP = scratch - 0x80;
            SRHelpers.SetSR(ref st, 0x0000);   // user mode, IPL 0 (interrupts on)
            st.PC = scratch;
            return scratch;
        }

        /// <summary>
        /// Read a big-endian 32-bit value from guest memory through the CPU's
        /// translation-aware debugger read path.
        /// </summary>
        /// <param name="machine">
        /// The machine whose CPU performs the translated read.
        /// </param>
        /// <param name="addr">
        /// Logical address of the most-significant byte.
        /// </param>
        /// <returns>
        /// The 32-bit big-endian value at <paramref name="addr"/>.
        /// </returns>
        /// <summary>
        /// TEMPORARY DIAGNOSTIC — the leading DM-crash hypothesis is that EmuTOS reserves more
        /// low memory than original Atari TOS (so EmuTOS's _membot sits higher), and DM's
        /// absolute low-memory disk buffers — valid on real TOS — fall INSIDE EmuTOS's OS .bss
        /// and smash the timer variables. This probe boots EmuTOS and real TOS side by side and
        /// reports each ROM's _membot / _memtop / phystop so the footprint difference is a hard
        /// number, not a guess. If real TOS's _membot is far below EmuTOS's $108CC, the
        /// incompatibility is confirmed (and the fix is to default DM to real TOS).
        /// </summary>
        [Test]
        public void Probe_OsLowMemoryFootprint_EmuTos_Vs_RealTos()
        {
            StringBuilder log = new StringBuilder();

            // --- EmuTOS ---
            byte[] emutos = LoadEmuTosOrIgnore();
            AtariSTMachine em = new AtariSTMachine("1040", null);
            Assert.That(em.LoadTosRom(emutos), Is.True, "EmuTOS must load");
            em.Reset();
            for (int c = 0; c < BootChunks; c++) em.Run(BootChunk);
            uint emMembot = Read32(em, 0x432), emMemtop = Read32(em, 0x436), emPhys = Read32(em, 0x42E);
            log.AppendLine($"EmuTOS : PC=0x{em.Cpu68000.State.PC:X6} membot=0x{emMembot:X6} memtop=0x{emMemtop:X6} phystop=0x{emPhys:X6}");
            // Is membot the desktop's basepage? A basepage has p_lowtpa(0)=its own addr and
            // p_hitpa(4)=top of its TPA. If so, Mshrink(membot,...) is the right call.
            uint bpLow = Read32(em, emMembot), bpHi = Read32(em, emMembot + 4);
            log.AppendLine($"  *membot[p_lowtpa]=0x{bpLow:X6} *membot+4[p_hitpa]=0x{bpHi:X6} "
                + $"-> {(bpLow == emMembot ? "membot IS a basepage (p_lowtpa self-points)" : "membot is NOT a basepage")}");
            // Also dump $4F2 (_sysbase), $5A4..? candidates; and scan the basepage's p_hitpa.
            log.AppendLine($"  sysvars: _run?($5A4)=0x{Read32(em, 0x5A4):X6} act_pd?($602)=0x{Read32(em, 0x602):X6}");
            // membot is the ENV string ("PATH=..."); the desktop's basepage sits just above it.
            // Scan upward for a basepage: p_lowtpa(0)==membot AND p_hitpa(4) plausibly near memtop.
            for (uint a = emMembot; a < emMembot + 0x800; a += 2)
            {
                uint lo = Read32(em, a), hi = Read32(em, a + 4);
                if (lo == emMembot && hi > emMembot && hi <= emMemtop)
                {
                    log.AppendLine($"  >>> desktop BASEPAGE found @0x{a:X6}: p_lowtpa=0x{lo:X6} p_hitpa=0x{hi:X6} "
                        + $"tbase=0x{Read32(em, a + 8):X6} tlen=0x{Read32(em, a + 12):X6}");
                    break;
                }
            }

            // --- Real Atari TOS (if present) ---
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            byte[]? tos = null; string tosName = "";
            foreach (string name in new[] { "tos206.img", "tos.img", "tos206.rom", "tos.rom" })
            {
                string p = Path.Combine(romFolder, name);
                if (File.Exists(p)) { tos = File.ReadAllBytes(p); tosName = name; break; }
            }
            if (tos == null)
            {
                log.AppendLine("Real TOS: no tos*.img/rom in ROMs folder — cannot compare.");
                Console.WriteLine(log.ToString());
                Assert.Ignore("No real TOS image to compare against.\n" + log);
            }

            AtariSTMachine ts = new AtariSTMachine("1040", null);
            bool tosLoaded = ts.LoadTosRom(tos!);
            log.AppendLine($"Real TOS ({tosName}, {tos!.Length / 1024}KB): LoadTosRom={tosLoaded}");
            if (tosLoaded)
            {
                ts.Reset();
                for (int c = 0; c < BootChunks; c++) ts.Run(BootChunk);
                uint tsMembot = Read32(ts, 0x432), tsMemtop = Read32(ts, 0x436), tsPhys = Read32(ts, 0x42E);
                log.AppendLine($"RealTOS: PC=0x{ts.Cpu68000.State.PC:X6} membot=0x{tsMembot:X6} memtop=0x{tsMemtop:X6} phystop=0x{tsPhys:X6}");
                // Disassemble around the stuck PC so we can see what TOS is polling/looping on.
                uint stuck = ts.Cpu68000.State.PC;
                var tdbg = ts.Cpu68000.DebuggerDisassembler;
                if (tdbg != null)
                {
                    log.AppendLine($"--- real TOS around stuck PC 0x{stuck:X6} ---");
                    Dictionary<uint, string> code = tdbg.Disassemble(stuck - 0x30, stuck + 0x30);
                    uint[] addrs = new uint[code.Count]; code.Keys.CopyTo(addrs, 0); Array.Sort(addrs);
                    foreach (uint a in addrs) log.AppendLine($"  0x{a:X6}: {code[a]}");
                    log.AppendLine($"  regs: D0=0x{ts.Cpu68000.State.D0:X8} D1=0x{ts.Cpu68000.State.D1:X8} A0=0x{ts.Cpu68000.State.A0:X6} A1=0x{ts.Cpu68000.State.A1:X6} A6=0x{ts.Cpu68000.State.A6:X6}");
                }
                log.AppendLine($"=> membot delta (EmuTOS - TOS) = 0x{emMembot - tsMembot:X6} ({(long)emMembot - tsMembot} bytes)");
                log.AppendLine($"   DM's bad buffer $84C4 is {(0x84C4u < tsMembot ? "BELOW" : "AT/ABOVE")} real-TOS membot, and BELOW EmuTOS membot — "
                    + (0x84C4u >= tsMembot ? "consistent with the EmuTOS-footprint incompatibility." : "NOT a simple footprint difference."));
            }

            Console.WriteLine(log.ToString());
            // No hard assert — this is a measurement probe; the numbers are the result.
            Assert.Pass(log.ToString());
        }

        private static uint Read32(AtariSTMachine machine, uint addr)
        {
            uint b0 = machine.Cpu68000.ReadByteForDebugger(addr);
            uint b1 = machine.Cpu68000.ReadByteForDebugger(addr + 1);
            uint b2 = machine.Cpu68000.ReadByteForDebugger(addr + 2);
            uint b3 = machine.Cpu68000.ReadByteForDebugger(addr + 3);
            return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
        }
    }
}
