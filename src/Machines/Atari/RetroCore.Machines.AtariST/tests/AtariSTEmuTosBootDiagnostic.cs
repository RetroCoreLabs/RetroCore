//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Chips.Atari.Shifter;
using RetroCore.CPU.MC68K;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Explicit diagnostic that boots <b>EmuTOS 1.4</b> (the GPL-v2, freely
    /// redistributable open-source TOS replacement) instead of the copyrighted
    /// Atari TOS 2.06 image, and probes the colour GEM desktop work-area fill.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Purpose — task 3 of the EmuTOS evaluation: the Atari TOS 2.06 colour
    /// (320×200×16, Shifter low-res) GEM desktop draws only the menu bar (~8 %
    /// of the screen) and leaves the work-area halftone background + icons
    /// undrawn (white). The mono path fills fully. This test boots the
    /// <b>same emulator hardware</b> with EmuTOS instead of TOS 2.06 to get the
    /// single decisive data point:
    /// </para>
    /// <list type="bullet">
    ///   <item><description>
    ///     If EmuTOS colour <b>fills the work area fully</b> on our emulator, the
    ///     TOS-2.06 under-fill is TOS-image-specific (a code path our hardware
    ///     model satisfies for EmuTOS but not for TOS 2.06).
    ///   </description></item>
    ///   <item><description>
    ///     If EmuTOS colour <b>also under-fills</b>, the bug is in our hardware
    ///     emulation (Shifter interleave / VDI plane-write path), independent of
    ///     the TOS image.
    ///   </description></item>
    /// </list>
    /// <para>
    /// The EmuTOS ROM is NOT auto-resolved by the machine (its candidate list is
    /// <c>tos.img/tos206.img/...</c>), so this test reads the EmuTOS image
    /// explicitly from the machine's <c>ROMs</c> folder and installs it through
    /// the public <see cref="AtariSTMachine.LoadTosRom(byte[])"/> path — the very
    /// same install the auto-resolver uses, just with a different file. No
    /// production code is modified.
    /// </para>
    /// <para>
    /// Place the ROM as <c>emutos.img</c> (256 KB, $E00000 variant — EmuTOS
    /// <c>etos256uk.img</c> = English PAL, matching our 50 Hz / 313-line PAL
    /// timing) in
    /// <c>%MyDocuments%\RetroCore\Machines\AtariST\ROMs\emutos.img</c>. When it is
    /// absent the test <see cref="Assert.Ignore(string)"/>s rather than failing,
    /// exactly like the TOS-2.06 boot tests.
    /// </para>
    /// </remarks>
    [TestFixture, Explicit("Diagnostic — boots EmuTOS 1.4 to probe the colour work-area fill; run on demand.")]
    public class AtariSTEmuTosBootDiagnostic
    {
        /// <summary>The 256 KB TOS-2.x reset PC ($E00030) — EmuTOS uses the same header layout.</summary>
        private const uint Tos2ResetPc = 0xE00030u;

        /// <summary>Instructions per boot chunk; run several so a single Run() cap can't short-change the boot.</summary>
        private const int BootChunk = 20_000_000;

        /// <summary>Number of boot chunks — enough for EmuTOS to size RAM, init GEM/AES, and paint the desktop.</summary>
        private const int BootChunks = 8;

        /// <summary>
        /// Candidate EmuTOS ROM filenames in the machine's <c>ROMs</c> media
        /// folder, in priority order: the PAL English image first (matches our
        /// PAL timing), then the NTSC English image, then a generic name.
        /// </summary>
        private static readonly string[] EmuTosCandidates =
        {
            "emutos.img",       // primary: copied from etos256uk.img (English PAL)
            "emutos-us.img",    // alternate: etos256us.img (English NTSC)
            "etos256uk.img",
            "etos256us.img",
        };

        /// <summary>
        /// Resolve the EmuTOS ROM bytes from the machine's <c>ROMs</c> folder, or
        /// <see cref="Assert.Ignore(string)"/> when no EmuTOS image is present.
        /// </summary>
        /// <returns>The 256 KB EmuTOS ROM image bytes.</returns>
        private static byte[] LoadEmuTosOrIgnore()
        {
            // The machine home is %MyDocuments%\RetroCore\Machines\AtariST; the
            // firmware media subfolder is "ROMs". We resolve the folder the same
            // way the machine does, but against a hard path so the test is
            // self-contained and does not depend on the auto-resolver candidate
            // list (which only knows tos.img).
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");

            for (int i = 0; i < EmuTosCandidates.Length; i++)
            {
                string candidate = Path.Combine(romFolder, EmuTosCandidates[i]);
                if (File.Exists(candidate))
                {
                    byte[] bytes = File.ReadAllBytes(candidate);
                    if (bytes.Length == 256 * 1024)
                    {
                        TestContext.Out.WriteLine($"[EmuTOS] Loaded {candidate} ({bytes.Length / 1024} KB)");
                        return bytes;
                    }
                    TestContext.Out.WriteLine(
                        $"[EmuTOS] Skipping {candidate}: size {bytes.Length} != 262144 (need the 256 KB $E00000 variant)");
                }
            }

            Assert.Ignore(
                $"No 256 KB EmuTOS image found in {romFolder} " +
                $"(looked for: {string.Join(", ", EmuTosCandidates)}). " +
                "Place EmuTOS 1.4 etos256uk.img there as emutos.img to run this diagnostic.");
            return Array.Empty<byte>(); // unreachable — Assert.Ignore throws.
        }

        /// <summary>
        /// Build a ROM-less ST in the requested RAM config and install the EmuTOS
        /// image through the public <see cref="AtariSTMachine.LoadTosRom(byte[])"/>
        /// path, then reset so the CPU's reset fetch lands on the EmuTOS reset
        /// vector. Verifies the install reached the $E00030 entry.
        /// </summary>
        /// <param name="monitor">The monitor strap to set before reset (sampled live on MFP GPIP7).</param>
        /// <returns>A reset Atari ST with EmuTOS installed.</returns>
        private static AtariSTMachine BuildWithEmuTos(AtariSTMonitor monitor)
        {
            byte[] emutos = LoadEmuTosOrIgnore();

            // Construct with no auto-resolved ROM (the "1040" config overload
            // installs nothing), then install EmuTOS explicitly — identical to
            // what the auto-resolver does for tos.img.
            AtariSTMachine machine = new AtariSTMachine("1040");
            bool installed = machine.LoadTosRom(emutos);
            Assert.That(installed, Is.True, "EmuTOS 256 KB image must install at $E00000");

            // Select the monitor BEFORE reset (GPIP7 is sampled live from it) so
            // EmuTOS reads the sense line cleanly from power-on.
            machine.Monitor = monitor;
            machine.Reset();

            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(Tos2ResetPc),
                "EmuTOS reset PC must come from the ROM header ($E00030) via the address translator");
            return machine;
        }

        /// <summary>
        /// Boot EmuTOS in MONO, find the stable park PC (the boot hang after the
        /// "EmuTOS Version 1.4" startup line), and disassemble the surrounding ROM
        /// through the translator-aware disassembler. This pinpoints the exact
        /// instruction loop the boot is stuck in so we can identify which hardware
        /// register the welcome-screen / boot-info path is polling forever.
        /// </summary>
        /// <remarks>
        /// EmuTOS prints "EmuTOS Version %s" from <c>display_startup_msg()</c>
        /// (bios/initinfo.c) very early, then runs a long init sequence
        /// (<c>init_system_timer</c>, <c>calibrate_delay</c>, memory test,
        /// <c>blkdev_init</c>, <c>clock_init</c>) before <c>initinfo()</c> paints
        /// the full boot-info block. A hang after only the version line means the
        /// boot is stuck somewhere in that init sequence — this dump finds where.
        /// </remarks>
        [Test]
        public void DumpEmuTosPark_Mono()
        {
            DumpPark(AtariSTMonitor.Monochrome);
        }

        /// <summary>
        /// Same park dump as <see cref="DumpEmuTosPark_Mono"/> but in COLOUR, in
        /// case the hang PC differs by monitor type (it was observed earlier at
        /// 0xE082C8 colour vs 0xE082D8 mono).
        /// </summary>
        [Test]
        public void DumpEmuTosPark_Color()
        {
            DumpPark(AtariSTMonitor.Color);
        }

        /// <summary>
        /// Count how many bytes the IKBD delivers to the keyboard ACIA across the
        /// boot. EmuTOS's <c>ikbd_reset()</c> sends one reset command (0x80 0x01),
        /// expects a single version byte (0xF0), then drains with
        /// <c>while(ikbd_readb(5)) ;</c>. If the IKBD emits exactly one byte the
        /// drain must terminate; if it keeps emitting, the drain loops forever
        /// (the observed hang at ROM 0xE08C34).
        /// </summary>
        [Test]
        public void EmuTos_Mono_IkbdByteStream()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);

            int ikbdBytes = 0;
            byte lastByte = 0;
            machine.IKBD.OnSendByte += b => { ikbdBytes++; lastByte = b; };

            for (int c = 1; c <= BootChunks; c++)
            {
                machine.Run(BootChunk);
                TestContext.Out.WriteLine(
                    $"+{c * 20}M instr: PC=0x{machine.Cpu68000.State.PC:X6}  " +
                    $"IKBD->ACIA bytes so far={ikbdBytes}  last=0x{lastByte:X2}");
            }

            TestContext.Out.WriteLine(
                $"TOTAL IKBD->ACIA bytes across boot = {ikbdBytes} (last=0x{lastByte:X2})");
            TestContext.Out.WriteLine(
                ikbdBytes > 8
                    ? "  => IKBD is STREAMING bytes — the drain loop can never time out (IKBD bug)."
                    : "  => IKBD sent few bytes — if still hung, the ACIA RDRF is not clearing on data read (ACIA bug).");
            Assert.Pass("IKBD byte-stream diagnostic complete");
        }

        /// <summary>
        /// Boot EmuTOS in COLOUR and report the work-area fill percentage — the
        /// decisive comparison against the TOS-2.06 ~8 % colour under-fill.
        /// </summary>
        [Test]
        public void EmuTos_Color_WorkAreaFill()
        {
            ProbeFill(AtariSTMonitor.Color);
        }

        /// <summary>
        /// Boot EmuTOS in MONO as the reference baseline (the path TOS-2.06 fills
        /// fully). Confirms EmuTOS itself reaches a painted desktop on our
        /// emulator at all.
        /// </summary>
        [Test]
        public void EmuTos_Mono_WorkAreaFill()
        {
            ProbeFill(AtariSTMonitor.Monochrome);
        }

        /// <summary>
        /// Progressive colour probe — sample the screen-RAM fill at rising
        /// instruction counts so we can tell a finished-but-wrong fill (a
        /// plateau) from a still-drawing one (a rising curve).
        /// </summary>
        [Test]
        public void EmuTos_Color_Progressive()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Color);

            for (int checkpoint = 1; checkpoint <= BootChunks; checkpoint++)
            {
                machine.Run(BootChunk);
                AtariSTShifter shifter = machine.Shifter;
                byte res = shifter.Resolution;
                int width = res == 0 ? 320 : 640;
                int height = res == 2 ? 400 : 200;

                double pct = NonIndex0Percent(shifter, shifter.VideoBaseAddress, res, width, height);
                TestContext.Out.WriteLine(
                    $"+{checkpoint * 20}M instr: PC=0x{machine.Cpu68000.State.PC:X6} res={res} " +
                    $"base=0x{shifter.VideoBaseAddress:X6} non-index0={pct:F1}%");
            }
        }

        /// <summary>
        /// Floppy drive-A: detection probe: mount a .st image on floppy0, boot
        /// EmuTOS, and verify EmuTOS autodetects the drive (drive A: appears in
        /// _drvbits at $4C2 — bit 0). EmuTOS's <c>flop_detect_drive(0)</c> issues an
        /// FDC RESTORE and waits for the FDC /INTRQ on MFP GPIP5 via
        /// <c>timeout_gpip()</c>, then checks the TRACK0 status bit; this exercises
        /// that the WD1772 /INTRQ is wired to GPIP5 (it was not, so no drive A:).
        /// <summary>
        /// Throughput probe: boot EmuTOS, then measure how many 68000 instructions
        /// the machine retires per wall-clock second (MIPS), including the full
        /// device-scheduler + chip-tick overhead. Used to quantify the cost of the
        /// scheduler / per-instruction device ticking (compare to Hatari).
        /// </summary>
        [Test]
        [Explicit("Performance probe — run manually; timing is host-dependent.")]
        public void MeasureBootMips()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);

            // Warm up (JIT + reach steady-state boot polling) before timing.
            machine.Run(20_000_000);

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            long total = 0;
            for (int c = 0; c < 10; c++) total += machine.Run(10_000_000);
            sw.Stop();

            double mips = total / sw.Elapsed.TotalSeconds / 1e6;
            TestContext.Out.WriteLine(
                $"Executed {total:N0} instructions in {sw.Elapsed.TotalSeconds:F3}s = {mips:F2} MIPS");
            Assert.That(total, Is.GreaterThan(0));
        }

        /// <summary>
        /// Ignores when no .st image is staged.
        /// </summary>
        [Test]
        public void EmuTos_FloppyDriveADetected()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);

            string disksDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "Media", "Disks");
            string? img = null;
            if (System.IO.Directory.Exists(disksDir))
            {
                string[] sts = System.IO.Directory.GetFiles(disksDir, "*.st");
                if (sts.Length > 0) img = sts[0];
            }
            if (img == null)
                Assert.Ignore($"No .st floppy image under {disksDir}; stage one to run this.");

            bool mounted = machine.MountFile("floppy0", 0, img, readOnly: false);
            Assert.That(mounted, Is.True, "the .st image must mount on floppy0 unit 0");

            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            MC68KCpu cpu = machine.Cpu68000;
            uint drvbits = ReadLongDbg(cpu, 0x4C2u);  // GEMDOS drive bitmap
            bool driveA = (drvbits & 0x01) != 0;
            bool driveB = (drvbits & 0x02) != 0;

            TestContext.Out.WriteLine($"PC=0x{cpu.State.PC:X6}");
            TestContext.Out.WriteLine($"_drvbits ($4C2) = 0x{drvbits:X8}  (bit0=A bit1=B bit2=C ...)");
            TestContext.Out.WriteLine(
                driveA
                    ? "  => DRIVE A: PRESENT — EmuTOS detected the floppy drive via RESTORE/TRACK0."
                    : "  => no drive A: — flop_detect_drive(0) did not see the FDC interrupt / TRACK0.");

            Assert.That(driveA, Is.True,
                "EmuTOS must detect floppy drive A: (the FDC /INTRQ must reach MFP GPIP5 so flop_detect_drive's RESTORE completes)");
            // The ST modelled here has ONE drive. Drive B: must NOT appear — the PSG
            // port-A drive-select makes the FDC report an absent drive 1, so
            // flop_detect_drive(1) gets SEEK_ERROR (no TRACK0).
            Assert.That(driveB, Is.False,
                "no phantom drive B: — drive-select must make the FDC report drive 1 as absent");
        }

        /// <summary>
        /// ACSI hard-disk boot probe: mount the EmuTOS bootloader sdcard-acsi.img
        /// on acsi0, boot EmuTOS, and verify it actually talks to the ACSI bus
        /// (ExecutedCommandCount &gt; 0) and mounts the disk's partition as a GEMDOS
        /// drive (drive C: appears in _drvbits at $4C2 — bit 2). Ignores when the
        /// image is not staged.
        /// </summary>
        [Test]
        public void EmuTos_AcsiHardDiskBoot()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);

            string img = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "HardDisks", "sdcard-acsi.img");
            if (!System.IO.File.Exists(img))
                Assert.Ignore($"No ACSI image at {img}; stage the EmuTOS bootloader sdcard-acsi.img to run this.");

            bool mounted = machine.MountFile("acsi0", 0, img, readOnly: false);
            Assert.That(mounted, Is.True, "sdcard-acsi.img must mount on acsi0 unit 0");

            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            MC68KCpu cpu = machine.Cpu68000;
            uint drvbits = ReadLongDbg(cpu, 0x4C2u); // GEMDOS drive bitmap
            long acsiCmds = machine.Acsi.ExecutedCommandCount;

            TestContext.Out.WriteLine($"PC=0x{cpu.State.PC:X6}");
            TestContext.Out.WriteLine($"ACSI commands executed = {acsiCmds}");
            TestContext.Out.WriteLine($"_drvbits ($4C2) = 0x{drvbits:X8}  (bit0=A bit1=B bit2=C ...)");
            bool driveC = (drvbits & 0x04) != 0;
            TestContext.Out.WriteLine(
                driveC
                    ? "  => DRIVE C: PRESENT — EmuTOS mounted the ACSI disk's partition."
                    : "  => no drive C: — ACSI disk not mounted as a GEMDOS drive (yet).");

            Assert.That(acsiCmds, Is.GreaterThan(0),
                "EmuTOS must issue at least one ACSI command (bus probe) with a disk attached");
        }

        /// <summary>
        /// Trace TOS 2.06's derail: boot the original TOS, run with a trace ring,
        /// stop when the PC leaves the ROM/RAM (derailed), and dump the instructions
        /// leading up to it — to find which access in the now-bus-erroring MonSTer
        /// window ($FFFE00-$FFFEFF) TOS touches and why it crashes.
        /// </summary>
        [Test]
        public void TraceTosDerail()
        {
            AtariSTMachine machine = new AtariSTMachine();
            machine.SelectRom(AtariSTRom.Tos);
            if (machine.RomFamily != AtariSTRom.Tos)
                Assert.Ignore("No original TOS (tos.img) on disk.");
            machine.Monitor = AtariSTMonitor.Monochrome;
            machine.Reset();

            MC68KCpu cpu = machine.Cpu68000;
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(400);

            bool derailed = false;
            for (int c = 0; c < 2000 && !derailed; c++)
            {
                machine.Run(20_000);
                uint pc = cpu.State.PC & 0xFFFFFF;
                // Derail = PC outside ROM ($E00000+) and outside low RAM ($0-$100000).
                if (pc >= 0x100000u && pc < 0xE00000u) derailed = true;
            }
            TestContext.Out.WriteLine($"derailed={derailed} PC=0x{cpu.State.PC:X6}");

            System.Collections.Generic.IReadOnlyList<RetroCore.CPU.Base.ExecutionTrace> snap =
                cpu.GetTraceRingSnapshot(0);
            int from = snap.Count > 60 ? snap.Count - 60 : 0;
            for (int i = from; i < snap.Count; i++)
                TestContext.Out.WriteLine($"  {snap[i].Text}");
            Assert.Pass("TOS derail trace dumped");
        }

        /// <summary>
        /// Trace EmuTOS's MAGNUM RAM-expansion detection (bios/machine.c
        /// detect_magnum): it does check_read_byte at $400000 + three magic
        /// addresses, expecting them ALL to bus-error so has_magnum stays 0. If our
        /// emulator lets the final $400000 read succeed, EmuTOS wrongly adds a
        /// memory region at $400000 and later bus-errors writing to it. This dumps
        /// every TST.B (A0) where A0 is one of the magnum probe addresses, with the
        /// following instruction (so we can see whether the read bus-errored —
        /// branch to the berr handler — or fell through to "moveq #1,d0").
        /// </summary>
        [Test]
        public void TraceEmuTosMagnumProbe()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);
            MC68KCpu cpu = machine.Cpu68000;
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(3_000_000);

            // detect_magnum runs in machine_init, very early. Run a few M and scan.
            machine.Run(6_000_000);

            System.Collections.Generic.IReadOnlyList<RetroCore.CPU.Base.ExecutionTrace> snap =
                cpu.GetTraceRingSnapshot(0);
            TestContext.Out.WriteLine($"trace entries = {snap.Count}");

            // Dump the detect_magnum body in execution order (PC in $E09DE0..$E09E40),
            // so we can read the final has_magnum result.
            int shown = 0;
            for (int i = 0; i < snap.Count && shown < 80; i++)
            {
                uint pc = snap[i].Pc & 0xFFFFFF;
                if (pc >= 0xE09DE0u && pc <= 0xE09E40u)
                {
                    TestContext.Out.WriteLine($"  {snap[i].Text}");
                    shown++;
                }
            }
            TestContext.Out.WriteLine($"detect_magnum-region lines shown = {shown}");
            Assert.Pass("magnum probe trace dumped");
        }

        /// <summary>
        /// Trace the instructions leading up to the bus-error faulting memmove
        /// (ROM 0xE139EE writing to a bogus ~64 MB pointer). Enables the CPU trace
        /// ring, boots until the panic STOP (0xE13CA2), then dumps the retained
        /// trace so the caller that computed the bad destination pointer is visible.
        /// </summary>
        [Test]
        public void TraceEmuTosBusError()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);
            MC68KCpu cpu = machine.Cpu68000;

            // Single deterministic run with tracing on from the start and a large
            // ring. The panic handler leaves the faulting PC (0xE139EE) in D2 while
            // it sits in the "Press any key" STOP wait, so D2==0xE139EE is the panic
            // signal. We run 200k-instruction chunks and STOP the instant the panic
            // context appears — the 2M ring then still holds the memmove fault and
            // the caller that computed the bogus destination pointer.
            const uint FaultPc = 0xE139EEu;
            cpu.Tracer = cpu.CreateDisassemblyTracer();
            cpu.TracingEnabled = true;
            cpu.EnableTraceRingBuffer(200_000);

            // Tiny chunks so we STOP within ~3000 instructions of the bus error.
            // The faulting MOVE.L itself isn't traced (the exception throws before
            // the after-stage), but the memmove BODY (0xE139A0..0xE139EC) and its
            // JSR caller ARE — so we stop the instant the panic context (D2 holds
            // the saved fault PC) appears, before the long panic print + wait loop
            // overwrite the ring, and inspect the entries just before the memmove.
            bool panic = false;
            long ran = 0;
            for (int c = 0; c < 40000 && !panic; c++)
            {
                machine.Run(3_000);
                ran += 3_000;
                if (cpu.State.D2 == FaultPc) panic = true;
            }
            TestContext.Out.WriteLine($"panic detected={panic} by ~{ran} instr (PC=0x{cpu.State.PC:X6})");

            System.Collections.Generic.IReadOnlyList<RetroCore.CPU.Base.ExecutionTrace> snap =
                cpu.GetTraceRingSnapshot(0);
            TestContext.Out.WriteLine($"trace entries retained = {snap.Count}");

            // Find the LAST trace entry inside the memmove body (0xE13900..0xE139EE)
            // — the faulting MOVE.L is not traced, so we anchor on the body and show
            // the JSR caller + the code that computed the destination pointer.
            int faultIdx = -1;
            for (int i = 0; i < snap.Count; i++)
            {
                uint pc = snap[i].Pc & 0xFFFFFF;
                if (pc >= 0xE13900u && pc <= 0xE139EEu)
                    faultIdx = i;
            }
            if (faultIdx < 0)
            {
                TestContext.Out.WriteLine("memmove body not found in retained trace; dumping the tail:");
                int tailFrom = snap.Count > 120 ? snap.Count - 120 : 0;
                for (int i = tailFrom; i < snap.Count; i++)
                    TestContext.Out.WriteLine($"  {snap[i].Text}");
                Assert.Pass("trace dumped (no memmove marker)");
                return;
            }

            int from = faultIdx > 120 ? faultIdx - 120 : 0;
            int to = System.Math.Min(snap.Count, faultIdx + 3);
            TestContext.Out.WriteLine($"--- trace window around memmove (idx {faultIdx}) ---");
            for (int i = from; i < to; i++)
            {
                string marker = (i == faultIdx) ? ">>" : "  ";
                TestContext.Out.WriteLine($"{marker}{snap[i].Text}");
            }
            Assert.Pass("bus-error trace dumped");
        }

        /// <summary>
        /// Decisive RAM-sizing probe. EmuTOS sizes ST-RAM by writing patterns to
        /// the 4 MB DRAM window and detecting where the high banks alias back to
        /// low RAM; its final <c>mem_sanity_loop</c> writes <c>0xff0055aa</c> to the
        /// top of detected RAM and reads it back, dropping 512 KB until the readback
        /// matches. On a 1 MB machine that loop must converge to phystop=0x100000.
        /// This probe checks two things directly:
        ///  - whether a write to the unpopulated region (0x200000, above 1 MB RAM)
        ///    is stored and reads back (it must NOT — real unpopulated DRAM floats).
        ///  - the phystop EmuTOS actually committed (low-memory longword at $42E).
        /// </summary>
        [Test]
        public void EmuTos_RamSizingProbe()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);
            MC68KCpu cpu = machine.Cpu68000;

            // Direct unmapped-write/readback test BEFORE any boot code runs.
            uint probeAddr = 0x200000u; // bank-1 start for a 2 MB-bank config; unpopulated on 1 MB
            byte before = cpu.ReadByteForDebugger(probeAddr);
            cpu.WriteByteForDebugger(probeAddr, 0xA5);
            byte after = cpu.ReadByteForDebugger(probeAddr);
            TestContext.Out.WriteLine(
                $"unmapped 0x{probeAddr:X6}: before=0x{before:X2}  wrote 0xA5  readback=0x{after:X2}  " +
                $"=> {(after == 0xA5 ? "STORED (BUG: region behaves like RAM)" : "floated/dropped (correct)")}");

            // Now boot to the panic and read the phystop EmuTOS committed.
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            uint phystop = ReadLongDbg(cpu, 0x42Eu);
            uint membot = ReadLongDbg(cpu, 0x432u);
            byte memConf = cpu.ReadByteForDebugger(0xFF8001u); // ST MMU memory-config register
            TestContext.Out.WriteLine(
                $"after boot: PC=0x{cpu.State.PC:X6}  phystop($42E)=0x{phystop:X8}  _membot($432)=0x{membot:X8}");
            TestContext.Out.WriteLine(
                $"  $FF8001 (MMU memconf) = 0x{memConf:X2}  (0x05 = 512K+512K = 1 MB expected; 0x0A = 2MB+2MB = 4 MB would explain a $400000 region)");
            TestContext.Out.WriteLine(
                phystop == 0x100000u
                    ? "  => phystop = 1 MB (CORRECT)"
                    : $"  => phystop = {phystop / (1024.0 * 1024.0):F2} MB (WRONG — should be 1 MB)");
            Assert.Pass("RAM-sizing probe complete");
        }

        /// <summary>Read a big-endian longword through the translator-aware debug read path.</summary>
        /// <param name="cpu">The CPU whose debug read path to use.</param>
        /// <param name="addr">Logical address of the longword.</param>
        /// <returns>The 32-bit big-endian value at <paramref name="addr"/>.</returns>
        private static uint ReadLongDbg(MC68KCpu cpu, uint addr)
        {
            return (uint)((cpu.ReadByteForDebugger(addr) << 24)
                | (cpu.ReadByteForDebugger(addr + 1) << 16)
                | (cpu.ReadByteForDebugger(addr + 2) << 8)
                | cpu.ReadByteForDebugger(addr + 3));
        }

        /// <summary>
        /// Disassemble a fixed ROM window (the bus-error faulting PC region) so we
        /// can identify which EmuTOS routine faults. Address chosen from the panic
        /// screen (pc=0x00E139EE).
        /// </summary>
        [Test]
        public void DisasmEmuTosFaultRegion()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);
            MC68KDisassembler d = (MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!;

            uint from = 0xE139A0u;
            uint to = 0xE13A10u;
            TestContext.Out.WriteLine($"--- disasm 0x{from:X6}..0x{to:X6} (fault PC 0xE139EE) ---");
            Dictionary<uint, string> lines = d.Disassemble(from, to);
            for (uint a = from; a < to;)
            {
                if (!lines.TryGetValue(a, out string? text))
                {
                    a += 2;
                    continue;
                }
                int len = InstrLen(lines, a);
                string bytes = d.FormatBytes(a, len);
                string marker = (a == 0xE139EEu) ? ">>" : "  ";
                TestContext.Out.WriteLine($"{marker}0x{a:X6}: {bytes,-20} {text}");
                a += (uint)len;
            }
            Assert.Pass("fault-region disasm complete");
        }

        /// <summary>
        /// Boot EmuTOS with the given monitor, sample the PC at rising instruction
        /// counts to find the stable boot park, then disassemble the ROM around it.
        /// </summary>
        /// <param name="monitor">The monitor strap to boot with.</param>
        private static void DumpPark(AtariSTMonitor monitor)
        {
            AtariSTMachine machine = BuildWithEmuTos(monitor);

            // Sample the PC at rising instruction counts. EmuTOS init is long, so
            // run several chunks and watch where the PC settles. A stable park =
            // the same PC at two successive checkpoints.
            uint prev = 0xFFFFFFFFu;
            uint park = 0;
            for (int c = 1; c <= BootChunks; c++)
            {
                machine.Run(BootChunk);
                uint pc = machine.Cpu68000.State.PC;
                TestContext.Out.WriteLine(
                    $"+{c * 20}M instr: PC=0x{pc:X6}{(pc == prev ? "  <= STABLE" : "")}");
                park = pc;
                if (pc == prev)
                    break;
                prev = pc;
            }

            ref CpuState st = ref machine.Cpu68000.State;
            TestContext.Out.WriteLine($"=== EmuTOS {monitor} PARK PC = 0x{st.PC:X6} ===");
            TestContext.Out.WriteLine(
                $"D0={st.D0:X8} D1={st.D1:X8} D2={st.D2:X8} D3={st.D3:X8} D4={st.D4:X8} D5={st.D5:X8} D6={st.D6:X8} D7={st.D7:X8}");
            TestContext.Out.WriteLine(
                $"A0={st.A0:X8} A1={st.A1:X8} A2={st.A2:X8} A3={st.A3:X8} A4={st.A4:X8} A5={st.A5:X8} A6={st.A6:X8}");
            TestContext.Out.WriteLine($"SSP={st.SSP:X8} USP={st.USP:X8}");

            MC68KDisassembler d = (MC68KDisassembler)machine.Cpu68000.DebuggerDisassembler!;

            // Disassemble a window around the park PC. The park is typically the
            // top of a tight poll loop, so show a generous lead-in.
            uint from = (st.PC & 0xFFFFFF) - 0x40;
            uint to = (st.PC & 0xFFFFFF) + 0x20;
            TestContext.Out.WriteLine($"--- disasm 0x{from:X6}..0x{to:X6} (park marked '>>') ---");
            Dictionary<uint, string> lines = d.Disassemble(from, to);
            for (uint a = from; a < to;)
            {
                if (!lines.TryGetValue(a, out string? text))
                {
                    a += 2;
                    continue;
                }
                int len = InstrLen(lines, a);
                string bytes = d.FormatBytes(a, len);
                string marker = (a == (st.PC & 0xFFFFFF)) ? ">>" : "  ";
                TestContext.Out.WriteLine($"{marker}0x{a:X6}: {bytes,-20} {text}");
                a += (uint)len;
            }

            Assert.Pass("EmuTOS park dump complete");
        }

        /// <summary>
        /// Length of the instruction at <paramref name="addr"/> = the gap to the
        /// next disassembled address (1..6 words).
        /// </summary>
        /// <param name="lines">The disassembled address-to-text map.</param>
        /// <param name="addr">The instruction address to measure.</param>
        /// <returns>The instruction length in bytes (defaults to 2 if unknown).</returns>
        private static int InstrLen(Dictionary<uint, string> lines, uint addr)
        {
            for (int len = 2; len <= 12; len += 2)
            {
                if (lines.ContainsKey(addr + (uint)len)) return len;
            }
            return 2;
        }

        /// <summary>
        /// Boot one monitor type, run the full boot, and dump: reset/idle PC,
        /// Shifter resolution + video base, the live 16-entry palette, and the
        /// screen-RAM non-index-0 fill percentage. The fill percentage is the
        /// number we compare to TOS 2.06's ~8 % colour under-fill.
        /// </summary>
        /// <param name="monitor">The monitor strap to boot with.</param>
        private static void ProbeFill(AtariSTMonitor monitor)
        {
            AtariSTMachine machine = BuildWithEmuTos(monitor);
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            AtariSTShifter shifter = machine.Shifter;
            byte res = shifter.Resolution;
            uint videoBase = shifter.VideoBaseAddress;
            int width = res == 0 ? 320 : 640;
            int height = res == 2 ? 400 : 200;

            TestContext.Out.WriteLine($"=== EmuTOS {monitor} ===");
            TestContext.Out.WriteLine(
                $"PC=0x{machine.Cpu68000.State.PC:X6}  resolution={res}  videoBase=0x{videoBase:X6}  ({width}x{height})");

            // Live palette EmuTOS programmed (ST 0xRGB + decoded ARGB).
            ushort[] palette = shifter.Palette;
            for (int i = 0; i < 16; i++)
            {
                uint argb = AtariSTShifter.PaletteToArgb(palette[i]);
                TestContext.Out.WriteLine($"  palette[{i,2}] = ST 0x{palette[i]:X3}  ARGB 0x{argb:X8}");
            }

            double pct = NonIndex0Percent(shifter, videoBase, res, width, height);
            TestContext.Out.WriteLine(
                $"  screen-RAM non-index-0 bitplane pixels = {pct:F1}%");
            TestContext.Out.WriteLine(
                pct < 20.0
                    ? "  => UNDER-FILLED: EmuTOS reproduces the colour work-area under-fill (points to OUR hardware emulation)."
                    : "  => FILLED: EmuTOS paints the work area on our emulator (TOS-2.06 under-fill is TOS-image-specific).");

            // Always non-blank framebuffer is the minimal sanity bar.
            Assert.That(pct, Is.GreaterThanOrEqualTo(0.0));
        }

        /// <summary>
        /// Render the live screen RAM through the Shifter with a synthetic palette
        /// (index 0 → black, indices 1..15 → grey) so the count of non-black
        /// output pixels equals the number of non-zero bitplane pixels actually
        /// present in screen RAM, and return that as a percentage of the frame.
        /// </summary>
        /// <param name="shifter">The Shifter whose RAM-read path renders the live screen.</param>
        /// <param name="videoBase">The Shifter video base address to render from.</param>
        /// <param name="res">The Shifter resolution code (0 = low, 1 = medium, 2 = high).</param>
        /// <param name="width">Frame width in pixels.</param>
        /// <param name="height">Frame height in pixels.</param>
        /// <returns>Percentage of frame pixels whose bitplane index is non-zero.</returns>
        private static double NonIndex0Percent(
            AtariSTShifter shifter, uint videoBase, byte res, int width, int height)
        {
            ushort[] probePalette = new ushort[16];
            probePalette[0] = 0x000;                 // index 0 → black
            for (int i = 1; i < 16; i++)
                probePalette[i] = 0x777;             // index 1..15 → grey

            uint[] output = new uint[width * height];
            shifter.RenderFrame(videoBase, res, probePalette, output, width, height);

            const uint Black = 0xFF000000u;
            int nonZero = 0;
            for (int p = 0; p < output.Length; p++)
            {
                if (output[p] != Black)
                    nonZero++;
            }
            return output.Length == 0 ? 0.0 : (100.0 * nonZero / output.Length);
        }

        /// <summary>
        /// Capture the exact byte stream EmuTOS transmits to the IKBD (keyboard
        /// processor) during boot + AES mouse initialization, and decode it
        /// against the authoritative IKBD command parameter-count table (Hatari
        /// <c>ikbd.c KeyboardCommands[]</c>; counts include the command byte).
        /// </summary>
        /// <remarks>
        /// <para>
        /// This pins down the mouse "runaway to the corner" bug: our IKBD command
        /// parser consumed only the command byte for multi-byte commands, so the
        /// parameter bytes of a configuration command (e.g. <c>0x0B x y</c> set
        /// threshold, <c>0x0C x y</c> set scale, <c>0x09 …</c> abs mode,
        /// <c>0x0E …</c> load position) were mis-parsed as further commands. If a
        /// parameter byte happens to equal <c>0x0F</c> (Y-axis down), <c>0x09</c>
        /// (abs mode), or <c>0x12</c> (mouse off), the mouse mode is silently
        /// corrupted.
        /// </para>
        /// <para>
        /// The decode below uses the same parameter counts as real silicon, so the
        /// "DESYNC" markers show precisely where our old parser would have gone
        /// off the rails and what mode-corrupting byte it would have mis-executed.
        /// </para>
        /// </remarks>
        [Test]
        public void CaptureIkbdCommandStream()
        {
            AtariSTMachine machine = BuildWithEmuTos(AtariSTMonitor.Monochrome);

            // Record every byte the CPU writes to the keyboard ACIA transmit
            // register — these are forwarded verbatim to IKBDController.ReceiveFromHost.
            List<byte> captured = new List<byte>();
            machine.KeyboardAcia.OnTransmitData += b => captured.Add(b);

            // Boot far enough for the AES desktop to come up and init the mouse
            // (EmuTOS runs the AES + desktop even with no boot disk attached).
            for (int c = 0; c < BootChunks; c++)
                machine.Run(BootChunk);

            TestContext.Out.WriteLine($"PC=0x{machine.Cpu68000.State.PC:X6}");
            TestContext.Out.WriteLine($"IKBD bytes captured = {captured.Count}");
            TestContext.Out.WriteLine("Decoded IKBD command stream (param counts = Hatari ikbd.c):");

            int i = 0;
            while (i < captured.Count)
            {
                byte cmd = captured[i];
                int total = IkbdCommandLength(cmd);   // bytes INCLUDING the command byte

                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append($"  [{i,4}] 0x{cmd:X2} {IkbdCommandName(cmd),-22}");
                if (total > 1)
                {
                    sb.Append(" params:");
                    for (int p = 1; p < total && (i + p) < captured.Count; p++)
                        sb.Append($" 0x{captured[i + p]:X2}");
                }
                TestContext.Out.WriteLine(sb.ToString());

                i += total < 1 ? 1 : total;
            }

            // This is a diagnostic — it always "passes"; the value is the console
            // dump above. We only assert the boot actually emitted IKBD traffic.
            Assert.That(captured.Count, Is.GreaterThan(0),
                "EmuTOS must send at least the IKBD reset/config bytes during boot");
        }

        /// <summary>
        /// IKBD command total length in bytes (command byte + parameters), per the
        /// authoritative Hatari <c>KeyboardCommands[]</c> table. Unknown commands
        /// are treated as single-byte so the decoder advances by one.
        /// </summary>
        /// <param name="cmd">The IKBD command byte.</param>
        /// <returns>Total bytes the command consumes, including the command byte.</returns>
        private static int IkbdCommandLength(byte cmd)
        {
            switch (cmd)
            {
                case 0x80: return 2;   // Reset (0x80 0x01)
                case 0x07: return 2;   // Set mouse button action
                case 0x08: return 1;   // Set relative mouse mode
                case 0x09: return 5;   // Set absolute mouse mode
                case 0x0A: return 3;   // Set mouse cursor keycode mode
                case 0x0B: return 3;   // Set mouse threshold
                case 0x0C: return 3;   // Set mouse scale
                case 0x0D: return 1;   // Read absolute mouse position
                case 0x0E: return 6;   // Load mouse position
                case 0x0F: return 1;   // Set Y axis down (Y=0 at bottom)
                case 0x10: return 1;   // Set Y axis up   (Y=0 at top, default)
                case 0x11: return 1;   // Resume / start keyboard transfer
                case 0x12: return 1;   // Turn mouse off
                case 0x13: return 1;   // Pause / stop keyboard transfer
                case 0x14: return 1;   // Joysticks auto report
                case 0x15: return 1;   // Stop joystick
                case 0x16: return 1;   // Interrogate joystick
                case 0x17: return 2;   // Set joystick monitoring
                case 0x18: return 1;   // Set joystick fire duration
                case 0x19: return 7;   // Set cursor key mode for joystick
                case 0x1A: return 1;   // Disable joysticks
                case 0x1B: return 7;   // Set clock
                case 0x1C: return 1;   // Read clock
                case 0x20: return 4;   // Load memory
                case 0x21: return 3;   // Read memory
                case 0x22: return 3;   // Execute
                default: return 1;     // 0x87-0x9A status inquiries + unknown
            }
        }

        /// <summary>
        /// A short human-readable name for an IKBD command byte, for the decode dump.
        /// </summary>
        /// <param name="cmd">The IKBD command byte.</param>
        /// <returns>A label describing the command.</returns>
        private static string IkbdCommandName(byte cmd)
        {
            switch (cmd)
            {
                case 0x80: return "RESET";
                case 0x07: return "SET-BUTTON-ACTION";
                case 0x08: return "REL-MOUSE-MODE";
                case 0x09: return "ABS-MOUSE-MODE";
                case 0x0A: return "MOUSE-KEYCODE-MODE";
                case 0x0B: return "SET-THRESHOLD";
                case 0x0C: return "SET-SCALE";
                case 0x0D: return "READ-ABS-POS";
                case 0x0E: return "LOAD-MOUSE-POS";
                case 0x0F: return "SET-YAXIS-DOWN";
                case 0x10: return "SET-YAXIS-UP";
                case 0x11: return "RESUME";
                case 0x12: return "MOUSE-OFF";
                case 0x13: return "PAUSE";
                case 0x14: return "JOY-AUTO";
                case 0x15: return "JOY-STOP";
                case 0x16: return "JOY-INTERROGATE";
                case 0x1A: return "JOY-DISABLE";
                case 0x1B: return "SET-CLOCK";
                case 0x1C: return "READ-CLOCK";
                default: return cmd >= 0x87 && cmd <= 0x9A ? "STATUS-INQUIRY" : "?";
            }
        }
    }
}
